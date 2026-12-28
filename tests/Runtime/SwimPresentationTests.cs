using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

internal static class SwimPresentationTests
{
    public static int Run()
    {
        int count = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Surface presentation: " + message);
            ++count;
        }
        Roof(Check);
        Water(Check);
        Strap(Check);
        return count;
    }

    private static void Strap(Action<bool,string> check)
    {
        foreach (int fps in new[] { 30, 60, 120 })
        foreach (int pitch in new[] { -72, 0, 65, 85 })
        foreach (bool moving in new[] { false, true })
        {
            var seen = new HumanRig(2);
            var normal = new HumanRig(2);
            var motion = new HandMotion();
            float dt = 1f/fps;
            bool stable = true, bent = false;
            for (int i = 0; i < fps*3; i++)
            {
                var pose = new Pose(2,new(0,-1.35f,moving ? i*dt*1.65f : 0),0,moving ? 1.65f : 0,true)
                {
                    Water = WaterMotion.Swimming,
                    Stroke = (i*dt*(moving ? .85f : .35f))%1,
                    SwimDirection = moving ? new(0,0,1) : default
                };
                var hand = motion.Sample(pose,pitch,true,dt,false,Panel.Off,Direction.Neutral,
                    Direction.Neutral,false,1000*i/fps,FirstPersonEye.Forward(pitch));
                seen.SetCarryDisplay(hand.CarryDisplay,pitch);
                normal.Walk(pose,dt);
                seen.Walk(pose,dt);
                if (i < fps/3) continue;
                stable &= Vector3.Distance(V(seen.Hand),V(normal.Hand)) < .0002f &&
                    seen.LeftPalm == normal.LeftPalm;
                var wrist = seen.Joints[(int)Joint.WristR];
                var forearm = wrist.P - seen.Joints[(int)Joint.ElbowR].P;
                bent |= !(Vector3.Dot(forearm,Vector3.Transform(-Vector3.UnitY,wrist.Q)) > 0);
            }
            string role = moving ? "swimming" : "treading";
            check(!bent,$"hook glove folds behind its cuff while {role}, {pitch} degrees at {fps} Hz");
            check(stable,$"camera changed hand reach or the free arm while {role}, {pitch} degrees at {fps} Hz");
        }
    }

    private sealed class Sounds : IImpactPlayer
    {
        internal readonly List<Hit> Heard = new();
        public bool Muted;
        public bool Play(Hit hit) { if (Muted) return false; Heard.Add(hit); return true; }
        public void Clear() => Heard.Clear();
        public void Dispose() => Clear();
    }

    private static void Water(Action<bool, string> check)
    {
        Hit[] first = ContactSequence(check, true);
        Hit[] peer = ContactSequence(check, false);
        check(first.SequenceEqual(peer), "the two listeners receive the same ordered hits and material variants");
        var all = first.Select(h => Impacts.Make(h.Cue, h.Ground, h.Variant)).ToArray();
        check(all.All(a => a[0] == 0 && a[^1] == 0 && a.All(f => float.IsFinite(f) && Math.Abs(f) < 1)
            && a.Max(v => Math.Abs(v)) > .15f), "bounded surface effects with a faded tail");
        check(all[0].Length < all[2].Length && all[2].Length < all[1].Length &&
            !all[2].SequenceEqual(all[3]) && all[2].SequenceEqual(Impacts.Make(first[2].Cue,
            first[2].Ground, first[2].Variant)), "distinct wade, entry and repeatable hand impacts");
        int failed = 0;
        using var crew = new CrewBus(new(1, 7, true, 0, .02f), (_, _) => ++failed);
        using var effects = new FieldEffects(crew, new Sounds());
        crew.Emit(new CrewState(7, Mode.Walking, default, default, -1, default));
        try
        {
            UnityEngine.GameObject.FailRender = true;
            for (uint i = 1; i <= 3; ++i)
                crew.Emit(new StepHeard(7, new(GroundKind.ShallowWater, default, .7f, true, false), i));
            check(failed == 1 && effects.StepCount == 3 && effects.RippleCount == 0 &&
                !UnityEngine.GameObject.All.Any(g => !g.Dead && g.Name == "HillCrew Ripple"),
                "absent renderer retires owned objects once and never cancels accepted sound");
        }
        finally { UnityEngine.GameObject.FailRender = false; }
    }

    private static Hit[] ContactSequence(Action<bool, string> check, bool own)
    {
        using var crew = new CrewBus(new(1, own ? 7 : 3, !own, 0, .02f));
        var sound = new Sounds();
        using var effects = new FieldEffects(crew, sound);
        var key = new Truck(20, 8);
        var vehicle = new UnityEngine.GameObject("Water source");
        var stock = (Il2Cpp.WaterParticlesManager)vehicle.AddComponent(typeof(Il2Cpp.WaterParticlesManager));
        if (own)
        {
            stock.waterRipplesParticleSystem = Stock("HorizontalBillboard");
            stock.waterSplashingParticleSystem = Stock("Billboard");
        }
        UnityEngine.ParticleSystem Stock(string mode)
        {
            var go = new UnityEngine.GameObject("Vehicle " + mode);
            var ps = (UnityEngine.ParticleSystem)go.AddComponent(typeof(UnityEngine.ParticleSystem));
            var draw = (UnityEngine.ParticleSystemRenderer)go.AddComponent(typeof(UnityEngine.ParticleSystemRenderer));
            draw.sharedMaterial = new UnityEngine.Material();
            draw.renderMode = Enum.Parse<UnityEngine.ParticleSystemRenderMode>(mode);
            return ps;
        }
        crew.Track(key, vehicle);
        var actor = new CrewState(7, Mode.Walking, key, default, -1, default);
        crew.Emit(actor);
        var rig = new HumanRig(7);
        var pose = new Pose(7, default, 0, 1.65f, false) { SurfaceY = .27f, Water = WaterMotion.Wading };
        effects.Prepare(rig, pose, own, 0);
        var wade = new StepHeard(7, new(GroundKind.ShallowWater, new(.2f, .27f, .1f), .49f, true, false), 1);
        crew.Emit(wade);
        crew.Emit(wade);
        check(effects.SurfaceCount == 1 && effects.RippleCount == 1 && effects.SurfaceCue == "Foot" &&
            effects.StepCount == 1 && effects.StockRipple == own && effects.StockSpray == own,
            "confirmed shallow step gives one splash ring with stock or fallback materials");
        UnityEngine.ParticleSystem Find(string label) =>
            (UnityEngine.ParticleSystem)UnityEngine.GameObject.All.Last(g => !g.Dead && g.Name == "HillCrew " + label)
                .GetComponent(typeof(UnityEngine.ParticleSystem));
        var ring = Find("Ripple");
        var mist = Find("Spray");
        var pulse = ring.Shots.Single();
        check(!ring.enableEmission && !ring.playOnAwake && ring.simulationSpace == UnityEngine.ParticleSystemSimulationSpace.World &&
            ring.gravityModifier == 0 && mist.gravityModifier == 1 &&
            Math.Abs(pulse.Point.y - .288f) < .001f && pulse.Point.x == .2f && pulse.Point.z == .1f &&
            mist.Shots.All(s => s.Point == pulse.Point && s.Speed.y > 0 &&
            Math.Abs(.018f + s.Speed.y * s.Life - 4.905f * s.Life * s.Life) < .001f),
            "both emitters stay at the measured surface with spray ending as it returns");
        var material = ((UnityEngine.ParticleSystemRenderer)ring.GetComponent(typeof(UnityEngine.ParticleSystemRenderer))).sharedMaterial;
        check(own ? material == ((UnityEngine.ParticleSystemRenderer)stock.waterRipplesParticleSystem
            .GetComponent(typeof(UnityEngine.ParticleSystemRenderer))).sharedMaterial :
            material.mainTexture.Applied && material.mainTexture.Palette[16,16].a == 0 &&
            material.mainTexture.Palette[16,29].a > .8f, "stock material identity or transparent original ring texture");
        crew.Advance(crew.Current with { NowMs = 120 });
        check(ring.Shots.Count == 2 && ring.Shots[1].Size > pulse.Size && ring.Shots[1].Tint.a < pulse.Tint.a,
            "one growing, fading ring without another impact");
        pose = pose with { Water = WaterMotion.Swimming, SurfaceY = 1.35f, SwimDirection = new(0,0,1) };
        if (!own) crew.Emit(new RemotePose(pose));
        // A peer can hear the entry before its visual interpolation catches up.
        effects.Prepare(rig, own ? pose : pose with { Water = WaterMotion.Wading }, own, 0);
        var enter = new StepHeard(7, new(GroundKind.ShallowWater, new(0, 1.35f, 0), 1, true, false), 2);
        var left = new StepHeard(7, new(GroundKind.ShallowWater, new(-.3f, 1.35f, .3f), .68f, true, false), 3);
        var right = new StepHeard(7, new(GroundKind.ShallowWater, new(.3f, 1.35f, .3f), .34f, false, false), 4);
        foreach (var sample in new[] { enter, left, right })
        {
            crew.Advance(crew.Current with { NowMs = crew.Current.NowMs + 600 });
            crew.Emit(sample);
            crew.Emit(wade);
        }
        check(sound.Heard.Select(s => s.Cue.ToString()).SequenceEqual(new[] { "Foot", "Splash", "Stroke", "Stroke" }) &&
            effects.RippleCount == 4 && effects.SprayCount == mist.Shots.Count && effects.LastSurface == right,
            "one source per accepted water pulse, no stale step or second boot sound");
        var result = sound.Heard.ToArray();
        sound.Muted = true;
        crew.Emit(right with { Sequence = 5 });
        check(effects.RippleCount == 5 && effects.StepCount == 4, "an unavailable audio voice does not hide the ripple");
        sound.Muted = false;
        if (!own) crew.Emit(new RemotePose(pose with { Water = WaterMotion.Dry, SurfaceY = 0 }));
        effects.Prepare(rig, pose with { Water = WaterMotion.Dry, SurfaceY = 0 }, own, 0);
        crew.Emit(new StepHeard(7, new(GroundKind.Dirt, default, .4f, false, true), 6));
        check(effects.SurfaceCount == 5 && sound.Heard.Last().Cue == Impact.Landing, "back on land");
        crew.Emit(actor with { Mode = Mode.Riding });
        crew.Emit(right with { Sequence = 7 });
        crew.Advance(crew.Current with { NowMs = 3000 });
        check(effects.ActiveRipples == 0 && effects.SurfaceCount == 5, "seated players cannot start a ripple");
        crew.Emit(new Reset(2, "course"));
        check(effects.RippleCount == 0 && effects.LastSurface == null && mist.owner.Dead && ring.owner.Dead &&
            (own ? !material.Dead && stock.waterRipplesParticleSystem.Shots.Count == 0 &&
             stock.waterRipplesParticleSystem.enableEmission && !stock.waterRipplesParticleSystem.owner.Dead :
             material.Dead && material.mainTexture.Dead), "only owned water resources destroyed");
        if (own)
        {
            UnityEngine.Object.Destroy(stock.waterRipplesParticleSystem.owner);
            UnityEngine.Object.Destroy(stock.waterSplashingParticleSystem.owner);
        }
        UnityEngine.Object.Destroy(vehicle);
        return result;
    }

    private static void Roof(Action<bool, string> check)
    {
        using var crew = new CrewBus(new(1, 7, false, 0, .02f));
        using var effects = new FieldEffects(crew);
        var key = new Truck(20, 7);
        var vehicle = new UnityEngine.GameObject("Moving roof");
        crew.Track(key, vehicle);
        var pose = new Pose(7, default, 0, 0, false)
        {
            Support = new RideContact(key, new(.18f, 1.65f, .06f), new(0, 1, 0))
        };
        var rig = new HumanRig(7);
        bool planted = true;
        for (int i = 0; i < 80; ++i)
        {
            float yaw = i * 1.8f;
            vehicle.transform.position = new(i * .15f, 2, 4);
            vehicle.transform.eulerAngles = new(12, yaw, 7);
            var rotation = Turn(12, yaw, 7);
            var origin = new Vector3(vehicle.transform.position.x, 2, 4);
            var p = origin + Vector3.Transform(V(pose.Support.LocalPoint), rotation);
            pose = pose with { Position = Game(p), Crouched = i is >= 15 and < 55, Yaw = yaw };
            effects.Prepare(rig, pose, true, 0);
            rig.Walk(pose, .02f);
            effects.Observe(rig);
            float Height(RigContact foot) => Vector3.Transform(V(foot.World) - origin, Quaternion.Conjugate(rotation)).Y;
            planted &= rig.OnDeck && MathF.Abs(Height(rig.LeftBoot) - 1.65f) < .001f &&
                MathF.Abs(Height(rig.RightBoot) - 1.65f) < .001f;
        }
        check(planted && effects.ContactCount == 0, "stationary on an inclined turning vehicle");
        crew.Forget(key);
        crew.Track(key with { Generation = 8 }, vehicle);
        effects.Prepare(rig, pose, true, 0);
        rig.Walk(pose, .02f);
        check(!rig.OnDeck && !rig.Seated, "replacement vehicle cannot capture a stale support pose");
        UnityEngine.Object.Destroy(vehicle);
    }
}

// Project just the signatures used by the water adapter. No graphics device.
namespace UnityEngine
{
    public readonly record struct Color32(byte r, byte g, byte b, byte a);
    public enum ParticleSystemSimulationSpace { Local, World }
    public enum ParticleSystemRenderMode { Billboard, HorizontalBillboard }
    public sealed class ParticleSystemRenderer : Renderer { public ParticleSystemRenderMode renderMode; }
    public sealed class ParticleSystem : Component
    {
        public readonly record struct Shot(Vector3 Point, Vector3 Speed, float Size, float Life, Color32 Tint);
        public readonly List<Shot> Shots = new();
        public bool playOnAwake = true, enableEmission = true, loop;
        public int maxParticles;
        public float gravityModifier;
        public ParticleSystemSimulationSpace simulationSpace;
        public Component GetComponent(Type type) => owner.GetComponent(type);
        public void Stop()
        {
            if (GetComponent(typeof(ParticleSystemRenderer)) == null) owner.AddComponent(typeof(ParticleSystemRenderer));
        }
        public void Clear() => Shots.Clear();
        public void Play() { }
        public void Emit(Vector3 at, Vector3 velocity, float size, float lifetime, Color32 color) =>
            Shots.Add(new(at, velocity, size, lifetime, color));
    }
}

namespace Il2Cpp
{
    public sealed class WaterParticlesManager : UnityEngine.Component
    {
        public UnityEngine.ParticleSystem waterSplashingParticleSystem, waterRipplesParticleSystem;
    }
}
