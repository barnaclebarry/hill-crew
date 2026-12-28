#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Effects;

internal interface IImpactPlayer : IDisposable
{
    bool Play(Hit hit);
    void Clear();
}

// Only this adapter touches Unity. No game mixer, existing source, output
// device or listener settings are changed. A busy pool drops the new sound.
internal sealed class SpatialAudio : IImpactPlayer
{
    private sealed record Voice(object Owner, object Transform, object Source);
    private readonly List<Voice> voices = new(12);
    private readonly Dictionary<(Impact, GroundKind, int), object> clips = new();
    private GameAudio? game;
    private long retryAfter;
    private readonly ICrew bus;
    internal object? LastSource { get; private set; }
    internal string Stage { get; private set; } = "idle";
    internal string? Failure { get; private set; }
    internal int Plays { get; private set; }
    internal GameAudio.Start? LastStart { get; private set; }
    internal object? ObserveChannel() => game?.Observe();
    internal bool Reserved => game?.Reserved == true;

    internal SpatialAudio(ICrew bus) => this.bus = bus;

    internal void Warm()
    {
        if (Reserved) return;
        try
        {
            if (Live.Get(AudioType("AudioSettings"), "unityAudioDisabled") is true)
                (game ??= new GameAudio()).Warm();
        }
        catch (Exception)
        {
            // A not-yet-loaded projection can still resolve on first play.
        }
    }

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static Type AudioType(string name)
    {
        var type = Live.TypeOf("UnityEngine." + name);
        // Unity may use only its FMOD integration before our first sound,
        // leaving this projected module unloaded.
        return type ?? Assembly.Load("UnityEngine.AudioModule").GetType("UnityEngine." + name, true)!;
    }

    private static void Destroy(object value)
    {
        if (Live.Alive(value)) Live.Call(Live.TypeOf("UnityEngine.Object"), "Destroy", value);
    }

    private Voice? AvailableVoice()
    {
        for (int i = voices.Count - 1; i >= 0; --i)
        {
            var voice = voices[i];
            if (!Live.Alive(voice.Owner) || !Live.Alive(voice.Source))
            {
                Destroy(voice.Owner);
                voices.RemoveAt(i);
            }
            else if (Live.Get(voice.Source, "isPlaying") is false) return voice;
        }
        if (voices.Count >= 12) return null;
        Stage = "source type";
        var type = AudioType("AudioSource");
        var owner = Activator.CreateInstance(Live.TypeOf("UnityEngine.GameObject"), "HillCrew Impact")!;
        try
        {
            var native = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", type);
            var added = Live.Call(owner, "AddComponent", native ?? type);
            Stage = "source projection";
            var source = Live.Project(added, type) ?? Live.Component(owner, type);
            Check(Live.Alive(source), "audio component");
            Stage = "spatial source";
            Check(Live.Set(source, "playOnAwake", false) &&
                Live.Set(source, "spatialBlend", 1f) && Live.Set(source, "dopplerLevel", 0f) &&
                Live.Set(source, "minDistance", 1.45f) && Live.Set(source, "maxDistance", 22f) &&
                Live.Set(source, "rolloffMode", Enum.Parse(AudioType("AudioRolloffMode"), "Linear")),
                "spatial source");
            var next = new Voice(owner, Live.Get(owner, "transform"), source!);
            voices.Add(next);
            return next;
        }
        catch { Destroy(owner); throw; }
    }

    private static bool Upload(object clip, float[] samples)
    {
        if (Live.Invoke(clip, "SetData", out var result, samples, 0)) return result is true;
        // IL2CPP exposes the normal SetData samples as a projected float
        // array. Construct its managed wrapper only once per cached sound.
        foreach (var method in clip.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            if (method.Name != "SetData" || method.GetParameters() is not { Length: 2 } args ||
                args[1].ParameterType != typeof(int)) continue;
            var convert = args[0].ParameterType.GetConstructor(new[] { typeof(float[]) });
            if (convert == null) continue;
            var data = convert.Invoke(new object[] { samples });
            return method.Invoke(clip, new[] { data, 0 }) is true;
        }
        return false;
    }

    private object Clip(Hit hit)
    {
        var key = (hit.Cue, hit.Ground, hit.Variant & 3);
        if (clips.TryGetValue(key, out var clip) && Live.Alive(clip)) return clip;
        var samples = Impacts.Make(key.Cue, key.Ground, key.Item3);
        Stage = "clip allocation";
        clip = Live.Call(AudioType("AudioClip"), "Create", $"HillCrew {hit.Cue} {hit.Ground}",
            samples.Length, 1, Impacts.Rate, false);
        Check(Live.Alive(clip), "clip allocation");
        try
        {
            Stage = "clip samples";
            Check(Upload(clip, samples), "clip samples");
            Stage = "clip retention";
            var flags = Live.TypeOf("UnityEngine.HideFlags");
            if (flags != null) Live.Set(clip, "hideFlags", Enum.Parse(flags, "DontUnloadUnusedAsset"));
            return clips[key] = clip;
        }
        catch { Destroy(clip); throw; }
    }

    public bool Play(Hit hit)
    {
        if (bus.Current.NowMs < retryAfter) return false;
        try
        {
            Stage = "listener";
            var listener = AudioType("AudioListener");
            if (Live.Get(listener, "pause") is true || Live.Get(listener, "volume") is float level && level <= 0)
            {
                Stage = "listener muted";
                return false;
            }
            float gain = hit.Cue switch { Impact.Door => .68f, Impact.Switch => .34f, _ => .49f };
            gain *= Math.Clamp(hit.Strength, 0, 1);
            // Both signed-in clients report unityAudioDisabled and 0 Hz.
            // Leave that global switch alone. Use the active Studio session.
            if (Live.Get(Live.TypeOf("UnityEngine.AudioSettings"), "unityAudioDisabled") is true)
            {
                game ??= new GameAudio();
                try
                {
                    if (!game.Play(hit, gain)) return false;
                    LastSource = null;
                    LastStart = game.Last;
                    ++Plays;
                    Failure = null;
                    return true;
                }
                finally { Stage = game.Stage; }
            }
            Stage = "voice";
            var voice = AvailableVoice();
            if (voice == null) { Stage = "pool full"; return false; }
            var clip = Clip(hit);
            Stage = "clip binding";
            Check(Live.Set(voice.Transform, "position", Live.Vector(hit.World)) &&
                Live.Set(voice.Source, "volume", gain) &&
                Live.Set(voice.Source, "clip", clip), Stage);
            Stage = "play";
            Check(Live.Invoke(voice.Source, "Play", out _) && Live.Get(voice.Source, "isPlaying") is true, Stage);
            LastSource = voice.Source;
            LastStart = null;
            ++Plays;
            Failure = null;
            Stage = "unity";
            return true;
        }
        catch (Exception ex)
        {
            // An early map-load failure must not silence every future effect.
            retryAfter = bus.Current.NowMs + 1500;
            string error = Stage + " / " + ex.GetBaseException().GetType().Name;
            if (Failure != error) bus.Report("Effects", "Spatial audio unavailable (" + error + ")");
            Failure = error;
            return false;
        }
    }

    public void Clear()
    {
        game?.Clear();
        LastStart = null;
        foreach (var voice in voices)
        {
            if (Live.Alive(voice.Source)) Live.Call(voice.Source, "Stop");
            Destroy(voice.Owner);
        }
        voices.Clear();
        foreach (var clip in clips.Values) Destroy(clip);
        clips.Clear();
        LastSource = null;
        retryAfter = Plays = 0;
        Stage = "idle";
        Failure = null;
    }

    public void Dispose() => Clear();
}
