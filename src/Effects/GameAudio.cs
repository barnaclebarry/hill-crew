#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Effects;

// For the game's existing FMOD Studio session when Unity's separate mixer
// is disabled. Only channels and samples created by this mod are writable.
internal sealed class GameAudio
{
    internal sealed record Start(string Route, int Channel, Vec Origin, float Gain, float Spatial, bool Playing,
        bool Paused, int Listeners, Vec? Listener, Vec? Forward);

    internal Start? Last { get; private set; }
    private readonly Dictionary<(Impact, GroundKind, int), object> sounds = new();
    private readonly List<object> channels = new(12);
    private object? owner;
    private object? reservation;
    internal bool Reserved => reservation != null;
    private string? route;

    internal string Stage { get; private set; } = "studio";
    private object? channelAtStart;

    private static bool Ok(object target, string method, params object?[] args) =>
        Live.Invoke(target, method, out var result, args) && result?.ToString() == "OK";

    private static object? Read(object target, string method)
    {
        object?[] args = { null };
        return Ok(target, method, args) ? args[0] : null;
    }

    // The native game can already be playing sounds before any managed
    // mod has loaded its Studio projection.
    private static Type Project(string fullName) => Live.TypeOf(fullName) ??
        Assembly.Load("Il2CppFMODUnity").GetType(fullName, true)!;
    private static Type TypeOf(string name) => Project("Il2CppFMOD." + name);

    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Spatial channel");
    }

    private object? Group(object studio)
    {
        // Prefer the installed effects group. If the bank doesn't expose one,
        // use the game's Studio master group so the same pause and mute apply.
        foreach (string path in route == null ? new[] { "bus:/SFX", "bus:/" } : new[] { route })
        {
            object?[] args = { path, null };
            if (!Ok(studio, "getBus", args) || args[1] is not object bus) continue;
            route = path;
            if (Read(bus, "getMute") is true || Read(bus, "getPaused") is true ||
                Read(bus, "getVolume") is float volume && volume <= 0)
            {
                Stage = "studio muted";
                return null;
            }
            return Read(bus, "getChannelGroup");
        }
        return null;
    }

    private object Sound(object core, Hit hit)
    {
        var key = (hit.Cue, hit.Ground, hit.Variant & 3);
        if (sounds.TryGetValue(key, out var cached)) return cached;
        Stage = "sample format";
        var samples = Impacts.Make(key.Cue, key.Ground, key.Item3);
        var data = new byte[samples.Length * sizeof(float)];
        Buffer.BlockCopy(samples, 0, data, 0, data.Length);
        var info = Activator.CreateInstance(TypeOf("CREATESOUNDEXINFO"))!;
        Require(Live.Set(info, "cbsize", Marshal.SizeOf(info)) &&
            Live.Set(info, "length", (uint)data.Length) && Live.Set(info, "numchannels", 1) &&
            Live.Set(info, "defaultfrequency", Impacts.Rate) &&
            Live.Set(info, "format", Enum.Parse(TypeOf("SOUND_FORMAT"), "PCMFLOAT")));
        // OPENMEMORY copies the bytes synchronously. No pinned buffer or
        // unmanaged callbacks survive createSound.
        var mode = Enum.Parse(TypeOf("MODE"), "OPENMEMORY, OPENRAW, CREATESAMPLE, LOOP_OFF, _3D, _3D_LINEARROLLOFF");
        Stage = "sample upload";
        foreach (var method in core.GetType().GetMethods())
        {
            if (method.Name != "createSound" || method.GetParameters() is not { Length: 4 } args ||
                args[0].ParameterType.GetConstructor(new[] { typeof(byte[]) }) is not { } wrap) continue;
            object?[] input = { wrap.Invoke(new object[] { data }), mode, info, null };
            Require(Ok(core, "createSound", input) && input[3] != null);
            return sounds[key] = input[3]!;
        }
        throw new MissingMethodException("createSound");
    }

    // The first door can precede the game's first native SFX voice. Studio
    // creates groups asynchronously. Request the normal SFX group on joining
    // the cabin, without playing a silent sample or stalling for a flush.
    internal void Warm()
    {
        if (reservation != null || !Session(out var studio, out _)) return;
        object?[] args = { "bus:/SFX", null };
        if (!Ok(studio, "getBus", args) || args[1] is not object bus || !Ok(bus, "lockChannelGroup")) return;
        reservation = bus;
        route = "bus:/SFX";
    }

    private bool Session(out object studio, out object core)
    {
        Stage = "studio";
        studio = core = null!;
        var manager = Project("Il2CppFMODUnity.RuntimeManager");
        if (Live.Get(manager, "IsInitialized") is not true) return false;
        studio = Live.Get(manager, "StudioSystem");
        core = Live.Get(manager, "CoreSystem");
        if (studio == null || Live.Call(core, "hasHandle") is not true) return false;
        var handle = Live.Get(core, "handle");
        if (owner != null && !Equals(owner, handle)) Clear();
        owner = handle;
        return true;
    }

    internal bool Play(Hit hit, float gain)
    {
        if (!Session(out var studio, out var core)) return false;
        Stage = "studio group";
        var group = Group(studio);
        if (group == null) return false;
        for (int i = channels.Count - 1; i >= 0; --i)
            if (Read(channels[i], "isPlaying") is not true) channels.RemoveAt(i);
        if (channels.Count >= 12) { Stage = "pool full"; return false; }
        var sound = Sound(core, hit);
        Stage = "studio play";
        object?[] args = { sound, group, true, null };
        Require(Ok(core, "playSound", args) && args[3] != null);
        var channel = args[3]!;
        try
        {
            Stage = "studio source";
            var vector = TypeOf("VECTOR");
            var position = Activator.CreateInstance(vector)!;
            Require(Live.Set(position, "x", hit.World.X) && Live.Set(position, "y", hit.World.Y) &&
                Live.Set(position, "z", hit.World.Z) && Ok(channel, "set3DAttributes", position,
                    Activator.CreateInstance(vector)) && Ok(channel, "set3DMinMaxDistance", 1.45f, 22f) &&
                Ok(channel, "set3DLevel", 1f) && Ok(channel, "setVolume", gain));
            Stage = "studio readback";
            object?[] observed = { null, null };
            if (!Ok(channel, "get3DAttributes", observed) || !Live.TryPosition(observed[0], out var point) ||
                Read(channel, "getVolume") is not float volume || !(volume > 0) ||
                Read(channel, "get3DLevel") is not float spatial || !(spatial >= .95f) ||
                !Ok(channel, "setPaused", false) || Read(channel, "isPlaying") is not true)
                throw new InvalidOperationException("Inactive channel");
            int listeners = Read(core, "get3DNumListeners") as int? ?? 0;
            object?[] listener = { 0, null, null, null, null };
            Vec? ear = null, front = null;
            if (listeners > 0 && Ok(core, "get3DListenerAttributes", listener))
            {
                if (Live.TryPosition(listener[1], out var origin)) ear = origin;
                if (Live.TryPosition(listener[3], out var direction)) front = direction;
            }
            if (Read(channel, "getPaused") is not false || Read(channel, "getIndex") is not int index)
                throw new InvalidOperationException("Channel paused");
            channels.Add(channel);
            channelAtStart = channel;
            Last = new(route!, index, point, volume, spatial, true, false, listeners, ear, front);
            Stage = "fmod";
            return true;
        }
        catch { Ok(channel, "stop"); throw; }
    }

    // Read on demand by the opt-in proof only. A short impact often ends
    // before the next frame. The readback at onset is retained separately.
    internal object? Observe()
    {
        if (channelAtStart == null) return null;
        int active = 0;
        foreach (var channel in channels)
            if (Read(channel, "isPlaying") is true) ++active;
        object?[] position = { null, Enum.Parse(TypeOf("TIMEUNIT"), "MS") };
        return new
        {
            active, playing = Read(channelAtStart, "isPlaying") is true,
            virtualized = Read(channelAtStart, "isVirtual"),
            audibility = Read(channelAtStart, "getAudibility"),
            elapsedMs = Ok(channelAtStart, "getPosition", position) ? position[0] : null
        };
    }

    internal void Clear()
    {
        // FMOD owns its core and groups. Never release or reconfigure either.
        var manager = owner != null ? Project("Il2CppFMODUnity.RuntimeManager") : null;
        if (owner != null && Live.Get(manager, "IsInitialized") is true &&
            Equals(owner, Live.Get(Live.Get(manager, "CoreSystem"), "handle")))
        {
            foreach (var channel in channels) Ok(channel, "stop");
            foreach (var sound in sounds.Values) Ok(sound, "release");
            if (reservation != null) Ok(reservation, "unlockChannelGroup");
        }
        channels.Clear();
        sounds.Clear();
        owner = channelAtStart = reservation = null;
        route = null;
        Last = null;
    }
}
