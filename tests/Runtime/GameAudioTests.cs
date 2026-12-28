using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HillCrew.Effects;
using HillCrew.Host;
using HillCrew.V1;

// Small projections for the game's Studio/Core boundary. No device is opened.
namespace UnityEngine
{
    public static class AudioSettings { public static bool unityAudioDisabled; }
}

namespace Il2CppFMODUnity
{
    public static class RuntimeManager
    {
        public static bool IsInitialized;
        public static Il2CppFMOD.Studio StudioSystem = new();
        public static Il2CppFMOD.Core CoreSystem = new();
    }
}

namespace Il2CppFMOD
{
    public enum RESULT { OK, ERROR }
    public enum SOUND_FORMAT { NONE, PCMFLOAT }
    public enum TIMEUNIT { MS }
    [Flags] public enum MODE { OPENMEMORY = 1, OPENRAW = 2, CREATESAMPLE = 4, LOOP_OFF = 8, _3D = 16, _3D_LINEARROLLOFF = 32 }
    public struct VECTOR { public float x, y, z; }
    public struct CREATESOUNDEXINFO
    {
        public int cbsize, defaultfrequency, numchannels;
        public uint length;
        public SOUND_FORMAT format;
    }
    public sealed record Bytes(byte[] Value);
    public sealed class Clip
    {
        public bool Released;
        public RESULT release() { Released = true; return RESULT.OK; }
    }
    public sealed class Studio
    {
        public bool Muted, Sfx;
        public bool Cold;
        public int Reservations;
        public RESULT lockChannelGroup() { ++Reservations; return RESULT.OK; }
        public RESULT unlockChannelGroup() { --Reservations; return RESULT.OK; }
        public RESULT getBus(string path, out Studio bus)
        {
            bus = this;
            return path == (Sfx ? "bus:/SFX" : "bus:/") ? RESULT.OK : RESULT.ERROR;
        }
        public RESULT getChannelGroup(out Studio group) { group = this; return Cold ? RESULT.ERROR : RESULT.OK; }
        public RESULT getMute(out bool mute) { mute = Muted; return RESULT.OK; }
        public RESULT getPaused(out bool paused) { paused = false; return RESULT.OK; }
        public RESULT getVolume(out float gain) { gain = 1; return RESULT.OK; }
    }
    public sealed class Core
    {
        public int handle = 18;
        public readonly List<Clip> Samples = new();
        public readonly List<Voice> Voices = new();
        public bool hasHandle() => true;
        public RESULT createSound(Bytes samples, MODE flags, ref CREATESOUNDEXINFO info, out Clip sound)
        {
            sound = new();
            if ((int)flags != 63 || info.cbsize != Marshal.SizeOf(info) || info.numchannels != 1 ||
                info.length != samples.Value.Length || info.format != SOUND_FORMAT.PCMFLOAT ||
                info.defaultfrequency != Impacts.Rate) return RESULT.ERROR;
            Samples.Add(sound);
            return RESULT.OK;
        }
        public RESULT playSound(Clip sound, Studio group, bool paused, out Voice voice)
        {
            voice = new(Voices.Count + 12);
            if (!paused || group.Muted || sound.Released) return RESULT.ERROR;
            Voices.Add(voice);
            return RESULT.OK;
        }
        public RESULT get3DNumListeners(out int count) { count = 1; return RESULT.OK; }
        public RESULT get3DListenerAttributes(int index, out VECTOR origin, out VECTOR velocity,
            out VECTOR direction, out VECTOR up)
        {
            origin = new() { y = 1.55f };
            velocity = up = default;
            direction = new() { z = 1 };
            return RESULT.OK;
        }
    }
    public sealed class Voice
    {
        private VECTOR at;
        private float gain, depth;
        private readonly int index;
        private bool paused = true;
        public bool Stopped;
        public Voice(int index) => this.index = index;
        public RESULT getIndex(out int value) { value = index; return RESULT.OK; }
        public RESULT set3DAttributes(ref VECTOR p, ref VECTOR v) { at = p; return RESULT.OK; }
        public RESULT get3DAttributes(out VECTOR p, out VECTOR v) { p = at; v = default; return RESULT.OK; }
        public RESULT set3DMinMaxDistance(float min, float max) => min < max ? RESULT.OK : RESULT.ERROR;
        public RESULT set3DLevel(float value) { depth = value; return RESULT.OK; }
        public RESULT get3DLevel(out float value) { value = depth; return RESULT.OK; }
        public RESULT setVolume(float value) { gain = value; return RESULT.OK; }
        public RESULT getVolume(out float value) { value = gain; return RESULT.OK; }
        public RESULT setPaused(bool value) { paused = value; return RESULT.OK; }
        public RESULT getPaused(out bool value) { value = paused; return RESULT.OK; }
        public RESULT isPlaying(out bool value) { value = !paused && !Stopped; return RESULT.OK; }
        public RESULT stop() { Stopped = true; return RESULT.OK; }
    }
}

internal static partial class EffectsTests
{
    private static void StudioAudio(Action<bool, string> check)
    {
        var core = Il2CppFMODUnity.RuntimeManager.CoreSystem;
        var studio = Il2CppFMODUnity.RuntimeManager.StudioSystem;
        UnityEngine.AudioSettings.unityAudioDisabled = true;
        try
        {
            using var bus = new CrewBus(new(1, 1, true, 0, .02f));
            using var audio = new SpatialAudio(bus);
            using var effects = new FieldEffects(bus, audio);
            var step = new StepHeard(1, new Footstep(GroundKind.Mud, new(2, 0, 3), .7f, true, false), 1);
            var truck = new Truck(1, 1);
            bus.Emit(new CrewState(1, Mode.Walking, truck, default, -1, default));
            bus.Emit(step);
            check(effects.AcceptedSteps == 1 && effects.StepCount == 0 && audio.Stage == "studio",
                "disabled Unity audio with unavailable game mixer gets no playback credit");
            Il2CppFMODUnity.RuntimeManager.IsInitialized = true;
            studio.Muted = true;
            bus.Emit(step with { Sequence = 2 });
            check(audio.Stage == "studio muted" && core.Samples.Count == 0, "studio mute respected");
            studio.Muted = false;
            bus.Emit(step with { Sequence = 3 });
            bus.Emit(step with { Sequence = 3 });
            check(effects.IncomingSteps == 4 && effects.AcceptedSteps == 3 && effects.StepCount == 1 &&
                effects.StepAudio is { Channel:12, Origin.X:2, Origin.Z:3, Gain: > .3f and < .4f, Spatial:1,
                    Playing:true, Paused:false, Route:"bus:/", Listeners:1, Listener.Y:1.55f, Forward.Z:1 },
                "read playing world-space voice and the actual listener " + audio.Failure);
            bus.Emit(step with { Sequence = 7 });
            check(core.Samples.Count == 1 && core.Voices.Count == 2 && effects.StepCount == 2,
                "cache original samples, preserve simultaneous voices");
            core.Voices[1].Stopped = true;
            check(Live.Get(audio.ObserveChannel(), "playing") is false &&
                effects.StepAudio?.Playing == true, "onset and a later silent sample stay distinct");
            bus.Emit(new Reset(2, "reset"));
            check(core.Voices.TrueForAll(x => x.Stopped) && core.Samples.TrueForAll(x => x.Released) &&
                audio.LastStart == null && effects.StepAudio == null, "release only owned sounds and voices");
            studio.Sfx = true;
            studio.Cold = true;
            bus.Emit(new CrewState(1, Mode.Driving, truck, truck, 0, default));
            bus.Emit(new CrewState(1, Mode.Driving, truck, truck, 0, default));
            check(studio.Reservations == 1 && audio.Plays == 0, "prepare cold SFX group once before first door");
            studio.Cold = false; // asynchronous Studio command has completed
            var car = new UnityEngine.GameObject("startup");
            bus.Track(truck, car);
            bus.Emit(new DoorClosed(1, truck, 0, false, 1));
            check(effects.DoorCount == 1 && effects.DoorAudio is { Route:"bus:/SFX", Playing:true },
                "first driver exit plays through the existing game effects group");
            bus.Emit(new Reset(3, "next map"));
            check(studio.Reservations == 0, "balance exactly our own channel group reservation");
            UnityEngine.Object.Destroy(car);
        }
        finally
        {
            UnityEngine.AudioSettings.unityAudioDisabled = false;
            Il2CppFMODUnity.RuntimeManager.IsInitialized = false;
            core.Voices.Clear();
            core.Samples.Clear();
            studio.Muted = studio.Sfx = studio.Cold = false;
            studio.Reservations = 0;
        }
    }
}
