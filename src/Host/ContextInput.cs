using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HillCrew.Host;

// All inputs here are local UI / movement intents. Only the resolved interaction
// or a held lever ever crosses the crew protocol.
public enum LocalButton
{
    Use, Menu, View, Sprint, Jump, Reel, Pay, Cancel, Crouch, Flashlight, Map, Push,
    PassengerBrake, Grip, BedSit
}

public sealed class ContextInput
{
    private readonly string[] fields;
    private uint before, held, inhibited;
    private bool active;
    public readonly string Conflicts;

    public ContextInput(CrewSettings settings)
    {
        var names = Enum.GetNames<LocalButton>();
        fields = new string[names.Length];
        // Old Ctrl chords can coexist with the plain key. Explicitly customized
        // plain actions win over the inherited defaults, without rewriting JSON.
        var legacy = settings.Keys.Values.Append(settings.Help)
            .Where(s => !s.Trim().StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase))
            .Select(ControlRouter.KeyName).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var aliases = new List<string>();
        foreach (var button in Enum.GetValues<LocalButton>().OrderBy(b=>settings.Inherited.Contains(b.ToString())))
        {
            var action = button.ToString();
            if (!settings.Controls.TryGetValue(action, out var name) || name == null ||
                name.Trim().StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a single key for Controls." + action);
            var field = ControlRouter.KeyName(name);
            bool duplicate = !seen.Add(field);
            // Existing maps may already use the newly introduced defaults.
            if (duplicate && !settings.Inherited.Contains(action))
                throw new InvalidDataException("Duplicate key in Controls for " + action);
            if (duplicate || legacy.Contains(field)) aliases.Add(action);
            else fields[(int)button] = field;
        }
        Conflicts = string.Join(", ", aliases);
    }

    public void Reset()
    {
        before = held = inhibited = 0;
        active = false;
    }

    // Consume keys already down when the menu closes while allowing a new
    // press next frame. Reset() instead waits for a clean sample on refocus.
    public void ConsumeHeld()
    {
        inhibited |= held;
        before = held = 0;
    }

    // Suppress one ground-only action until released without interrupting
    // an existing grip, lever, camera gesture or shoreline jump.
    internal void Consume(LocalButton key)
    {
        uint bit=Bit(key);
        inhibited |= held & bit;
        before &= ~bit;
        held &= ~bit;
    }

    public void Sample(bool allow, Func<string,bool> pressed)
    {
        if (!allow) { Reset(); return; }
        before = held;
        uint raw = 0;
        for (int i=0; i<fields.Length; ++i)
            if (fields[i] != null && pressed(fields[i])) raw |= 1u << i;
        if (!active || pressed("leftCtrlKey") || pressed("rightCtrlKey")) inhibited |= raw;
        inhibited &= raw;
        held = raw & ~inhibited;
        active = true;
    }

    private static uint Bit(LocalButton key) => 1u << (int)key;
    public bool Down(LocalButton key) => (held & Bit(key)) != 0;
    public bool Press(LocalButton key) => (held & ~before & Bit(key)) != 0;
    public bool Release(LocalButton key) => (before & ~held & Bit(key)) != 0;
    public bool Bound(LocalButton key) => fields[(int)key] != null;
}
