using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

// Offline projection. No speaker, mixer or audio files are opened.
namespace UnityEngine
{
    public enum LightType { Spot, Point }
    public enum LightShadows { None, Hard }
    public sealed class Light : Component
    {
        public bool enabled;
        public LightType type = LightType.Point;
        public Color color;
        public LightShadows shadows;
        public float intensity, range, spotAngle, innerSpotAngle, shadowBias, shadowNormalBias, shadowNearPlane;
    }
    public enum AudioRolloffMode { Logarithmic, Linear }
    public static class AudioListener
    {
        public static bool pause;
        public static float volume = 1;
    }
    public sealed class AudioClip : Object
    {
        public sealed record Samples(float[] Data);
        public int Count;
        public static bool Reject;
        public bool Loaded;
        public static AudioClip Create(string name, int length, int channels, int rate, bool stream) =>
            !Reject && channels == 1 && rate == Impacts.Rate && !stream ? new() { Count = length } : null;
        public bool SetData(Samples data, int offset) => Loaded = offset == 0 && data.Data.Length == Count;
    }
    public sealed class AudioSource : Component
    {
        public bool playOnAwake = true, isPlaying;
        public float volume, spatialBlend, dopplerLevel = 1, minDistance, maxDistance;
        public AudioRolloffMode rolloffMode;
        public AudioClip clip;
        public void Play() => isPlaying = clip.Loaded;
        public void Stop() => isPlaying = false;
    }
}

internal static partial class EffectsTests
{
    private sealed class Record : IImpactPlayer
    {
        internal readonly List<Hit> Sounds = new();
        public bool Play(Hit hit) { Sounds.Add(hit); return true; }
        public void Clear() => Sounds.Clear();
        public void Dispose() => Clear();
    }

    public static int Run()
    {
        int count = 0;
        void Require(bool ok, string message)
        {
            if (!ok) throw new Exception("Effects: " + message);
            ++count;
        }
        Contacts(Require);
        Doors(Require);
        Audio(Require);
        StudioAudio(Require);
        Bracing(Require);
        Lamps(Require);
        PairedLamp(Require);
        return count;
    }

    // Feed two independent sessions the same confirmed actor and vehicle
    // poses. Read back projected Light transforms, not the requested aim.
    private static void PairedLamp(Action<bool, string> check)
    {
        using var a = new CrewBus(new(1, 3, false, 0, .02f));
        using var b = new CrewBus(new(1, 8, true, 0, .02f));
        var soundsA = new Record();
        var soundsB = new Record();
        using var own = new FieldEffects(a, soundsA);
        using var peer = new FieldEffects(b, soundsB);
        var key = new Truck(8, 4);
        a.Track(key, new object()); b.Track(key, new object());
        var local = new HumanRig(3);
        var remote = new HumanRig(3);
        var walking = new CrewState(3, Mode.Walking, new(5, 2), default, -1, new(5, 6, -8));
        var actor = new Pose(3, walking.Position, 42, 0, true);
        var pose = new SeatPose(key, 1, new(12, 7, 58), new(0, 156, 9));
        void Both<T>(T v) { a.Emit(v); b.Emit(v); }
        Both(walking);
        bool riding = false;
        int frame = 0;
        void Step(float pitch)
        {
            long at = ++frame * 20;
            a.Advance(a.Current with { NowMs = at });
            b.Advance(b.Current with { NowMs = at });
            if (riding) { Both(pose); return; }
            own.Prepare(local, actor, true, pitch);
            peer.Prepare(remote, actor, false, 0);
            local.Walk(actor, .02f); remote.Walk(actor, .02f);
            own.Observe(local); peer.Observe(remote);
        }
        static (Vector3 origin, Vector3 forward, bool on) Beam(FieldEffects effects)
        {
            var light = (UnityEngine.Light)effects.Lamps[3].View.Beam;
            var p = light.owner.transform.position;
            var q = light.owner.transform.rotation;
            return (new(p.x, p.y, p.z), Vector3.Transform(Vector3.UnitZ,
                new Quaternion(q.x, q.y, q.z, q.w)), light.enabled);
        }
        foreach (float pitch in new[] { 0, 37, 83, -58, 25 })
        {
            riding = pitch == 25;
            if (riding) Both(walking with { Mode = Mode.Riding, Current = key, Seat = 1 });
            actor = actor with { Crouched = pitch == 37 || pitch == 83 };
            var direction = Vector3.Transform(Vector3.UnitZ, Skeleton.Turn(pitch, actor.Yaw));
            var message = new LampState(3, new(true, Skeleton.Game(direction)), false);
            Both(message);
            for (int i = 0; i < 20; ++i)
            {
                if (i % 5 == 0) Both(message);
                Step(pitch);
            }
            var l = Beam(own);
            var r = Beam(peer);
            check(l.on && r.on && Vector3.Distance(l.origin, r.origin) < .001f &&
                Vector3.Dot(direction, l.forward) > .9999f && Vector3.Dot(direction, r.forward) > .9999f,
                $"both perspectives share a settled beam origin and axis at {pitch} degrees");
        }
        Both(new LampState(3, default, false));
        for (int i = 0; i < 5; ++i) Step(25);
        check(!Beam(own).on && !Beam(peer).on && soundsA.Sounds.Count == 2 && soundsB.Sounds.Count == 2,
            "both users observe one click per real edge and no click per aim, stance or vehicle update");
        for (int i = 0; i < 20; ++i) Step(25);
        check(own.Lamps.Count == 0 && peer.Lamps.Count == 0, "both displays retire their light after stow");
    }

    private static void Lamps(Action<bool, string> check)
    {
        foreach (var mesh in new[] { LampKit.Casing(), LampKit.Lens(), LampKit.Button(), LampKit.Clamp() })
        {
            bool solid = mesh.Triangles.Count > 10 && mesh.Vertices.Count == mesh.Tints.Count;
            for (int i = 0; i < mesh.Triangles.Count; i += 3)
            {
                var a = mesh.Vertices[mesh.Triangles[i]];
                var b = mesh.Vertices[mesh.Triangles[i + 1]];
                var c = mesh.Vertices[mesh.Triangles[i + 2]];
                solid &= Vector3.Cross(b - a, c - a).LengthSquared() > 1e-20f;
            }
            check(solid && mesh.Vertices.All(v => v.Length() < .20f), "original lamp geometry and real scale");
        }
        check(MathF.Abs(LampKit.Lens().Vertices.Max(p => p.Z) - LampKit.LensZ) < .0001f &&
            MathF.Abs(LampKit.Button().Vertices.Max(p => p.Y) - HumanRig.Switch(0).Y) < .0001f,
            "lamp button matches travel origin and lens ends ahead of the reflector");

        var forward = new LampState(3, new LampAim(true, new(0, 0, 1)), false);
        var off = forward with { Value = default };
        foreach (int fps in new[] { 30, 60, 120 })
        {
            var strokes = new LampMotion();
            int clicks = 0;
            for (int i = 0; i < fps * 2; ++i)
            {
                var frame = new Frame(1, 3, false, i * 1000 / fps, 1f / fps);
                if (i % (fps / 10) == 0) strokes.Accept(i < fps ? forward.Value : default, false);
                if (strokes.Advance(frame))
                {
                    clicks++;
                    check(strokes.Press == 1 && strokes.Raised == 1 && strokes.Powered == (i < fps) &&
                        !strokes.Advance(frame), "one switch edge at full depression despite camera redraw");
                }
            }
            check(strokes.Stowed && clicks == 2, $"two completed toggles at {fps} Hz");
        }

        using var crew = new CrewBus(new(1, 3, false, 0, .02f));
        var sounds = new Record();
        using var effects = new FieldEffects(crew, sounds);
        var key = new Truck(15, 2);
        crew.Track(key, new object());
        var walking = new CrewState(3, Mode.Walking, new(9, 1), default, -1, default);
        var partner = walking with { Player = 8, Home = key };
        var seat = walking with { Mode = Mode.Riding, Current = key, Seat = 1 };
        crew.Emit(walking);
        crew.Emit(partner);
        var me = new HumanRig(3);
        var friend = new HumanRig(8);
        var pose = new Pose(3, default, 0, 0, true);
        var bench = new SeatPose(key, 1, new(4, 7, 5), new(0, 90, 0));
        bool riding = false;
        void Step(int count)
        {
            void Walk(HumanRig body)
            {
                var actor = pose with { Player = body.Player };
                effects.Prepare(body, actor, body == me, 0);
                body.Walk(actor, .02f);
                effects.Observe(body);
            }
            for (int i = 0; i < count; i++)
            {
                crew.Advance(crew.Current with { NowMs = crew.Current.NowMs + 20 });
                if (riding) crew.Emit(bench); else Walk(me);
                Walk(friend);
            }
        }
        crew.Emit(forward);
        Step(4);
        crew.Emit(off);
        Step(9);
        check(effects.Lamps.Count == 0 && sounds.Sounds.Count == 0, "interrupted draw stays dark and silent");
        crew.Emit(forward);
        Step(5);
        crew.Emit(forward);
        Step(11);
        var local = effects.Lamps[3];
        var spot = (UnityEngine.Light)local.View.Beam;
        var owner = spot.owner;
        check(local.Motion.Press == 1 && spot.enabled && spot.type == UnityEngine.LightType.Spot &&
            spot.innerSpotAngle < spot.spotAngle && spot.shadows == UnityEngine.LightShadows.Hard &&
            spot.range > 15 && spot.color.r > spot.color.b && sounds.Sounds.Single().Cue == Impact.Switch,
            "click and warm directed shadowed light coincide");
        check(Vector3.Distance(local.World.Point(HumanRig.Switch(1)), Skeleton.V(me.LeftThumbPad.World)) < .001f &&
            owner.transform.position.z > local.World.P.Z + LampKit.LensZ,
            "the held hook does not displace the switch or the lens");
        var peer = forward with { Player = 8, Snapshot = true };
        crew.Emit(peer);
        Step(1);
        check(effects.Lamps[8].Motion.Powered && effects.Lamps[8].Motion.Press == 0 &&
            sounds.Sounds.Count == 1, "late join reconstructs a lit peer with no replay");
        var aim = forward with { Value = new(true, new(1, 0, 0)) };
        crew.Emit(aim);
        Step(5);
        check(local.Motion.Direction.X > .999f && effects.Lamps[8].Motion.Direction.Z > .999f &&
            sounds.Sounds.Count == 1, "independent directions, no click on aim change");
        var remoteSpot = (UnityEngine.Light)effects.Lamps[8].View.Beam;
        crew.Emit(new MemberLeft(8, key));
        check(remoteSpot.owner.Dead && !owner.Dead, "disconnect removes only the peer's beam");

        crew.Emit(seat);
        riding = true;
        Step(1);
        check(local.World.P.Z < bench.World.Z - .70f && local.World.P.Y > bench.World.Y &&
            local.Display == local.World, "the mount follows the passenger window on the rotating truck");
        var camera = UnityEngine.Camera.main;
        try
        {
            UnityEngine.Camera.main = new UnityEngine.Camera();
            var t = UnityEngine.Camera.main.transform;
            t.position = new(1, 2, 3);
            t.rotation = new(0, 0, 0, 1);
            var origin = owner.transform.position;
            effects.RenderPassenger(true);
            effects.RenderPassenger(true);
            check(local.Eye && local.Display.P.X < 1 && local.Display.P.Z > 3 &&
                owner.transform.position == origin && local.Thumb.HasValue &&
                UnityEngine.GameObject.All.Count(o => !o.Dead && o.active && o.Name == "HillCrew.PassengerLamp") == 1,
                "one first-person sleeve, same world beam across late redraws");
            effects.RenderPassenger(false);
            check(!local.Eye && local.Display == local.World && !local.Thumb.HasValue &&
                UnityEngine.GameObject.All.All(o => o.Dead || !o.active || o.Name != "HillCrew.PassengerLamp"),
                "orbit restores only the exterior lamp");
            crew.Emit(off);
            Step(5);
            effects.RenderPassenger(true);
            check(!spot.enabled && sounds.Sounds.Count == 2 &&
                Vector3.Distance(Skeleton.V(local.Thumb.Value), local.Display.Point(HumanRig.Switch(1))) < .001f,
                "passenger thumb presses the actual switch and turns off the same beam");
            Step(20);
            check(owner.Dead && effects.Lamps.Count == 0, "fully stowed props retire");
        }
        finally { UnityEngine.Camera.main = camera; }

        crew.Emit(forward with { Snapshot = true });
        Step(1);
        var oldSpot = (UnityEngine.Light)effects.Lamps[3].View.Beam;
        crew.Advance(crew.Current with { NowMs = crew.Current.NowMs + 650 });
        check(oldSpot.owner.Dead && effects.Lamps[3].View == null, "a missing seat retires its light source");
        crew.Emit(forward);
        Step(20);
        check(effects.Lamps[3].Motion.Powered && sounds.Sounds.Count == 2,
            "a returning seat restores the confirmed beam without another click");
        crew.Forget(key);
        crew.Track(key with { Generation = 3 }, new object());
        Step(1);
        check(effects.Lamps.Count == 0 && sounds.Sounds.Count == 2, "no beam inherited by a replacement truck");
        crew.Emit(walking with { Mode = Mode.Driving });
        crew.Emit(forward);
        check(effects.Lamps.Count == 0, "a driver has no personal passenger light");
        crew.Emit(walking);
        riding = false;
        crew.Emit(forward with { Snapshot = true });
        Step(1);
        crew.Emit(new Reset(2, "reconnect"));
        check(effects.Lamps.Count == 0 && effects.Clicks == 0 &&
            UnityEngine.GameObject.All.All(o => o.Dead || o.Name is not ("HillCrew.PassengerLamp" or "HillCrew Beam")),
            "no stale light, sleeve or click on reset");
    }

    private static void Bracing(Action<bool, string> check)
    {
        using var crew = new CrewBus(new(1, 3, false, 0, .02f));
        using var gear = new Equipment(crew);
        crew.Register(gear);
        using var effects = new FieldEffects(crew, new Record());
        var key = new Truck(15, 2);
        var input = new CrewState(3, Mode.Walking, key, default, -1, default);
        var pose = new Pose(3, default, 0, 0, false);
        var panel = new Shove(key, new(0, .95f, .74f), new(0, 0, 1), true);
        var first = new ShoveApplied(3, 7, panel);
        var rig = new HumanRig(3);
        crew.Track(key, new object());
        crew.Emit(input);
        HandPose Step(int frames)
        {
            HandPose state = default;
            for (int i = 0; i < frames; i++)
            {
                crew.Advance(crew.Current with { NowMs = crew.Current.NowMs + 20 });
                state = gear.Prepare(pose, true, 0, false);
                rig.SetEquipment(state.Raised, new(state.Center, state.Rotation), state.ThumbPad, state.IndexPad);
                effects.Prepare(rig, pose, true, 0);
                rig.Walk(pose, .02f);
                effects.Observe(rig);
            }
            return state;
        }
        var line = new WinchReadback(key, 13, true, 5, 0, false, false);
        crew.Emit(line);
        crew.Emit(new Decision(new Request(1, 3, 8, new Intent(ActionKind.Clip, key)), true, ""));
        check(Step(16).Raised == 1 && !gear.InUse(3), "an idle controller can be stowed for a push");
        crew.Emit(new Intent(ActionKind.ReelIn, key, Cable: 13));
        check(gear.InUse(3), "a moving control occupies the operator's hand");
        crew.Emit(new Intent(ActionKind.Stop, key, Cable: 13));
        crew.Emit(first);
        for (int i = 0; i < 5; ++i)
        {
            Step(5);
            crew.Emit(first);
        }
        check(Step(1).Raised == 0 && rig.PushWeight == 1 &&
            MathF.Abs(rig.RightPalm.World.Z - .74f) < .001f, "the same contribution can stay active on heartbeats");
        crew.Emit(first with { Value = panel with { Active = false } });
        crew.Emit(first);
        crew.Emit(first with { Sequence = 6 });
        check(Step(16).Raised == 1 && rig.PushWeight == 0, "release restores the controller despite delayed pulses");
        crew.Emit(first with { Sequence = 8 });
        Step(24);
        crew.Emit(first with { Sequence = 8 });
        Step(9);
        check(rig.PushWeight == 0, "350 ms of silence retires the press permanently");
        crew.Emit(first with { Sequence = 9 });
        Step(8);
        check(rig.PushWeight == 1, "a fresh press works after contact returns");
        crew.Forget(key);
        crew.Track(key with { Generation = 3 }, new object());
        crew.Emit(first with { Sequence = 10 });
        Step(8);
        check(rig.PushWeight == 0, "a replacement truck cannot inherit the brace");
        crew.Track(key, new object());
        crew.Emit(first with { Sequence = 11 });
        Step(8);
        crew.Emit(input with { Mode = Mode.Riding, Seat = 1, Current = key });
        crew.Emit(first with { Sequence = 12 });
        Step(8);
        check(rig.PushWeight == 0, "seat transition cancels the reach");
        crew.Emit(input);
        crew.Emit(first with { Sequence = 13 });
        Step(8);
        crew.Emit(new MemberLeft(3, key));
        crew.Emit(first with { Sequence = 14 });
        Step(8);
        check(rig.PushWeight == 0, "a departed player stays clear");
        pose = pose with { Carrying = true };
        Step(1);
        check(gear.InUse(3), "a hook occupies the hand even if its line has not been clipped");
    }

    private static void Doors(Action<bool, string> check)
    {
        using var crew = new CrewBus(new(1, 2, true, 0, .02f));
        var recorded = new Record();
        var key = new Truck(21, 5);
        var car = new UnityEngine.GameObject("Fixture truck");
        car.transform.position = new(10, 20, 30);
        crew.Track(key, car);
        using var effects = new FieldEffects(crew, recorded);
        var seated = new CrewState(2, Mode.Driving, key, key, 0, default);
        crew.Emit(seated);
        crew.Emit(seated);
        crew.Emit(new Decision(new Request(1, 2, 3, new Intent(ActionKind.Exit, key)), false, "blocked"));
        check(recorded.Sounds.Count == 0, "replayed cabin state and failed exit stay silent");
        var exit = new DoorClosed(2, key, 0, false, 2);
        crew.Emit(exit);
        crew.Emit(exit);
        crew.Emit(exit with { Sequence = 1 });
        check(effects.DoorCount == 1 && recorded.Sounds.Single() is { Cue: Impact.Door, World.X: < 10 } &&
            effects.DoorPosition.Y == 21, "one sound at the left door handle");
        crew.Emit(new DoorClosed(7, key, 1, true, 2));
        check(effects.DoorCount == 2 && effects.DoorPosition.X > 10,
            "opposite passenger transition with its own sequence");
        car.transform.eulerAngles = new(0, 90, 0);
        crew.Emit(exit with { Sequence = 3, Entering = true });
        check(effects.DoorPosition.Z > 31, "handle follows truck rotation");
        crew.Forget(key);
        crew.Emit(exit with { Sequence = 4 });
        check(effects.DoorCount == 3, "a removed truck cannot play a late door close");
        check(effects.IncomingDoors == 6 && effects.LocatedDoors == 3, "separate accepted and unresolved doors");
        crew.Emit(new Reset(2, "course"));
        check(effects.DoorCount == 0 && recorded.Sounds.Count == 0, "reset clears voices and counters");
        UnityEngine.Object.Destroy(car);
    }

    private static void Audio(Action<bool, string> check)
    {
        foreach (var material in Enum.GetValues<GroundKind>())
        {
            var a = Impacts.Make(Impact.Foot, material, 0);
            var b = Impacts.Make(Impact.Foot, material, 1);
            check(a.All(float.IsFinite) && a[0] == 0 && a[^1] == 0 && a.Max(MathF.Abs) is > .08f and < 1 &&
                !a.SequenceEqual(b) && a.SequenceEqual(Impacts.Make(Impact.Foot, material, 0)),
                material + " deterministic variations with clean attack and tail");
        }
        using var crew = new CrewBus(new(1, 1, false, 0, .02f));
        using var sound = new SpatialAudio(crew);
        var hit = new Hit(Impact.Switch, GroundKind.Unknown, new(11, 4, 3), .7f, 0);
        UnityEngine.AudioListener.pause = true;
        check(!sound.Play(hit) && UnityEngine.AudioListener.pause, "listener pause is respected");
        UnityEngine.AudioListener.pause = false;
        UnityEngine.AudioClip.Reject = true;
        try
        {
            check(!sound.Play(hit) && sound.Stage == "clip allocation" && sound.Plays == 0 &&
                sound.Failure != null, "failed map-load allocation produces a diagnostic without credit");
        }
        finally { UnityEngine.AudioClip.Reject = false; }
        check(!sound.Play(hit), "a failed voice is not reallocated on every immediate contact");
        crew.Advance(crew.Current with { NowMs = 1501 });
        check(sound.Play(hit), "projected playback");
        check(sound.Failure == null && sound.Stage == "unity" && sound.Plays == 1,
            "next contact recovers after map load");
        var owner = UnityEngine.GameObject.All.Single(o => !o.Dead && o.Name == "HillCrew Impact");
        var source = owner.Components.OfType<UnityEngine.AudioSource>().Single();
        var clip = source.clip;
        check(source.isPlaying && source.spatialBlend == 1 && !source.playOnAwake &&
            source.minDistance < source.maxDistance && source.rolloffMode == UnityEngine.AudioRolloffMode.Linear &&
            source.dopplerLevel == 0 && owner.transform.position.x == 11 && source.volume is > 0 and < .7f,
            "spatial playback with bounded falloff at the world contact");
        source.Stop();
        check(sound.Play(hit) && source.isPlaying && clip == source.clip, "idle voice and clip reused");
        for (int i = 0; i < 11; ++i) check(sound.Play(hit), "overlapping voices");
        check(!sound.Play(hit), "bounded pool");
        sound.Clear();
        check(owner.Dead && !source.isPlaying && clip.Dead &&
            UnityEngine.GameObject.All.All(o => o.Name != "HillCrew Impact" || o.Dead), "all resources released");
    }
}
