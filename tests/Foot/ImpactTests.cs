using System;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static ChassisReading Cruise => new(T1,default,default,new(0,0,9),default,
        new(0,1,0),new(0,0,1),0,.3f,.2f,0,0,false);

    private static void ImpactTests()
    {
        var rider=new Pose(2,default,0,0,false) { Support=new(T1,default,new(0,1,0)) };
        var bed=rider with {BedSeated=true};
        var grip=rider with {Grip=new(T1,GripPart.RollBar,default,new(1,0,0))};
        var window=new ImpactWindow();
        var brake=Cruise with { Brake=.95f,Velocity=new(0,0,7.2f) };
        var crash=Cruise with { Hard=true,ImpactTime=.02f,ImpactSpeed=7,Velocity=new(0,0,2) };
        var bump=Cruise with { Compression=.6f,Velocity=new(0,5,9) };
        var roll=Cruise with { Up=new(.8f,.6f,0) };

        FallCause Trigger(ChassisReading next,Pose? pose=null,double time=.02)
        {
            window.Clear();
            var exposed=pose??rider;
            Test(!window.Test(0,Cruise,exposed,out _,out _),"single reading cannot eject");
            if (!window.Test(time,next,exposed,out var sample,out var launch)) return FallCause.None;
            Test(launch==(sample.Cause is FallCause.Impact or FallCause.Brake ? Cruise : next),
                "incoming inertia for stops, support motion for a kick or roll");
            return sample.Cause;
        }

        Test(Trigger(brake)==FallCause.Brake && Trigger(brake,bed)==FallCause.None &&
            Trigger(brake,grip)==FallCause.None,"a seated or braced rider withstands a stronger stop");
        Test(Trigger(brake with {Brake=0})==FallCause.None &&
            Trigger(brake with {Velocity=new(0,0,8.7f)})==FallCause.None,
            "coasting and normal brake taps");
        foreach (var pose in new[]{rider,bed,grip,grip with {Support=default,Hanging=true}})
        {
            Test(Trigger(crash,pose)==FallCause.Impact &&
                Trigger(brake with {Velocity=default},pose)==FallCause.Brake &&
                Trigger(roll,pose)==FallCause.Rollover && Trigger(bump,pose)==FallCause.Bump,
                "severe chassis motion throws an exposed rider even while holding a rail");
            Test(Trigger(crash with { ImpactTime=0 },pose)==FallCause.None &&
                Trigger(crash with { Hard=false },pose)==FallCause.None &&
                Trigger(crash with { Velocity=new(0,0,8.7f) },pose)==FallCause.None,
                "stale impact flags and small scrapes do not launch");
            Test(Trigger(bump with {Travel=0,Compression=.2f},pose)==FallCause.None &&
                Trigger(bump with {Velocity=new(0,.4f,9)},pose)==FallCause.None,
                "neither vertical speed alone nor ordinary wheel travel throws");
        }
        var bank=Cruise with {Up=new(.6f,.8f,0)};
        Test(Trigger(bank)==FallCause.None && Trigger(bank with {Angular=new(0,3,0)})==FallCause.None &&
            Trigger(bank with {Angular=new(0,0,3)})==FallCause.None &&
            Trigger(bank with {Angular=new(0,0,-3)})==FallCause.Rollover,
            "predict a roll before losing steep support only when the bank is worsening");
        Test(Trigger(crash,time:0)==FallCause.None && Trigger(crash,time:.35)==FallCause.None &&
            Trigger(crash with {Truck=T2})==FallCause.None &&
            Trigger(crash with {Local=new(1,0,0)})==FallCause.None &&
            Trigger(crash with {Contact=new(1,0,0)})==FallCause.None &&
            Trigger(crash with {Velocity=new(float.NaN,0,0)})==FallCause.None,
            "discontinuities and malformed samples are never impacts");
        Test(Trigger(crash,rider with {Support=default})==FallCause.None &&
            Trigger(crash,grip with {Support=default})==FallCause.None &&
            Trigger(crash,rider with {Water=WaterMotion.Swimming})==FallCause.None &&
            Trigger(crash,grip with {Grip=grip.Grip with { Truck=T2 }})==FallCause.None,
            "active exterior contact on this generation is required");
        foreach (int hz in new[]{30,50,60,120})
        {
            window.Clear();
            bool dropped=false;
            for (int i=0;i<hz;i++)
            {
                float t=(float)i/hz;
                dropped|=window.Test(t,Cruise with {Brake=1,Velocity=new(0,0,9-7*t)},rider,out _,out _);
            }
            Test(!dropped,"a long controlled stop cannot accumulate into an impulse");
            for (int i=0;i<hz/4;i++)
                dropped|=window.Test(1+(double)i/hz,Cruise with { Brake=1, Velocity=default },rider,out _,out _);
            Test(!dropped,"low-speed parking stop");
        }
        ImpactProjection();
        FlightTests();
    }

    private static void ImpactProjection()
    {
        var bus=new Bus();
        var body=new DeckBody();
        var car=new {cachedRigidbody=body,isHardImpact=true,m_lastImpactTime=45f,
            CachedFusionPlayer=new { lastConfirmedInput=new { Brake=.82f } },
            localImpactVelocity=new Vector3(0,0,5),wheelState=new[] {
                new { enabled=false,suspensionState=new {suspensionTravel=.4f,compressionRatio=1f} },
                new { enabled=true,suspensionState=new {suspensionTravel=.24f,compressionRatio=.5f} } }};
        bus.Lookup=key=>key==T1 ? car : null;
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        walker.Bind(bus);
        var local=new Vec(0,1,1);
        bus.Emit(View with {Position=new(2,-1,4)});
        Test(walker.ResolveFallContact(T1,local,out var at,out var velocity,out var spin) &&
            Near(at.X,3) && Near(velocity.Z,-1) && spin.Y==1,"point velocity includes rotation exactly once");
        Test(!walker.ResolveFallContact(T1 with {Generation=2},local,out _,out _,out _) &&
            !walker.ResolveFallContact(T1,new(7,0,0),out _,out _,out _),"missing truck or implausible offset");
        Test(((IImpactProbe)port).ReadImpact(T1,local,out var read) && read.Hard && read.ImpactSpeed==5 &&
            read.ImpactTime==45 && read.Travel==.24f && read.Compression==.5f && read.Brake==.82f,
            "confirmed pedal without a winch, enabled suspension and impact observations");
        body.rotation=new(0,0,1,0);
        Test(walker.ResolveFallContact(T1,local,out var rolled,out _,out _) && Near(rolled.Y,-2) &&
            !walker.ResolveSupport(new(T1,local,new(0,1,0)),out _,out _,out _),
            "observe a rolling truck without accepting it as upright support");
        var physics=walker.FallWorld;
        Test(physics.Gravity==new Vec(0,-9.81f,0) &&
            physics.Sweep(at,new(0,-1,0),.1f,out var clear,out var n,out var v) &&
            Near(clear.Y,-1) && n==default && v==default,"real projection of free path and gravity");
        try
        {
            Physics.Sweep=(from,radius,axis,distance)=>radius==.1f && axis.y==-1 && distance==1
                ? new RaycastHit(new(3,-.4f,4),new(0,1,0),body) { distance=.3f } : null;
            Test(physics.Sweep(at,new(0,-1,0),.1f,out var clipped,out n,out v) &&
                Near(clipped.Y,-.298f) && n.Y==1 && Near(v.Z,-1),"hit centre, skin gap and moving surface velocity");
            Physics.Sweep=(_,_,_,_)=>new RaycastHit(default,default,null){distance=.3f};
            Test(!physics.Sweep(at,new(0,-1,0),.1f,out _,out _,out _) &&
                !physics.Sweep(at,new(float.NaN,0,0),.1f,out _,out _,out _),"bad queries cannot clear a path");
        }
        finally { Physics.Sweep=null; }
    }

    private sealed class CrashTrack : MovingDeck,IImpactProbe,IGripSurvey,IBedSurvey
    {
        internal ChassisReading Raw=Cruise;
        internal int Reads;
        private GripPoint Bar => new(new(T1,GripPart.RollBar,new(0,1,-.36f),new(0,0,-1)),
            new(0,1,-.36f),new(0,0,-1),Velocity);
        public bool Find(Pose actor,float yaw,bool high,out GripPoint hit) { hit=Bar; return true; }
        public bool Read(GripContact contact,out GripPoint hit) { hit=Bar; return hit.Contact==contact; }
        public bool Measure(RideContact anchor,out BedPatch patch)
        {
            var at=anchor.LocalPoint;
            patch=new(at,at with {Z=at.Z-.60f},.8f,.8f,1.3f);
            return Locate(anchor,out _);
        }
        public bool ReadPoint(Truck truck,Vec local,out Vec contact,out Vec speed,out Vec spin)
        {
            contact=World(local);
            speed=Raw.Velocity;
            spin=Raw.Angular;
            return truck==T1;
        }
        public bool ReadImpact(Truck truck,Vec local,out ChassisReading reading)
        {
            Reads++;
            reading=Raw with {Local=local,Contact=World(local)};
            return truck==T1;
        }
    }

    private sealed class TestBody : IFallRig
    {
        public int Starts,Steps,Corrections,Ends,Cancels;
        public FallSample Last=new(2,1,0,new(0,.24f,-.70f),default,new(0,1,0),new(0,0,1),0,true);
        public bool Begin(FallStart start)
        {
            Last=Last with {Player=start.Player,Id=start.Id,Step=0};
            Starts++;
            return true;
        }
        public bool Step(int player,uint id,float dt)
        {
            Steps++;
            Last=Last with {Step=Last.Step+1};
            return true;
        }
        public bool TrySample(int player,uint id,out FallSample sample) { sample=Last; return true; }
        public void Correct(FallSample sample) => Corrections++;
        public void Cancel(int player,uint id) => Cancels++;
        public void Recover(FallRecovery recovery) => Ends++;
    }

    private static void FlightTests()
    {
        var at=new Vec(0,0,-.70f);
        var walk=new CrewState(2,Mode.Walking,T2,T2,-1,at);
        foreach (string mode in new[]{"open","grip","bed","deck","swim","declined","disconnect","home"})
        {
            var bus=new Bus();
            var road=new CrashTrack { Road=0,Present=false };
            var rig=new TestBody();
            using var walker=new WalkerModule(road) { FallRig=rig };
            walker.Bind(bus);
            bus.Emit(View);
            bus.Emit(View with {Truck=T2,Driver=2});
            bus.Emit(walk);
            walker.SetView(0,true,false);
            bus.Tick();
            road.Present=true;
            bus.Tick(100);
            bus.Tick();
            if (mode=="bed") bus.Emit(new BedToggle());
            if (mode=="grip") bus.Emit(new GripHold(true));
            if (mode=="open") bus.Emit(new Decision(new(1,2,1,new Intent(ActionKind.TakeHook,T1)),true,""));
            bus.Tick();
            var pose=bus.Last<LocalPose>().Value;
            Test(pose.Support==road.Anchor(at) && pose.BedSeated==(mode=="bed") &&
                (pose.Grip!=default)==(mode=="grip") && pose.Carrying==(mode=="open"),"confirmed arrangement "+mode);
            walker.FixedImpact(0);
            road.Raw=Cruise with {Brake=.95f,Velocity=new(0,0,8.8f)};
            walker.FixedImpact(.02);
            Test(!walker.Fallen && road.Active && rig.Starts==0,"ordinary stop leaves control intact");
            road.Raw=Cruise with {Brake=.95f,Velocity=default};
            walker.FixedImpact(.04);
            var start=bus.Last<FallStart>();
            int begin=bus.Events.FindIndex(x=>x is FallStart);
            int off=bus.Events.FindIndex(x=>x is SupportReleased);
            int hand=bus.Events.FindIndex(x=>x is GripReleased);
            Test(off>=0 && off<begin && (mode=="grip" ? hand>=0 && hand<begin : hand<0),
                "the grip and supported load are released before the launch is sent");
            Test(walker.Fallen && !road.Active && road.Stops==1 && rig.Starts==1 && start.Cause==FallCause.Brake &&
                start.Contact==(mode=="grip" ? new Vec(0,1,-.36f) : at) && Near(start.Velocity.Z,8.8f),
                "one solver seeded at actual pre-brake point");
            bus.Emit(start);
            walker.FixedImpact(.04);
            walker.FixedSupport();
            int ordinary=bus.Count<LocalPose>();
            bus.Tick();
            Test(bus.Count<LocalPose>()==ordinary && road.Visible.ContainsKey(2) && rig.Steps==0 &&
                bus.Count<SupportReleased>()==1 && bus.Count<GripReleased>()==(mode=="grip" ? 1 : 0) &&
                bus.Count<FallStart>()==2 && bus.Count<Intent>()==0,"no extra step, grip, support or seat intent "+mode);
            if (mode=="disconnect")
            {
                bus.Emit(new MemberLeft(2,T2));
                bus.Emit(new MemberLeft(2,T2));
                Test(!walker.Fallen && rig.Cancels==1 && !road.Visible.ContainsKey(2),"disconnect cleans the body once");
                continue;
            }
            if (mode=="home")
            {
                bus.Emit(new V1.Input(ActionKind.ReturnHome,true));
                Test(bus.Last<Intent>().Kind==ActionKind.ReturnHome && walker.Fallen,"explicit escape waits for approval");
                bus.Emit(new CrewState(2,Mode.Driving,T2,T2,0,View.Position));
                Test(!walker.Fallen && rig.Cancels==1 && rig.Ends==0,"deliberate seat recovery ends the fall");
                continue;
            }
            road.Present=mode=="deck";
            if (mode=="swim")
            {
                road.Water=true;
                rig.Last=rig.Last with { Pelvis=new(0,-1.49f,-.70f),Supported=false,Velocity=new(0,-3,0),MaxSpeed=3 };
                road.Clear=_=>false;
                walker.FixedImpact(.06);
                Test(walker.Fallen,"submerged obstacle blocks treading");
                road.Clear=_=>true;
                walker.FixedImpact(.08);
                var swim=bus.Last<FallRecovery>();
                Test(!walker.Fallen && swim.Swimming && Near(swim.SurfaceY,-1.45f) &&
                    Near(swim.Feet.Y,-2.80f) && !walker.Grounded && walker.VerifyFallLanding(swim) &&
                    !walker.VerifyFallLanding(swim with {SurfaceY=-.4f}),"deep water resumes only at a measured swim level");
                bus.Tick();
                Test(bus.Last<LocalPose>().Value.Water==WaterMotion.Swimming,"treading on first restored input");
                road.FloorAt=_=>new Floor(-2.45f,1,1);
                var wade=swim with {Feet=new(0,-2.45f,-.7f),Swimming=false,SurfaceY=0};
                Test(!walker.VerifyFallLanding(swim) && walker.VerifyFallLanding(wade) &&
                    !walker.VerifyFallLanding(wade with {Crouched=true}),
                    "measured shin-to-chest water uses firm footing and never lowers the head underwater");
                continue;
            }
            if (mode=="declined")
            {
                bus.Emit(new FallDeclined(2,1,new(53,0,0)));
                Test(walker.Fallen && !road.Active,"declined event waits for supported recovery");
            }
            for (int i=3;i<=18;i++) walker.FixedImpact(i*.02);
            rig.Last=rig.Last with {MaxSpeed=3};
            walker.FixedImpact(.38);
            rig.Last=rig.Last with {MaxSpeed=0};
            for (int i=20;i<37;i++) walker.FixedImpact(i*.02);
            Test(walker.Fallen && rig.Ends==0 && !road.Active,"a final moving hand resets the full quiet interval");
            if (mode=="deck") road.Velocity=new(0,0,3);
            else road.FloorAt=_=>new Floor(0,.5f);
            walker.FixedImpact(.74);
            Test(walker.Fallen,"steep bank or moving truck blocks a landing");
            if (mode=="deck") road.Velocity=default;
            else road.FloorAt=_=>new Floor(0,1);
            road.Clear=_=>false;
            walker.FixedImpact(.76);
            Test(walker.Fallen && road.Starts==1,"blocked capsule cannot get up");
            road.Clear=_=>true;
            if (mode=="bed") road.Room=(_,height)=>height<=1.4f;
            walker.FixedImpact(.78);
            Test(!walker.Fallen && road.Active && road.Starts==2 && rig.Ends==1 &&
                road.Feet==at && bus.Count<Intent>()==0,"recover at the physical landing without automatic recall "+mode);
            if (mode!="declined")
            {
                var end=bus.Last<FallRecovery>();
                var settled=bus.Last<FallSample>();
                Test(end.Step==settled.Step && end.Step==rig.Last.Step && end.Crouched==(mode=="bed") &&
                    (end.Support!=default)==(mode=="deck") && walker.VerifyFallLanding(end) &&
                    bus.Count<FallSample>() is >=8 and <=10,"final supported correction before matched terminal");
                bus.Emit(end);
            }
            else Test(bus.Count<FallSample>()==0 && bus.Count<FallRecovery>()==0,"no resurrection of a declined event");
            bus.Tick();
            Test(bus.Last<LocalPose>().Value is var landed && landed.Position==at &&
                landed.Crouched==(mode=="bed") && !landed.BedSeated && landed.Grip==default &&
                landed.Carrying==(mode=="open") && rig.Ends==1 && rig.Starts==1,
                "standing, crouched and held hook restore without a second transfer");
        }
        FlightObserver(walk);
    }

    private static void FlightObserver(CrewState walk)
    {
        var bus=new Bus();
        bus.SetPlayer(1,true);
        var road=new CrashTrack();
        var rig=new TestBody();
        using var walker=new WalkerModule(road) { FallRig=rig };
        walker.Bind(bus);
        bus.Emit(View);
        bus.Emit(Riding);
        bus.Emit(new CrewState(1,Mode.Driving,T1,T1,0,View.Position));
        var start=new FallStart(2,10,T1,FallCause.Impact,walk.Position,0,walk.Position,Cruise.Velocity,default);
        bus.Emit(start);
        walker.FixedImpact(0);
        walker.FixedImpact(.02);
        Test(rig.Starts==0 && road.Reads==0,"interior occupants never trigger or accept falls");
        bus.Emit(walk);
        bus.Emit(start with {Id=0});
        bus.Emit(start with {Contact=new(0,20,0)});
        bus.Emit(start);
        bus.Emit(start);
        bus.Emit(start with {Id=9});
        var last=rig.Last with {Step=44};
        bus.Emit(last with {Id=11});
        bus.Emit(last with {Pelvis=new(float.NaN,0,0)});
        bus.Emit(last);
        bus.Emit(last);
        bus.Emit(last with {Step=43});
        bus.Emit(new RemotePose(new(2,new(20,0,0),0,0,false)));
        bus.Emit(new TruckLost(T1));
        bus.Tick();
        Test(rig.Starts==1 && rig.Corrections==1 && road.Visible.ContainsKey(2) && rig.Cancels==0,
            "late peer joins once, applies the authoritative pose, survives loss of the truck");
        var end=new FallRecovery(2,10,44,walk.Position,0,true);
        bus.Emit(end with {Id=9});
        bus.Emit(end with {Step=43});
        bus.Emit(end with {Feet=new(0,0,60)});
        Test(rig.Ends==0,"stale, mismatched and distant landings rejected");
        bus.Emit(end);
        bus.Emit(end);
        bus.Emit(start);
        Test(rig.Starts==1 && rig.Ends==1 && !road.Active,"peer terminal does not acquire a local controller");
        bus.Emit(start with {Id=11});
        bus.Emit(new FallDeclined(2,10,walk.Position));
        Test(rig.Cancels==0,"an old decline cannot retire a fresh flight");
        bus.Emit(new FallDeclined(2,11,walk.Position));
        bus.Emit(new FallDeclined(2,11,walk.Position));
        bus.Emit(start with {Id=11});
        bus.Emit(new RemotePose(new(2,walk.Position,0,0,false)));
        bus.Tick();
        Test(rig.Cancels==1 && rig.Starts==2 && road.Visible.ContainsKey(2) && !road.Active,
            "declined authority retires observer flight once and resumes normal rendering");
        bus.Emit(start with {Id=12});
        bus.Emit(new Reset(7,"scene"));
        Test(rig.Starts==3 && rig.Cancels==2 && road.Visible.Count==0,"fresh event and scene cleanup");
    }
}
