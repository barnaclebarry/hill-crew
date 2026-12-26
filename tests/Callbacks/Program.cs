using System;
using System.Linq;
using HillCrew.Host;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine.InputSystem;

// The test process patches only its own fixture method using the managed Harmony build
// from the pinned loader archive. No game, native IL2CPP bridge or MelonLoader runtime.
internal static class Program
{
    private static readonly CrewMod mod = new();
    private static readonly Keyboard keys = Keyboard.current;
    private static int passed;
    private static long now;
    private static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description + " | " + string.Join(" | ", mod.LoggerInstance.Lines));
        Console.WriteLine($"PASS {description}");
        passed++;
    }
    private static void Step() { now += 25; mod.OnUpdate(); }
    private static NetworkInputData Sample(FusionPlayer owner)
    {
        var packet = new NetworkInput();
        owner.vehicleBase.vehicleInput.Fusion_INetworkRunnerCallbacks_OnInput(OverlandNetworkRunner.Instance.NetworkRunner, packet);
        return packet.Value;
    }
    public static int Main()
    {
        try
        {
            var fixture = new FusionPlayer { Object = new() };
            var stranger = new FusionPlayer { Object = new() };
            fixture.Object.Player = fixture;
            var game = OverlandNetworkRunner.Instance;
            game.SpawnedCharacters.Add(game.NetworkRunner.LocalPlayer, fixture.Object);
            mod.TimeSource = () => now;
            mod.OnInitializeMelon();
            Step(); Step();
            var state = (GameSession)Live.Get(mod,"session");
            var ordinary = Sample(fixture);
            Check(state.MotorBound && state.Samples == 1, "Harmony postfix observes a real call to the local fixture");
            Check(ordinary.Throttle == .4f && ordinary.Steering == .73f && ordinary.Buttons.Mask == 2,
                "driving leaves the returned struct intact");
            keys.eKey.wasPressedThisFrame = keys.leftCtrlKey.wasPressedThisFrame = true;
            Step();
            keys.eKey.wasPressedThisFrame = keys.leftCtrlKey.wasPressedThisFrame = false;
            Step();
            var parked = Sample(fixture);
            Check(parked.Throttle == 0, "a Ctrl+E tap completed between updates still exits once");
            Check(parked.Steering == 0 && parked.Throttle == 0 && parked.Buttons.Mask == 2,
                "managed outgoing change reaches the caller");
            Check(Sample(stranger).Throttle == .4f && state.Samples == 2, "skip a different instance of the same method");
            fixture.vehicleBase.winch.WinchIsAttached = true;
            Step();
            NetworkInput.FalseOnWrite = true;
            keys.leftBracketKey.isPressed = true;
            Step();
            Check(Sample(fixture).Buttons.Mask == 10, "first press reels on a fresh managed sample");
            Step();
            Check(Sample(fixture).Buttons.Mask == 10 && state.MotorBound &&
                mod.HarmonyInstance.GetPatchedMethods().Single().Name == "Fusion_INetworkRunnerCallbacks_OnInput",
                "a false replacement result with exact same-packet readback keeps the next pulse");
            NetworkInput.FalseOnWrite = false;
            keys.rightBracketKey.isPressed = true;
            Step();
            Check(Sample(fixture).Buttons.Mask == 2, "opposed controls stop on the next outgoing sample");
            keys.leftBracketKey.isPressed = false;
            Step();
            Check(Sample(fixture).Buttons.Mask == 2, "releasing only one control stays neutral");
            keys.rightBracketKey.isPressed = false;
            Step();
            keys.rightBracketKey.isPressed = true;
            Step();
            var payout = Sample(fixture);
            Check(payout.Buttons.Mask == 34 && payout.Steering == 0 && payout.Throttle == 0,
                "a fresh payout press preserves unrelated bits and keeps the parked truck still");
            keys.rightBracketKey.isPressed = false;
            Step();
            Check(Sample(fixture).Buttons.Mask == 2 && fixture.vehicleBase.winch.WinchIsAttached,
                "managed neutral retains the cable and unrelated bits");
            // A false result with a different sample must still trip the fallback.
            var capture = InputCapture.Outgoing(typeof(VehicleInput), typeof(NetworkInputData), typeof(NetworkRunner), typeof(NetworkInput));
            var dropped = new NetworkInput();
            dropped.Set(NetworkInputData.Standard);
            foreach (bool negative in new[] { true, false })
            {
                NetworkInput.FalseOnWrite = negative;
                NetworkInput.IgnoreWrite = true;
                bool refused = false;
                try { capture.ApplyOutgoing(fixture, dropped, (_, sample) => { InputCapture.SuppressAxes(sample); return true; }); }
                catch (InvalidOperationException) { refused = true; }
                finally { NetworkInput.FalseOnWrite = NetworkInput.IgnoreWrite = false; }
                Check(refused && dropped.Value.Throttle == .4f, "a stale packet fails regardless of the write result");
            }
            NetworkInput.ReadFault = true;
            Check(Sample(fixture).Throttle == .4f && !state.MotorBound, "a missing generic projection preserves the stock sample");
            Step();
            Check(Sample(fixture).Throttle == 0 && state.MotorBound &&
                mod.HarmonyInstance.GetPatchedMethods().Single().Name == "InjectCameraInfo",
                "fallback patches only one by-reference outgoing helper");
            NetworkInput.ReadFault = false;
            mod.OnDeinitializeMelon();
            Check(Sample(fixture).Throttle == .4f && !mod.HarmonyInstance.GetPatchedMethods().Any(), "managed patch removed on unload");
            Console.WriteLine($"PASS {passed} managed Harmony checks (offline)");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { mod.OnDeinitializeMelon(); }
    }
}
