#nullable enable
using System;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Winch;

public sealed partial class WinchModule
{
    private sealed record ButtonMap(Type InputType, int Pull, int Pay, int Release)
    {
        public static ButtonMap? Resolve(Type type)
        {
            var actions = type.GetNestedType("VehicleButtons", BindingFlags.Public | BindingFlags.NonPublic);
            if (actions == null || !actions.IsEnum) return null;
            int Lookup(string name) => Enum.TryParse(actions, name, out var bit) ? Convert.ToInt32(bit) : -1;
            int pull = Lookup(nameof(WinchButtons.AttachAndPullWinch));
            int pay = Lookup(nameof(WinchButtons.ExtendWinch));
            int release = Lookup(nameof(WinchButtons.ReleaseWinch));
            if ((uint)pull >= 32 || (uint)pay >= 32 || (uint)release >= 32 ||
                pull == pay || pull == release || pay == release) return null;
            return new(type, pull, pay, release);
        }

        public bool Read(object buttons, out WinchButtons sample)
        {
            sample = default;
            if (Live.Call(buttons, "IsSet", Pull) is not bool pull ||
                Live.Call(buttons, "IsSet", Pay) is not bool pay ||
                Live.Call(buttons, "IsSet", Release) is not bool release) return false;
            sample = new(pull, pay, release);
            return true;
        }

        public bool Write(object input, object buttons, WinchButtons sample) =>
            Live.Invoke(buttons, "Set", out _, Pull, sample.AttachAndPullWinch) &&
            Live.Invoke(buttons, "Set", out _, Pay, sample.ExtendWinch) &&
            Live.Invoke(buttons, "Set", out _, Release, sample.ReleaseWinch) &&
            Live.Set(input, "Buttons", buttons);
    }

    private ButtonMap? map;

    /// <summary>A calls once on the driver's fresh outgoing NetworkInputData.
    /// If this is a boxed value type, the caller must copy the box back to the outgoing sample.</summary>
    public void MergeNative(Truck truck, object networkInputData, long nowMs)
    {
        if (!rigs.TryGetValue(truck, out var rig) || !Owner(rig)) return;
        var pending = rig.PendingRelease;
        if (pending == null && !rig.Motor.NeedsFilter) return;
        if (pending is { } request)
        {
            // Consume before any fallible projection. A failed write or a lost
            // sample must never turn into a release on a later cable.
            CancelRelease(rig);
            if (suspended || rig.Missing || member.Home != truck || member.Mode != request.Mode ||
                nowMs - rig.IssuedMs is < 0 or >= WinchMotor.TimeoutMs ||
                rig.Motor.Cable != request.Cable || rig.Motor.Assignment.Grant != 0) return;
        }
        try
        {
            var inputType = networkInputData.GetType();
            if (map?.InputType != inputType) map = ButtonMap.Resolve(inputType);
            object buttons = Live.Get(networkInputData, "Buttons");
            // Work only on a boxed copy. Never partially mutate a live reference on a bad binding.
            if (map != null && buttons != null && buttons.GetType().IsValueType &&
                map.Read(buttons, out var before) && port != null && port.TryRead(truck, out var current) &&
                current.Truck == truck && Valid(current))
            {
                if (pending is { } release)
                {
                    if (!current.Attached || current.Cable != release.Cable ||
                        before.AttachAndPullWinch || before.ExtendWinch) return;
                    if (before.ReleaseWinch || map.Write(networkInputData, buttons, before with { ReleaseWinch = true }))
                    {
                        rig.Awaiting = ActionKind.Detach;
                        rig.IssuedMs = nowMs;
                        rig.DetachingUntil = nowMs + 2000;
                        crew.Report("Winch", $"Detach issued for {truck}, awaiting readback.");
                        return;
                    }
                    throw new InvalidOperationException("Release button unavailable");
                }
                var after = MergeInput(truck, current.Cable, before, nowMs);
                if (before == after || map.Write(networkInputData, buttons, after)) return;
            }
        }
        catch (Exception ex)
        {
            crew.Report("Winch", $"Native input failed ({ex.GetType().Name}).");
        }
        CutControl(rig);
        crew.Report("Winch", "Could not verify stock buttons and attached cable. Retaining driver controls.");
    }
}
