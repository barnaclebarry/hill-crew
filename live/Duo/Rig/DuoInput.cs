#nullable enable
using System;
using System.Reflection;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

// Use the player's projected value types without patching any input callback.
// Copy through a typed slot so observations include the unbox/write-back step.
internal sealed class DuoInput
{
    private readonly Type type = Live.TypeOf("Il2Cpp.NetworkInputData");
    private readonly Array slot;
    private readonly uint pull, pay, unrelated;

    internal DuoInput()
    {
        if (type == null || !type.IsValueType || type.IsEnum)
            throw new TypeLoadException("Il2Cpp.NetworkInputData");
        slot = Array.CreateInstance(type, 1);
        var actions = type.GetNestedType("VehicleButtons", BindingFlags.Public | BindingFlags.NonPublic);
        if (actions == null || !actions.IsEnum) throw new TypeLoadException("VehicleButtons");
        uint Bit(string name)
        {
            int index = Convert.ToInt32(Enum.Parse(actions, name));
            if ((uint)index >= 32) throw new InvalidOperationException(name);
            return 1u << index;
        }
        pull = Bit(nameof(WinchButtons.AttachAndPullWinch));
        pay = Bit(nameof(WinchButtons.ExtendWinch));
        uint release = Bit(nameof(WinchButtons.ReleaseWinch));
        if (pull == pay || pull == release || pay == release)
            throw new InvalidOperationException("Overlapping winch buttons");
        unrelated = 0xA5A5A5A5u & ~(pull | pay | release);
    }

    private static uint ReadButtons(object sample)
    {
        var buttons = Live.Get(sample, "Buttons");
        uint mask = 0;
        for (int bit = 0; bit < 32; ++bit)
        {
            if (Live.Call(buttons, "IsSet", bit) is not bool set)
                throw new MissingMethodException("NetworkButtons.IsSet");
            if (set) mask |= 1u << bit;
        }
        return mask;
    }

    private static bool ReadAxes(object sample)
    {
        if (Live.Get(sample, "Brake") is not .125f || Live.Get(sample, "Clutch") is not .375f)
            throw new InvalidOperationException("Brake or clutch changed");
        return (Live.Get(sample, "Steering"), Live.Get(sample, "Throttle")) switch
        {
            (-.625f, .75f) => true,
            (0f, 0f) => false,
            _ => throw new InvalidOperationException("Unexpected driving axes")
        };
    }

    internal (bool Steering, Direction Motor) Filter(GameSession session, object owner, long now)
    {
        var sample = Activator.CreateInstance(type)!;
        var buttons = Live.Get(sample, "Buttons");
        if (buttons == null || !buttons.GetType().IsValueType ||
            buttons.GetType().FullName != "Il2CppFusion.NetworkButtons")
            throw new TypeLoadException("Il2CppFusion.NetworkButtons");
        for (int bit = 0; bit < 32; ++bit)
            if (!Live.Invoke(buttons, "Set", out _, bit, (unrelated & (1u << bit)) != 0))
                throw new MissingMethodException("NetworkButtons.Set");
        if (!Live.Set(sample, "Buttons", buttons) || !Live.Set(sample, "Steering", -.625f) ||
            !Live.Set(sample, "Throttle", .75f) || !Live.Set(sample, "Brake", .125f) ||
            !Live.Set(sample, "Clutch", .375f) || !ReadAxes(sample) || ReadButtons(sample) != unrelated)
            throw new InvalidOperationException("Failed to seed local NetworkInputData");

        if (!session.Filter(owner, sample, now)) throw new InvalidOperationException("Local sample rejected");
        slot.SetValue(sample, 0);
        var output = slot.GetValue(0)!;
        bool steering = ReadAxes(output);
        if (steering == session.Host.Module<SeatModule>().SuppressDriving)
            throw new InvalidOperationException("Driving axes disagree with seat state");

        uint mask = ReadButtons(output);
        if ((mask & ~(pull | pay)) != unrelated || (mask & (pull | pay)) == (pull | pay))
            throw new InvalidOperationException("Unexpected winch or unrelated button change");
        return (steering, (mask & pull) != 0 ? Direction.In : (mask & pay) != 0 ? Direction.Out : Direction.Neutral);
    }
}
