#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Lab;
using UnityEngine.InputSystem;

// Run the exact Engine fixture and UnityKey with synthetic state transitions.
// Only an actual isolated Unity launch can validate native context unboxing.
internal static partial class Program
{
    private static void KeyboardReplay()
    {
        var original = Keyboard.current;
        foreach (string scenario in new[] { "normal", "bad index", "missed", "wrong control", "enable fault", "interrupted" })
        {
            var observed = new Dictionary<string, bool>();
            InputAction.BadState = scenario == "bad index";
            InputAction.Missed = scenario == "missed";
            InputAction.WrongControl = scenario == "wrong control";
            InputAction.FailEnable = scenario == "enable fault";
            using (var engine = new KeyboardEngine())
            {
                for (int frame=0; frame<20; ++frame)
                {
                    InputControlExtensions.Advance();
                    if (engine.Step(frame, (name, ok, _) => observed.Add(name, ok))) break;
                    if (scenario == "interrupted" && Keyboard.current.eKey.isPressed) break;
                }
            }
            Check(Keyboard.current == original && InputAction.Live == 0, "dispose action and temporary keyboard " + scenario);
            if (scenario == "enable fault")
                Check(observed.Count == 1 && !observed["engine-error"], "partially enabled action is disposed");
            else if (scenario == "interrupted")
                Check(observed.Count == 1 && observed["engine-key-press"], "interrupt after E before release");
            else
                Check(observed.Count == 3 && observed["engine-key-press"] == (scenario == "normal") &&
                    observed["engine-key-release"] && observed["engine-key-cleanup"], "keyboard milestones " + scenario);
        }
        InputAction.BadState = InputAction.Missed = InputAction.WrongControl = InputAction.FailEnable = false;
    }
}

namespace HillCrew.Lab
{
    internal interface IEngineCase : IDisposable
    {
        bool Step(int frame, Action<string,bool,string> report);
    }
}

namespace UnityEngine.InputSystem
{
    public sealed partial class Keyboard
    {
        public readonly Key anyKey = new("/Keyboard/any"), enterKey = new("/Keyboard/enter");
        private static int lastId;
        public int deviceId { get; } = ++lastId;
    }

    public static class InputSystem
    {
        private static Keyboard? previous;
        public static Keyboard AddDevice(string layout, string name, string? variants)
        {
            if (layout != "Keyboard" || name != "HillCrewLabKeyboard" || previous != null)
                throw new InvalidOperationException();
            previous = Keyboard.current;
            return Keyboard.current = new();
        }
        public static void RemoveDevice(Keyboard device)
        {
            if (device != Keyboard.current || previous == null) throw new InvalidOperationException();
            device.added = false;
            InputControlExtensions.Advance();
            Keyboard.current = previous;
            previous = null;
        }
    }

    public static class InputControlExtensions
    {
        private static (Key Button, bool Down)? pending;
        public static void QueueValueChange<T>(Key key, T value, double time) where T : struct
        {
            if (value is not float v || v is not (0 or 1) || time != -1) throw new InvalidOperationException();
            pending = (key, v == 1);
        }
        internal static void Advance()
        {
            foreach (var key in new[] { Keyboard.current.enterKey, Keyboard.current.eKey })
            {
                key.wasPressedThisFrame = key.wasReleasedThisFrame = false;
                if (pending is not { } edge || !ReferenceEquals(edge.Button,key)) continue;
                key.wasPressedThisFrame = edge.Down && !key.isPressed;
                key.wasReleasedThisFrame = !edge.Down && key.isPressed;
                key.isPressed = edge.Down;
            }
            pending = null;
        }
    }
}
