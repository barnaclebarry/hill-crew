using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HillCrew.V1;

namespace HillCrew.Host;

public sealed class CrewSettings
{
    public bool Enabled { get; set; } = true;
    public bool Multiplayer { get; set; } = true;
    public bool ShowHints { get; set; } = true;
    public bool Diagnostics { get; set; }
    public string Help { get; set; } = "F9";
    // These local controls also apply when a previous install retains its original JSON.
    public Dictionary<string, string> Controls { get; set; } = DefaultControls();
    internal static Dictionary<string, string> DefaultControls() => new()
    {
        ["Use"]="E", ["Menu"]="Q", ["View"]="B", ["Sprint"]="LeftShift",
        ["Jump"]="Space", ["Reel"]="R", ["Pay"]="T", ["Cancel"]="X", ["Crouch"]="C",
        ["Flashlight"]="L", ["Map"]="M", ["Push"]="H",
        ["PassengerBrake"]="G", ["Grip"]="Z", ["BedSit"]="J"
    };
    internal readonly HashSet<string> Inherited = new(StringComparer.Ordinal);
    public Dictionary<string, string> Keys { get; set; } = new()
    {
        ["Exit"] = "Ctrl+E", ["Board"] = "Ctrl+J", ["ReturnHome"] = "Ctrl+Home",
        ["TakeHook"] = "Ctrl+G", ["CancelHook"] = "Ctrl+B", ["Clip"] = "Ctrl+C", ["Plant"] = "Ctrl+P",
        ["ReelIn"] = "[", ["PayOut"] = "]", ["Stop"] = "\\",
        ["Detach"] = "Ctrl+X"
    };

    public static CrewSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<CrewSettings>(json, new JsonSerializerOptions
        {
            ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException("Empty HillCrew settings.");
        var defaults = new CrewSettings().Keys;
        if (settings.Keys == null) throw new InvalidDataException("Missing Keys.");
        // Ignore retired actions in an existing user map, including keys that
        // now duplicate a live binding. Keep all other validation strict.
        foreach (var action in new[] { "Approve", "Deny", "RequestControl", "Revoke" })
            settings.Keys.Remove(action);
        // In 0.2.1, boarding also opened the stock Feedback screen. Upgrade
        // that exact old layout in memory. Never rewrite the player's file.
        bool inheritedBoard = !settings.Keys.ContainsKey("Board") ||
            (settings.Keys.Count == defaults.Count &&
             settings.Keys.All(x => defaults.TryGetValue(x.Key, out var stock) &&
                 (x.Value == stock || (x.Key == "Board" && x.Value == "Ctrl+F"))));
        foreach (var item in settings.Keys)
        {
            if (!defaults.ContainsKey(item.Key)) throw new InvalidDataException("Unknown crew action " + item.Key);
            defaults[item.Key] = item.Value;
        }
        if (inheritedBoard)
        {
            // Older partial key maps may already bind J. Keep the custom
            // action and give only the inherited boarding control a free key.
            var used = defaults.Where(x => x.Key != "Board").Select(x => x.Value).Append(settings.Help)
                .Select(x => x?.Split('+').Last().Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var key = "JKLMNOPQRSTUVWXYZ".FirstOrDefault(c => !used.Contains(c.ToString()));
            if (key == default) throw new InvalidDataException("Choose an unused boarding shortcut.");
            defaults["Board"] = "Ctrl+" + key;
        }
        settings.Keys = defaults;
        if (settings.Controls == null) throw new InvalidDataException("Missing Controls.");
        foreach(var action in new[]{"Crouch","Flashlight","Map","Push","PassengerBrake","Grip","BedSit"})
            if(!settings.Controls.ContainsKey(action)) settings.Inherited.Add(action);
        var local = DefaultControls();
        foreach (var pair in settings.Controls)
        {
            if (!local.ContainsKey(pair.Key)) throw new InvalidDataException("Unknown local control " + pair.Key);
            local[pair.Key] = pair.Value;
        }
        settings.Controls = local;
        return settings;
    }

    public static CrewSettings Read(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return new CrewSettings();
        var path = Path.Combine(directory, "HillCrew.json");
        if (!File.Exists(path)) return new CrewSettings();
        if (new FileInfo(path).Length > 32768) throw new InvalidDataException("HillCrew.json exceeds 32 KiB.");
        return Parse(File.ReadAllText(path));
    }
}

/// <summary>Only edge events leave this class. A held key across focus or menu changes stays inhibited until released.</summary>
public sealed class ControlRouter
{
    private readonly record struct Binding(ActionKind? Action, string Key, bool Ctrl);
    private readonly Binding[] bindings;
    private readonly HashSet<Binding> down = new(), inhibited = new();
    private readonly Action<Input> send;
    private readonly Action toggle;
    private bool inactive = true;

    public ControlRouter(CrewSettings settings, Action<Input> send, Action toggle)
    {
        this.send = send;
        this.toggle = toggle;
        bindings = settings.Keys.Select(pair => Resolve(Enum.Parse<ActionKind>(pair.Key), pair.Value))
            .Append(Resolve(null, settings.Help)).ToArray();
        if (bindings.Select(v => v.Key).Distinct().Count() != bindings.Length)
            throw new InvalidDataException("Use distinct base keys for Hill Crew actions and help.");
    }

    internal static string KeyName(string name) => Resolve(null, name).Key;

    private static Binding Resolve(ActionKind? action, string text)
    {
        text = text?.Trim() ?? "";
        bool ctrl = text.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase);
        string token = (ctrl ? text[5..] : text).Trim().ToLowerInvariant();
        string key = token switch
        {
            "[" => "leftBracketKey", "]" => "rightBracketKey", "\\" => "backslashKey",
            "," => "commaKey", "." => "periodKey", "/" => "slashKey", "-" => "minusKey", "=" => "equalsKey",
            "home" or "end" or "insert" or "delete" or "space" or "tab" or "enter" or "backspace" => token + "Key",
            "pageup" => "pageUpKey", "pagedown" => "pageDownKey",
            "leftshift" or "shift" => "leftShiftKey", "rightshift" => "rightShiftKey",
            "leftalt" => "leftAltKey", "rightalt" => "rightAltKey",
            _ when token.Length == 1 && token[0] is >= 'a' and <= 'z' => token + "Key",
            _ when token.Length == 1 && token[0] is >= '0' and <= '9' => "digit" + token + "Key",
            _ when token.StartsWith('f') && int.TryParse(token[1..], out var n) && n is >= 1 and <= 12 => "f" + n + "Key",
            _ => throw new InvalidDataException($"Invalid Hill Crew key '{text}' for {action?.ToString() ?? "help"}.")
        };
        return new Binding(action, key, ctrl);
    }

    public void Suspend()
    {
        if (inactive) return;
        inactive = true;
        foreach (var item in bindings)
            if (down.Remove(item) && item.Action is ActionKind a) send(new Input(a, false));
        inhibited.Clear();
    }

    public void Sample(bool allow, Func<string, bool> pressed)
    {
        if (!allow) { Suspend(); return; }
        bool ctrl = pressed("leftCtrlKey") || pressed("rightCtrlKey");
        foreach (var item in bindings)
        {
            bool raw = pressed(item.Key);
            bool held = raw && (!item.Ctrl || ctrl);
            if (!raw) inhibited.Remove(item);
            else if (inactive || !held) inhibited.Add(item);
            if (held && !inhibited.Contains(item))
            {
                if (!down.Add(item)) continue;
                if (item.Action is ActionKind a) send(new Input(a, true));
                else toggle();
            }
            else if (down.Remove(item) && item.Action is ActionKind a) send(new Input(a, false));
        }
        inactive = false;
    }
}

internal sealed class UnityKeys
{
    private readonly Type keyboard = Live.TypeOf("UnityEngine.InputSystem.Keyboard")
        ?? Live.TypeOf("Il2CppUnityEngine.InputSystem.Keyboard");
    private readonly Type application = Live.TypeOf("UnityEngine.Application");
    private readonly Type gameInput = Live.TypeOf("Il2Cpp.GameInput");
    private readonly Type map = Live.TypeOf("Il2Cpp.GameInput+Map");
    private readonly Dictionary<string, object> controls = new();
    private object current;
    public string ModeName { get; private set; } = "Waiting for input";
    internal Func<bool> Foreground { get; set; }

    public bool Active(bool usingOrbit)
    {
        // A second Unity process can start with isFocused set until its first
        // activation change. Optional native focus can veto but never grant it.
        if (Live.Get(application, "isFocused") is not true || Foreground?.Invoke() == false)
        { ModeName = "No focus"; return false; }
        return ReadControls(usingOrbit);
    }

    private bool ReadControls(bool usingOrbit)
    {
        object next = Live.Get(keyboard, "current");
        // Focus can return before the input system restores a reset keyboard.
        // Treat an explicit disconnect as a pause, never as a key release.
        // Older projections can omit either property.
        if (Live.Get(next, "added") is false || Live.Get(next, "enabled") is false) next = null;
        if (!ReferenceEquals(current, next)) { controls.Clear(); current = next; }
        if (current == null) { ModeName = "Keyboard unavailable"; return false; }
        ModeName = CurrentMap(usingOrbit);
        return ModeName == "Driving" || (usingOrbit && ModeName == "UIWithCameraZoomAndOrbit");
    }

    // Only GameSession's verified local peer path calls this. A client that
    // already had focus adds one blur map over Driving when windows switch.
    // Keep real input disabled and reject pauses, tools and unknown overlays.
    internal bool IsGameplay(bool usingOrbit)
    {
        object maps = Live.Call(gameInput, "GetActiveMaps");
        string name = ReadMap(maps, usingOrbit);
        if (name == "Driving" || (usingOrbit && name == "UIWithCameraZoomAndOrbit")) return true;
        return !usingOrbit && name == "GameHasNoFocus" && Live.Get(maps, "Length") is 2 or 2L &&
            MapAt(maps, 1)?.ToString() == "Driving";
    }

    private static object MapAt(object maps, int index) => maps is Array values ? values.GetValue(index) :
        Live.Call(maps, "get_Item", index) ?? Live.Call(maps, "get_Item", (long)index);

    private string CurrentMap(bool usingOrbit) => ReadMap(Live.Call(gameInput, "GetActiveMaps"), usingOrbit);

    private string ReadMap(object maps, bool usingOrbit)
    {
        // A pause menu can sit above our orbit map. Prefer the top active map over membership.
        object mode = Live.Get(maps, "Length") is > 0 or > 0L ? MapAt(maps, 0) : null;
        mode ??= Live.Get(gameInput, "CurrentMap");
        if (mode != null && !mode.GetType().IsEnum)
            mode = Live.Get(mode, "HasValue") is false ? null : Live.Get(mode, "Value") ?? Live.Get(mode, "value");
        if (mode == null && map?.IsEnum == true)
        {
            string name = usingOrbit ? "UIWithCameraZoomAndOrbit" : "Driving";
            if (Enum.TryParse(map, name, out var candidate) && Live.Call(gameInput, "IsMapActive", candidate) is true)
                mode = candidate;
        }
        return mode?.ToString() ?? "Input map unavailable";
    }

    public bool Pressed(string name)
    {
        if (current == null) return false;
        if (!controls.TryGetValue(name, out var control)) controls[name] = control = Live.Get(current, name);
        // A complete press and release can occur between two Unity updates.
        // Retain the edge for this frame only. The router still gates focus,
        // suppresses held keys on entry and emits exactly one release.
        return Live.Get(control, "isPressed") is true || Live.Get(control, "wasPressedThisFrame") is true;
    }
}
