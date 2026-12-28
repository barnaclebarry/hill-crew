#nullable enable
using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Hooks;

// A standalone button action follows the user's resolved Use control only
// during their own portable preview. The game's actions and bindings stay intact.
internal sealed class PlacementUse
{
    private readonly ICrew crew;
    private string? field;
    private object? button, action, screen;
    private bool armed;
    private Func<bool>? focused;
    private bool Focused => focused?.Invoke() ?? (Live.Get(Live.TypeOf("UnityEngine.Application"), "isFocused") is true);

    internal PlacementUse(ICrew crew) => this.crew = crew;

    internal void Bind(string? key, Func<bool>? focus)
    {
        if (key == field && focus == focused) return;
        Stop();
        field = key;
        focused = focus;
    }

    private object? CurrentButton()
    {
        var keyboard = Live.Get(Live.TypeOf("UnityEngine.InputSystem.Keyboard"), "current");
        if (field == null || Live.Get(keyboard, "added") is not true || Live.Get(keyboard, "enabled") is not true)
            return null;
        var key = Live.Get(keyboard, field);
        return Live.Same(Live.Get(key, "device"), keyboard) ? key : null;
    }

    // The isolated keyboard exercise shares only these action primitives.
    // They have no game state, placement screen or submit callback.
    private static object CreateAction(object key)
    {
        var type = Live.TypeOf("UnityEngine.InputSystem.InputAction");
        var kind = Live.TypeOf("UnityEngine.InputSystem.InputActionType");
        if (type == null || kind == null || !Enum.TryParse(kind, "Button", out var category) ||
            Live.Get(key, "path") is not string path || path.Length == 0)
            throw new MissingMemberException();
        var created = Activator.CreateInstance(type, "HillCrewPlace", category, path, null, null, "Button")
            ?? throw new MissingMethodException();
        try
        {
            if (!Live.Invoke(created, "Enable", out _) || Live.Get(created, "enabled") is not true)
                throw new InvalidOperationException();
            return created;
        }
        catch
        {
            CloseAction(created);
            throw;
        }
    }

    private static bool CloseAction(object current)
    {
        bool disabled, disposed;
        try { disabled = Live.Invoke(current, "Disable", out _) && Live.Get(current, "enabled") is false; }
        finally { disposed = Live.Invoke(current, "Dispose", out _); }
        return disabled && disposed;
    }

    internal void Observe(object? preview)
    {
        if (field == null) return;
        try
        {
            if (preview == null || !Focused || CurrentButton() is not object key) { Stop(); return; }
            if (!Live.Same(screen, preview) || !Live.Same(button, key))
            {
                Stop();
                action = CreateAction(key);
                button = key;
                screen = preview;
            }
            // A held Use on menu entry, device replacement or focus return is inert.
            if (Live.Get(key, "isPressed") is false && Live.Get(key, "wasPressedThisFrame") is false) armed = true;
        }
        catch (Exception error) { Unavailable(error); }
    }

    internal static bool NativeInputIdle()
    {
        var actions = Live.Get(Live.TypeOf("Il2Cpp.GameInput"), "PlayerInputActions");
        var submit = Live.Get(actions, "m_UI_Submit");
        if (Live.Get(submit, "enabled") is not true) return false;
        foreach (var input in new[] { submit, Live.Get(actions, "m_UI_Cancel"), Live.Get(actions, "m_UI_LeftClick") })
            if (input == null || Live.Call(input, "IsPressed") is not false ||
                Live.Call(input, "WasPerformedThisFrame") is not false ||
                Live.Call(input, "WasPressedThisFrame") is not false) return false;
        return true;
    }

    internal bool Submit(object? preview)
    {
        if (!armed || action == null || button == null || preview == null) return false;
        armed = false;
        if (!Focused || !Live.Same(screen, preview) || !Live.Same(button, CurrentButton()) ||
            Live.Get(preview, "cursorWithinViewport") is not true || !NativeInputIdle()) return false;
        var context = PerformedContext(action, button);
        return context != null && Live.Invoke(preview, "PlaceObjectIfValidPoint", out _, context);
    }

    private static object? PerformedContext(object action, object button)
    {
        if (Live.Get(button, "wasPressedThisFrame") is not true ||
            Live.Get(action, "enabled") is not true || !Live.Same(button, Live.Get(action, "activeControl")) ||
            Live.Call(action, "WasPerformedThisFrame") is not true) return null;

        // Project the current action's live state and index for this call only.
        // Never hand the game a default context or one cached from an earlier frame.
        var state = Live.Get(Live.Get(action, "m_ActionMap"), "m_State");
        var type = Live.TypeOf("UnityEngine.InputSystem.InputAction+CallbackContext");
        if (type == null || !Live.Alive(state) || Live.Get(action, "m_ActionIndexInState") is not int index ||
            index < 0 || Live.Get(state, "totalActionCount") is not int count || index >= count) return null;
        var context = Activator.CreateInstance(type);
        if (!Live.Set(context, "m_State", state) || !Live.Set(context, "m_ActionIndex", index) ||
            Live.Get(context, "performed") is not true || !Live.Same(action, Live.Get(context, "action")) ||
            !Live.Same(button, Live.Get(context, "control"))) return null;
        return context;
    }

    internal void Unavailable(Exception error)
    {
        field = null;
        Stop();
        crew.Report("Hooks", $"Use unavailable in placement ({error.GetType().Name}). Use the game's submit control.");
    }

    internal void Stop()
    {
        var old = action;
        action = button = screen = null;
        armed = false;
        if (old == null) return;
        try
        {
            if (!CloseAction(old)) throw new InvalidOperationException();
        }
        catch (Exception error)
        {
            field = null;
            crew.Report("Hooks", $"Placement input cleanup failed ({error.GetType().Name}).");
        }
    }
}
