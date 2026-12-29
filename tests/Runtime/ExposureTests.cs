using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;
using U=UnityEngine;

internal static partial class ExposureTests
{
    private sealed class Field : IWeatherPort,ISurfaceProbe
    {
        internal Sky Sky;
        internal GroundKind Surface;
        internal bool Roof,Wall,Closed;
        public bool TrySurface(Vec at,out BootSurface surface)
        {
            surface=new(Surface,default,0,default);
            return at.Y<.11f && Surface!=GroundKind.Unknown;
        }
        public bool Clear(Vec from,Vec to) => to.Y>from.Y+10 ? !Roof : !Wall;
        public Sky ReadSky() => Sky;
        public void ReadTires(TruckView owner,Action<TireContact> touch,Action<WheelSpray> throwSpray) { }
        public void Reset() => Closed=true;
    }

    private static readonly Truck Home=new(57,2), Partner=new(61,3);
    private static readonly CrewState Walker=new(2,Mode.Walking,Home,default,-1,default);
    private static readonly Pose Idle=new(2,default,0,0,false);
    private static readonly Sky Rain=new(true,false,false,false), Snow=new(false,true,false,false);
    private static readonly AreaWear Dirt=new(220,201,145,0);

    internal static int Run()
    {
        int passed=0;
        void Check(bool value,string message)
        {
            if (!value) throw new InvalidOperationException("Exposure "+message);
            ++passed;
        }
        Climate(Check);
        GravelDust(Check);
        SideStation(Check);
        Delivery(Check);
        CleanEcho(Check);
        Projection(Check);
        Wheels(Check);
        Render(Check);
        return passed;
    }

    private static void CleanEcho(Action<bool,string> check)
    {
        using var bus=new CrewBus(new(1,2,false,0,.1f));
        var actor=new HumanRig(2);
        actor.Walk(Idle,.1f);
        using var fx=new FieldWeather(bus,id=>id==2 ? actor : null,new Field());
        var states=new List<Wear>();
        using var writes=bus.On<Wear>(states.Add);
        bus.Emit(Walker);
        void Tick(int count)
        {
            for (int i=0;i<count;i++) bus.Advance(bus.Current with { NowMs=bus.Current.NowMs+100 });
        }
        Tick(30);
        check(states.Count==0,"a clean join does not start a heartbeat");
        var damp=new Wear(new(0,0,0,1),default,default,default);
        bus.Emit(new WearState(2,damp,true));
        Tick(8);
        check(states.Count(s=>s==default)==1 && states[^1]==default && actor.Coating==default,"last drop dried");
        int first=states.Count;
        // The authority can throttle closely spaced arrivals. Losing the
        // last change must not strand a permanent dirty snapshot.
        bus.Emit(new WearState(2,damp,false));
        bus.Emit(new WearState(4,default,false));
        Tick(19);
        check(states.Count==first+1 && states[^1]==default,"one quiet retry until the actual owner receives the clean echo");
        bus.Emit(new WearState(2,default,false));
        Tick(48);
        check(states.Count==first+1,"acknowledged dry layers remain silent");
    }

    private static void Climate(Action<bool,string> check)
    {
        var field=new Field();
        var rig=new HumanRig(2);
        var stain=new Weathering();
        void Run(Pose pose,int count,Sky sky=default)
        {
            for (int i=0;i<count;++i)
            {
                rig.Walk(pose with { Stroke=i*.085f%1 },.1f);
                stain.Advance(rig,false,sky,field,field,.1f);
            }
        }
        Run(Idle,25);
        check(stain.Value==default,"clean and unexposed player");
        field.Surface=GroundKind.Mud;
        Run(Idle,20);
        var first=stain.Value;
        check(first.Boots.Mud>10 && first.Boots.Wetness>0 && first.Hands==default && first.Coat==default,
            "standing mud affects only supported boot surfaces");
        field.Surface=GroundKind.Sand;
        Run(Idle,20);
        check(stain.Value.Boots.Sand>10 && stain.Value.Boots.Mud==first.Boots.Mud,
            "sand and mud persist independently");
        stain.Step(new(GroundKind.Mud,default,1,true,true));
        check(stain.Value.Coat.Mud>0 && stain.Value.Hands==default,"splash above the soles on landing");
        field.Surface=GroundKind.Unknown;
        stain.Restore(new(Dirt,Dirt,Dirt,Dirt));
        Run(Idle with { Water=WaterMotion.Wading,SurfaceY=.18f },25);
        var wade=stain.Value;
        check(wade.Boots.Mud==0 && wade.Boots.Sand==0 && wade.Boots.Snow==0 && wade.Boots.Wetness==255 &&
            wade.Skin.Mud==Dirt.Mud && wade.Coat.Mud==Dirt.Mud && wade.Hands.Mud==Dirt.Mud,
            "ankle-deep water leaves dry upper garments alone");
        Run(Idle with { Water=WaterMotion.Swimming,SurfaceY=1.35f,SwimDirection=new(0,0,1) },50);
        var wash=stain.Value;
        check(wash.Hands.Mud==0 && wash.Coat.Mud==0 && wash.Coat.Sand==0 && wash.Coat.Snow==0 &&
            wash.Coat.Wetness>220 && wash.Hands.Wetness>220 && wash.Skin.Mud>0,
            "swimming washes the submerged layers while the face is out of water");
        stain.Restore(default);
        field.Roof=true;
        Run(Idle,40,Snow);
        check(stain.Value==default,"roof stops snowfall");
        field.Roof=false;
        Run(Idle,100,Snow);
        var frost=stain.Value;
        check(frost.Coat.Snow>120 && frost.Skin.Snow>120 && frost.Hands.Snow>120,"exposed snow accumulates");
        Run(Idle,30);
        check(stain.Value.Skin.Snow<frost.Skin.Snow && stain.Value.Skin.Snow>0 && stain.Value.Hands.Wetness>0,
            "gradual melt leaves the gloves damp");
        Run(Idle,200);
        check(stain.Value.Coat.Snow==0 && stain.Value.Coat.Wetness>0,"snow finishes melting before the coat dries");
        stain.Restore(new(Dirt,Dirt,Dirt,Dirt));
        field.Roof=true;
        Run(Idle,25,Rain);
        check(stain.Value.Skin.Mud==Dirt.Mud,"shelter retains stains");
        field.Roof=false;
        Run(Idle,25,Rain);
        check(stain.Value.Skin.Mud<Dirt.Mud && stain.Value.Hands.Sand<Dirt.Sand &&
            stain.Value.Coat.Wetness>0,"rain wets and cleans exposed skin, gloves and coat");
    }

    private static void GravelDust(Action<bool,string> check)
    {
        using var bus=new CrewBus(new(1,2,true,0,.1f));
        var field=new Field { Surface=GroundKind.Gravel };
        var actor=new HumanRig(2);
        actor.Walk(Idle,.1f);
        bus.Register<ISurfaceProbe>(field);
        using var fx=new FieldWeather(bus,id=>id==2 ? actor : null,field);
        bus.Emit(Walker);
        bus.Emit(new TruckView(Partner,4,new(0,0,-2),2));
        var source=new WheelSpray(Partner,1,GroundKind.Gravel,new(0,.16f,-2),new(0,3.6f,7),.99f);
        void Tick(int count)
        {
            for (int i=0;i<count;i++) bus.Advance(bus.Current with { NowMs=bus.Current.NowMs+100 });
        }
        bus.Emit(new StepHeard(2,new(GroundKind.Gravel,default,1,false,false),1));
        field.Wall=true;
        bus.Emit(new SpraySeen(4,source,1));
        Tick(15);
        check(actor.Coating==default,"no passive gravel coating from steps, standing or an obstructed plume");
        field.Wall=false;
        bus.Emit(new SpraySeen(4,source,2));
        Tick(4);
        check(actor.Coating.Coat.Sand is >0 and <24 && actor.Coating.Coat.Mud==0 && actor.Coating.Coat.Wetness==0,
            "clear gravel impact leaves a light, dry dust layer");
        actor.Walk(Idle with {Water=WaterMotion.Swimming,SurfaceY=1.35f},.1f);
        Tick(15);
        check(actor.Coating.Coat.Sand==0 && actor.Coating.Coat.Wetness>0,"immersion washes off gravel dust");
    }

    private static void SideStation(Action<bool,string> check)
    {
        // Synthetic, glove-relative examples inspired by the slow tyre
        // trials. A plume near the person need not reach a garment, and
        // a grazing contact need not change its packed colour.
        var actor=new HumanRig(2);
        var stance=Idle with { Crouched=true,Yaw=-60 };
        for(int i=0;i<25;i++) actor.Walk(stance,.02f);
        var palm=actor.LeftPalm.World;
        var field=new Field();
        var wear=new Weathering();
        // 0.719 m to the glove along the plume, 0.626 m of reach.
        var shortJet=new WheelSpray(Partner,3,GroundKind.Gravel,
            Game(V(palm)-new Vector3(.47f,.54f,-.07f)),new(.4f,.48f,-.04f),.15f);
        check(!wear.Spray(actor,shortJet,field,out var miss) && miss==SprayContact.Miss &&
            wear.Value==default,"short outward gravel plume falls below the crouched glove");

        var outward=shortJet with { Origin=Game(V(palm)-new Vector3(.34f,.44f,-.01f)),
            Velocity=new(.42f,.63f,.07f) };
        field.Wall=true;
        check(!wear.Spray(actor,outward,field,out var blocked) && blocked.Covered &&
            blocked.Point==palm && wear.Value==default,"covered glove takes no dust");

        field.Wall=false;
        // These two independent doses straddle the half-step rounding
        // boundary at approximately 0.45 and 0.58 of one 8-bit unit.
        var slower=outward with { Velocity=Game(.9f*V(outward.Velocity)) };
        check(wear.Spray(actor,slower,field,out var graze) && graze.Point==palm &&
            graze.Before==graze.After && wear.Value==default,"no colour change from a grazing contact");
        wear.Restore(default); // Do not accumulate the previous fractional dose.
        check(wear.Spray(actor,outward,field,out var visible) && visible.Point==palm &&
            !visible.Covered && wear.Value==new Wear(default,new(0,1,0,0),default,default),
            "unobstructed low-speed spray changes only the glove by one dust step");
    }

    private static void Delivery(Action<bool,string> check)
    {
        using var bus=new CrewBus(new(1,2,true,0,.05f));
        var field=new Field();
        bus.Register<ISurfaceProbe>(field);
        var actor=new HumanRig(2);
        var partner=new HumanRig(4);
        var late=new HumanRig(7);
        actor.Walk(Idle,.05f);
        partner.Walk(Idle with {Player=4},.05f);
        bool joined=false;
        using var fx=new FieldWeather(bus,id=>id switch { 2=>actor,4=>partner,7 when joined=>late,_=>null },field);
        bus.Register(fx);
        var sent=new List<Wear>();
        using var observer=bus.On<Wear>(sent.Add);
        var truck=new TruckView(Partner,4,new(0,0,-2),0);
        bus.Track(Partner,new object());
        bus.Emit(Walker);
        bus.Emit(Walker with {Player=4,Home=Partner});
        bus.Emit(truck);
        void Tick(int n)
        {
            for (int i=0;i<n;++i) bus.Advance(bus.Current with { NowMs=bus.Current.NowMs+50 });
        }
        Tick(60);
        check(sent.Count==0,"idle clean crew sends no layer changes");
        var step=new StepHeard(2,new(GroundKind.Sand,default,.85f,false,false),1);
        bus.Emit(step);
        Tick(8);
        var walked=actor.Coating;
        bus.Emit(step);
        bus.Emit(step with { Player=4 });
        Tick(8);
        check(walked.Boots.Sand>0 && actor.Coating==walked && partner.Coating==default,
            "one local foot contact, duplicate and remote have no additional effect");
        var source=new WheelSpray(Partner,1,GroundKind.Mud,new(0,.16f,-2),new(0,3.6f,7),.99f);
        void Splash(WheelSpray value,uint id) => bus.Emit(new SpraySeen(4,value,id));
        field.Wall=true;
        Splash(source,1);
        check(fx.LastContact is { Area:>=0,Covered:true } blocked && blocked.Before==blocked.After,
            "blocked spray records a covered point, never a deposit");
        field.Wall=false;
        Splash(source with {Velocity=new(0,0,-7)},2);
        check(fx.LastContact==SprayContact.Miss,"travelling away never reaches a joint");
        Splash(source with {Velocity=new(8,0,0)},3);
        Splash(source with {Origin=new(0,0,-7)},4);
        Splash(source with {Truck=Partner with {Generation=5}},5);
        check(fx.Sprayed==0,"cover, opposite direction, beside the cone, range and reused network ID");
        Splash(source,6);
        Splash(source,6);
        Splash(source,4);
        Tick(8);
        check(fx.Sprayed==1 && actor.Coating.Coat.Mud>0 && partner.Coating==default,
            "one observed spray, one operator exposure and a clean source");
        check(fx.LastReceipt==new SpraySeen(4,source,6) && fx.LastContact is {Area:2,Covered:false} hit &&
            hit.After.Mud>hit.Before.Mud && hit.After.Mud==actor.Coating.Coat.Mud,
            "record the actual dose on the accepted wheel sequence, not a stale repeat");
        bus.Emit(new WearState(4,actor.Coating,false));
        var stained=actor.Coating;
        check(partner.Coating==stained,"both peers show the accepted layers");
        bus.Emit(Walker with {Player=7,Home=new(80,1)});
        bus.Emit(new WearState(7,stained,true));
        joined=true;
        Tick(2);
        check(late.Coating==stained && fx.Sprayed==1,"snapshot precedes model creation without replaying spray");
        var ride=Walker with {Mode=Mode.Riding,Current=Partner,Seat=2};
        bus.Emit(ride);
        field.Sky=Rain;
        Splash(source,7);
        check(fx.LastContact==null && fx.LastReceipt.Sequence==7,"the seated observer has a receipt without a hit");
        Tick(20);
        check(fx.Sprayed==1 && actor.Coating.Coat.Mud==stained.Coat.Mud &&
            FieldWeather.Appearance(bus,2)==actor.Coating,"cabin shields the passenger without changing gloves");
        bus.Emit(Walker);
        int before=sent.Count;
        Tick(80);
        check(sent.Count>before && sent.Count-before<=16 && actor.Coating.Coat.Wetness>100,"at most four layer packets per second");
        field.Sky=default;
        bus.Emit(new WearState(2,new(Dirt,Dirt,Dirt,Dirt),true));
        for (int n=0;n<100;++n)
        {
            actor.Walk(Idle with { Water=WaterMotion.Swimming,SurfaceY=1.35f,SwimDirection=new(0,0,1),Stroke=.0425f*n%1 },.05f);
            Tick(1);
        }
        var clean=sent.Last();
        bus.Emit(new WearState(4,clean,false));
        bus.Emit(new WearState(2,stained,false));
        check(partner.Coating==clean && actor.Coating==clean && clean.Hands.Mud==0 && clean.Coat.Snow==0 &&
            clean.Boots.Wetness==255 && clean.Coat.Sand==0,"accepted swim wash persists on both peers across stale local echo");
        actor.Walk(Idle,.05f);
        bus.Forget(Partner);
        Splash(source,8);
        check(fx.LastSpray==source && fx.Sprayed==1,"removed truck cannot spray");
        bus.Emit(new MemberLeft(4,Partner));
        bus.Emit(new WearState(4,stained,false));
        check(partner.Coating==default && fx.Sprayed==1,"missing source and departed actor cannot restart exposure");
        bus.Emit(new Reset(2,"travel"));
        check(actor.Coating==default && late.Coating==default && field.Closed && fx.Sent==0,
            "scene transition clears appearance and native references");
    }

    // Cost sample for the managed pose/renderer bridge only. The fixture
    // can't time GPU skinning, IL2CPP or an actual player's frame rate.
    private static void Render(Action<bool,string> check)
    {
        using var view=new UnityHumanView();
        var rigs=new HumanRig[4];
        var models=new object[4];
        for (int i=0;i<rigs.Length;++i)
        {
            var r=rigs[i]=new HumanRig(61+i);
            r.Walk(Idle with { Player=r.Player },.02f);
            view.Draw(r);
            models[i]=((System.Collections.IDictionary)Live.Get(view,"models"))[r.Player];
            if (i==0) view.SetEyeView(r.Player,true);
        }
        var stained=new Wear(Dirt,Dirt,Dirt,Dirt);
        void RenderFrame(int n,bool weather)
        {
            for (int i=0;i<rigs.Length;++i)
            {
                var actor=rigs[i];
                actor.Walk(new(actor.Player,new(i,0,n*.04f),0,2.4f,false),1f/60);
                actor.Coating=weather && n/15%2==0 ? stained : default;
                view.Draw(actor);
            }
        }
        for (int i=0;i<40;++i) RenderFrame(i,false);
        double Measure(bool weather)
        {
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for (int i=0;i<180;++i) RenderFrame(i,weather);
            return timer.Elapsed.TotalMilliseconds/180;
        }
        var dry=Measure(false);
        check(models.All(m=>Live.Get(m,"PaletteUpdates") is 0),"steady actors never rewrite the palette");
        var changing=Measure(true);
        check(models.All(m=>Live.Get(m,"PaletteUpdates") is 12 && Live.Get(m,"Surface") is Wear w && w==default),
            "one palette update per accepted change for all four actors");
        check(Live.Get(models[0],"EyeView") is true && models.Skip(1).All(m=>Live.Get(m,"EyeView") is false),
            "the two camera presentations keep their visibility policy");
        Console.WriteLine($"Exposure fixture, four characters, 180 managed poses per pass. Clean {dry:F3} ms/frame, 4 Hz wear {changing:F3} ms/frame, 48 atlas applies.");

        using var lamp=new UnityHumanView.LampSleeve(rigs[0].Jacket,false);
        using var lever=new UnityHumanView.LampSleeve(rigs[0].Jacket,true);
        var basis=new Link(Vector3.Zero,Quaternion.Identity);
        var cabin=new HumanRig(rigs[0].Player);
        cabin.Walk(Idle with { Player=cabin.Player },.02f);
        static U.Color[] Inks(object model) => ((U.Texture2D)Live.Get(model,"Atlas")).Palette.Cast<U.Color>().ToArray();
        foreach (var layers in new[] { stained,stained with { Hands=new(0,0,0,255) },default })
        {
            rigs[0].Coating=layers;
            view.Draw(rigs[0]);
            lamp.Draw(cabin,basis,layers);
            var left=Inks(Live.Get(lamp,"model"));
            lamp.Hide();
            lever.Draw(cabin,basis,layers);
            var right=Inks(Live.Get(lever,"model"));
            check(right.SequenceEqual(left) && left.SequenceEqual(Inks(models[0])),
                "switching from a passenger lamp to a brake grip reuses the current exterior palette");
            lever.Hide();
        }
    }

    private sealed class Plume
    {
        [StructLayout(LayoutKind.Explicit,Size=132)]
        public record struct Particle
        {
            [FieldOffset(0)] public U.Vector3 m_Position;
            [FieldOffset(12)] public U.Vector3 m_Velocity;
            [FieldOffset(100)] public uint m_RandomSeed;
            [FieldOffset(108)] public float m_Lifetime;
            [FieldOffset(112)] public float m_StartLifetime;
        }

        public U.ParticleSystemSimulationSpace simulationSpace=U.ParticleSystemSimulationSpace.World;
        public int particleCount => Samples.Length;
        internal Particle[] Samples=Array.Empty<Particle>();
        public int GetParticles([Out] Particle[] target,int count,int offset) =>
            throw new InvalidOperationException("the pinned non-ref [Out] stub must never be called");
        internal int Reads,LastOffset;
        internal bool TooMany,Fail;
        public int GetParticlesWithNativeArray(IntPtr particles,int particlesLength,int size,int offset)
        {
            if (particles==IntPtr.Zero || particlesLength!=96 || size!=Math.Min(particlesLength,particleCount) ||
                offset!=particleCount-size) throw new ArgumentException("bad particle window");
            ++Reads;
            LastOffset=offset;
            if (Fail) throw new InvalidOperationException("particle system retired");
            for (int i=0;i<size;++i)
                Marshal.StructureToPtr(Samples[offset+i],IntPtr.Add(particles,i*132),false);
            return TooMany ? size+1 : size;
        }
    }

    [StructLayout(LayoutKind.Explicit,Size=132)]
    private struct WrongOffsets
    {
        [FieldOffset(0)] public U.Vector3 m_Position;
        [FieldOffset(12)] public U.Vector3 m_Velocity;
        [FieldOffset(104)] public uint m_RandomSeed;
        [FieldOffset(108)] public float m_Lifetime;
        [FieldOffset(112)] public float m_StartLifetime;
    }

    private sealed class WrongOrder
    {
        public int GetParticlesWithNativeArray(IntPtr particles,int particlesLength,int offset,int size) =>
            throw new InvalidOperationException("swapped parameters");
    }

    private static void Projection(Action<bool,string> check)
    {
        using var bus=new CrewBus(new(1,2,true,0,.05f));
        var sensor=new WeatherPort(bus);
        var source=new Plume();
        const string copy="GetParticlesWithNativeArray";
        var known=typeof(Plume).GetMethod(copy);
        check(ParticleReadback.Matches(typeof(Plume.Particle),known) &&
            !ParticleReadback.Matches(typeof(U.Vector3),known) &&
            !ParticleReadback.Matches(typeof(WrongOffsets),known) &&
            !ParticleReadback.Matches(typeof(Plume.Particle),null) &&
            !ParticleReadback.Matches(typeof(Plume.Particle),typeof(Plume).GetMethod("GetParticles")) &&
            !ParticleReadback.Matches(typeof(Plume.Particle),typeof(WrongOrder).GetMethod(copy)),
            "only a compatible native copy with matching Particle layout can see the pinned window");
        var wheel=new
        {
            enabled=true,grounded=true,angularVelocity=15f,
            wheelContact=new { effectiveRadius=.42f,point=new U.Vector3(0,0,0),normal=new U.Vector3(0,1,0) },
            groundMaterial=new { Config=new { Label="DeepMud" },particleEmitter=new { particleSystem=source } }
        };
        var stationary=new { enabled=true,grounded=true,angularVelocity=0f };
        var airborne=new { enabled=true,grounded=false,angularVelocity=25f };
        bus.Track(Home,new { wheelState=new object[] { stationary,airborne,wheel } });
        var truck=new TruckView(Home,2,new(0,.3f,.42f),0);
        var local=new List<TireContact>();
        var thrown=new List<WheelSpray>();
        void Read() => sensor.ReadTires(truck,local.Add,thrown.Add);
        Read();
        check(local.Count==1 && local[0].Kind==GroundKind.Mud && local[0].Wheel==2 && thrown.Count==0,
            "only grounded rotation, contact still available with particle count zero");
        var rig=new HumanRig(2);
        rig.Walk(Idle,.05f);
        var stain=new Weathering();
        stain.Tire(rig,local[0],new Field());
        check(stain.Value.Boots.Mud>0 && stain.Value.Coat==default,"local proximity never invents a distant plume");
        var drop=new Plume.Particle { m_Position=new(0,.19f,.4f),m_Velocity=new(0,3,8),m_Lifetime=.95f,m_StartLifetime=1,m_RandomSeed=93 };
        source.Samples=new[]
        {
            drop with { m_Lifetime=.1f },drop with { m_Position=new(1.4f,.15f,.3f) },
            drop with { m_Velocity=new(0,0,0) }
        };
        Read();
        check(thrown.Count==0,"unrelated particles and stale wheel dirt are ignored");
        source.Samples=new[]{drop};
        Read();
        Read();
        check(thrown.Count==1 && thrown[0] is { Wheel:2,Kind:GroundKind.Mud,Velocity.Z:8,Velocity.Y:3 },
            "one young native emission at the measured wheel, without duplicate sample");
        var reader=new ParticleReadback();
        source.TooMany=true;
        check(!reader.Fresh(source,default,0,out _,out _,out _),"count cannot exceed the requested window");
        source.TooMany=false;
        source.Fail=true;
        bool threw=false;
        try { reader.Fresh(source,default,0,out _,out _,out _); } catch (Exception) { threw=true; }
        source.Fail=false;
        source.Samples=new Plume.Particle[701];
        source.Samples[^1]=drop;
        check(threw && reader.Fresh(source,default,0,out _,out _,out uint fresh) && fresh==93 && source.LastOffset==605,
            "the pinned window is reusable after a failed read and bounded to the youngest 96 particles");
        reader.Reset();
        check(Live.Get(reader,"buffer")==null && Live.Get(reader,"copy")==null &&
            reader.Fresh(source,default,0,out _,out _,out fresh) && fresh==93,
            "reset drops the owned window and binding before a new scene");
        source.Samples=new[]{drop with {m_RandomSeed=94}};
        sensor.ReadTires(truck with { Driver=4 },local.Add,thrown.Add);
        check(thrown.Count==1,"never re-send another truck owner's spray");
        var prior=U.Physics.Exterior;
        try
        {
            U.Physics.Exterior=(p,d,l)=>d.y>.9f ? new U.RaycastHit(new(0,2,0),new(0,-1,0),null) : null;
            check(!sensor.Clear(new(0,1,0),new(0,15,0)) && sensor.Clear(new(0,1,0),new(0,1,2)),
                "solid overhead cover is independent of the spray path");
        }
        finally { U.Physics.Exterior=prior; }
    }
}
