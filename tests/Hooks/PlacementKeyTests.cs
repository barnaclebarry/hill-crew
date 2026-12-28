#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFunCore.Managers;
using UnityEngine;
using UnityEngine.InputSystem;

internal static partial class Program
{
    private static void PlacementKey()
    {
        KeyboardReplay();
        var player = new ToolPlayer(new ToolNetworkObject(T2.NetworkId));
        var vehicle = new ToolVehicle(player);
        var menu = new RadialMenu(vehicle);
        Resources.Menus = new[] { menu };
        var ui = GameStateManager.Instance;
        ui.Top = new StateGame();
        var anchor = new StatePortableWinchAnchorPositioning(player) { HasCursorHit = true };
        var messages = new List<string>();
        using var crew = new CrewBus(new Frame(1,2,false,0,.016f), (_,text) => messages.Add(text));
        crew.Track(T2,vehicle);
        crew.Register(NativePortablePort.TryCreate(crew)!);
        using var hooks = new HookModule();
        hooks.Bind(crew);
        hooks.SetUseKey("eKey");
        crew.Emit(new CrewState(2,Mode.Walking,T2,T2,-1,default));
        crew.Emit(new Input(ActionKind.Plant,true));
        crew.Emit(new Input(ActionKind.Plant,false));
        void Tick() => crew.Advance(crew.Current with { NowMs = crew.Current.NowMs + 16 });
        bool Press(Key key)
        {
            key.isPressed = key.wasPressedThisFrame = false;
            Tick();
            key.isPressed = key.wasPressedThisFrame = true;
            Tick();
            return hooks.ConfirmPlacement();
        }
        var e = Keyboard.current.eKey;
        Tick();
        Check(!Press(e) && InputAction.Live == 0, "the Tools picker keeps its stock bindings");
        ui.Top = anchor;
        Tick();
        Check(!hooks.ConfirmPlacement() && InputAction.Live == 1, "held Use on entry is inhibited");
        Check(Press(e) && !hooks.ConfirmPlacement() && anchor.Submitted == 1 &&
            ReferenceEquals(anchor.SubmittedControl, e) && player.Available.Count == 2 && ui.Top == anchor,
            "fresh observed Use reaches the native placement validator once, without closing or consuming");
        e.wasPressedThisFrame = false;
        Tick();
        Check(!hooks.ConfirmPlacement() && !hooks.ConfirmPlacement(), "no stale placement edge");
        foreach (var other in new[] { GameInput.PlayerInputActions.m_UI_Submit,
            GameInput.PlayerInputActions.m_UI_Cancel, GameInput.PlayerInputActions.m_UI_LeftClick })
        {
            other.Active = true;
            Check(!Press(e), "a simultaneous native UI press wins over Use");
            other.Active = false;
        }
        Application.isFocused = false;
        Check(!Press(e) && InputAction.Live == 0, "no background action");
        Application.isFocused = true;
        Tick();
        Check(!hooks.ConfirmPlacement(), "inhibit the held key on focus return");
        Keyboard.current.added = false;
        try
        {
            Check(!Press(e) && InputAction.Live == 0 && anchor.Submitted == 1,
                "keyboard removal during a stock preview disarms the placement listener");
        }
        finally { Keyboard.current.added = true; }
        Tick();
        Check(InputAction.Live == 1 && !hooks.ConfirmPlacement() && anchor.Submitted == 1,
            "a held placement key on device return must first be released");
        anchor.HasCursorHit = false;
        Check(!Press(e), "no ground hit");
        anchor.HasCursorHit = true;
        anchor.cursorWithinViewport = false;
        Check(!Press(e), "cursor outside viewport");
        anchor.cursorWithinViewport = true;
        player.Available.Remove(17);
        Check(!Press(e), "last item spent by the game between preview and use");
        player.Available.Add(17);
        InputAction.BadState = true;
        Check(!Press(e), "invalid callback state never enters the stock handler");
        InputAction.BadState = false;
        InputAction.Missed = true;
        Check(!Press(e), "a raw key without a performed action is not a placement");
        InputAction.Missed = false;
        hooks.SetUseKey("kKey");
        Check(InputAction.Live == 0 && !Press(e) && anchor.Submitted == 1, "rebinding removes the old listener");
        var k = Keyboard.current.kKey;
        Check(Press(k) && ReferenceEquals(anchor.SubmittedControl, k) && anchor.Submitted == 2, "remap uses the configured control");
        k.isPressed = k.wasPressedThisFrame = false;
        Tick();
        k.isPressed = k.wasPressedThisFrame = true;
        Tick();
        var replacement = new StatePortableWinchAnchorPositioning(player) { HasCursorHit = true };
        ui.Top = replacement;
        Check(!hooks.ConfirmPlacement() && replacement.Submitted == 0, "the same item on a different screen is stale");
        Tick();
        Check(InputAction.Live == 1 && !hooks.ConfirmPlacement(), "screen replacement waits for fresh input");
        ui.Top = new StateGame();
        Tick();
        Check(InputAction.Live == 0 && !hooks.PortableUiActive && messages.Count == 0,
            "a normal close disposes the listener and claims no placement");
        crew.Emit(new Input(ActionKind.Plant,true));
        crew.Emit(new Input(ActionKind.Plant,false));
        ui.Top = anchor;
        Tick();
        foreach (var place in new StateTerrainObjectPlacement[] { new StatePortableJack(), new StatePortablePlank(), new StateCampTool() })
        {
            place.playerCarTransform = vehicle.transform;
            place.HasCursorHit = true;
            ui.Top = place;
            Tick();
            Check(hooks.PortablePreview is { Placeable:true, Available:1 } && Press(k) &&
                !hooks.ConfirmPlacement() && place.Submitted == 1 && player.Available.Count == 2,
                "a fresh placement edge submits once to " + place.GetType().Name);
            place.playerCarTransform = new object();
            Check(!Press(k) && place.Submitted == 1, "wrong vehicle disables stock preview shortcut");
        }
        foreach (var other in new object[] { new StateCarRepair(), new StateCloudClearingBellTool(), new StateMeteoriteCompassTool() })
        {
            ui.Top = other;
            Tick();
            Check(hooks.PortableUiActive && hooks.PortablePreview?.Available == 1 &&
                InputAction.Live == 0 && !Press(k), "non-placement screen reports operator stock and retains native input");
        }
        ui.Top = anchor;
        Tick();
        hooks.SetUseKey(null);
        Check(InputAction.Live == 0 && !Press(k), "conflicting binding leaves the game in control");
        hooks.SetUseKey("kKey");
        Tick();
        crew.Forget(T2);
        Check(InputAction.Live == 0 && !hooks.ConfirmPlacement(), "vehicle loss retires placement input");
        Resources.Menus = Array.Empty<RadialMenu>();
        ui.Top = new StateGame();
    }
}

namespace UnityEngine
{
    public static class Application { public static bool isFocused = true; }
}

namespace Il2Cpp
{
    public static class GameInput
    {
        public static class Buttons
        {
            public sealed class Action
            {
                public bool Active;
                public bool enabled => true;
                public bool WasPressedThisFrame() => Active;
                public bool WasPerformedThisFrame() => Active;
                public bool IsPressed() => Active;
            }
        }
        public sealed class Actions
        {
            public Buttons.Action m_UI_Submit = new(), m_UI_LeftClick = new(), m_UI_Cancel = new();
        }
        public static Actions PlayerInputActions { get; } = new();
    }
}

namespace UnityEngine.InputSystem
{
    public sealed partial class Keyboard
    {
        public static Keyboard current { get; internal set; } = new();
        public readonly Key eKey = new("/Keyboard/e"), kKey = new("/Keyboard/k");
        public bool enabled => added;
        public bool added { get; internal set; } = true;
    }
    public sealed record Key(string path)
    {
        public Keyboard device => Keyboard.current;
        public bool isPressed, wasPressedThisFrame, wasReleasedThisFrame;
    }
    public enum InputActionType { Button }
    public sealed class InputAction
    {
        private readonly Key key;
        public static int Live;
        public static bool BadState, Missed, WrongControl, FailEnable;
        public InputAction(string name, InputActionType type, string binding, string? interactions,
            string? processors, string expected)
        {
            key = binding switch { "/Keyboard/e" => Keyboard.current.eKey, "/Keyboard/k" => Keyboard.current.kKey,
                _ => throw new InvalidOperationException("Unknown binding") };
        }
        public bool enabled { get; private set; }
        public void Enable()
        {
            ++Live;
            enabled = true;
            if (FailEnable) throw new InvalidOperationException("Interrupted after enable");
        }
        public void Disable() => enabled = false;
        public void Dispose()
        {
            if (enabled) throw new InvalidOperationException("Action left active");
            --Live;
        }
        public bool WasPerformedThisFrame() => enabled && key.wasPressedThisFrame && !Missed;
        public bool WasReleasedThisFrame() => enabled && key.wasReleasedThisFrame;
        public bool IsPressed() => enabled && key.isPressed;
        public object? activeControl => enabled && key.isPressed ? key : null;
        public int m_ActionIndexInState => BadState ? 1 : 0;
        public int totalActionCount => 1;
        public object m_ActionMap => new { m_State = this };
        public sealed class CallbackContext
        {
            public InputAction? m_State;
            public int m_ActionIndex;
            public int actionIndex => m_ActionIndex;
            public bool performed => m_ActionIndex == 0 && m_State?.WasPerformedThisFrame() == true;
            public object? action => m_State;
            public object? control => WrongControl ? Keyboard.current.kKey : m_State?.activeControl;
            public bool ReadValueAsButton() => performed && m_State?.IsPressed() == true;
        }
    }
}
