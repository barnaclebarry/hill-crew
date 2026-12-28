#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{

    private static void MovingRailLaunch(bool hanging,int direction,bool replaced=false,bool discontinuity=false,bool late=false)
    {
        var rail=new GripContact(A,GripPart.RoofRack,new(1,1.77f,0),new(1,0,0));
        var deck=new RideContact(A,new(1,1,0),new(0,1,0));
        Vec local=hanging ? rail.LocalPoint : deck.LocalPoint;
        Vec speed=default;
        float z=0;
        Vec Point() => local with { Z=z };
        Pose Rider() => hanging ? new Pose(2,new(1.34f,0,z),-90,0,false) {Grip=rail,Hanging=true}
            : new Pose(2,Point(),0,0,false) {Support=deck};
        bool Rail(GripContact hit,out Vec point,out Vec n,out Vec velocity)
        {point=Point();n=rail.LocalNormal;velocity=speed;return hit==rail;}
        bool Roof(RideContact hit,out Vec point,out Vec n,out Vec velocity)
        {point=Point();n=deck.LocalNormal;velocity=speed;return hit==deck;}
        bool At(Truck key,Vec place,out Vec point,out Vec velocity,out Vec spin)
        {point=Point();velocity=speed;spin=default;return key==A && place==local;}
        var auth=new CrewAuthority(5,(_,_)=>{}) { ResolveGrip=Rail,ResolveImpact=At,ResolveRide=Roof };
        void Observe(int ms)
        {
            auth.Observe(new TruckView(A,1,new(0,0,z),MathF.Abs(speed.Z)));
            auth.Tick(ms);
        }
        Observe(0);
        auth.Observe(new TruckView(B,2,new(2,0,0),0));
        auth.Observe(new ExitCheck(B,0,true,Rider().Position));
        Check(auth.Submit(2,new(5,2,1,new(ActionKind.Exit,B)),0) && auth.Walk(2,Rider()),"board before starting");
        for(int i=1;i<=10;i++)
        {
            speed=new(0,0,i*direction*2.6f);
            z+=speed.Z*.1f;
            Observe(i*100);
            Check(auth.Walk(2,Rider()),"travel with the same verified contact");
        }
        // The 1100 ms pose is unavailable. The owner keeps measuring the
        // original contact while waiting for the next ordinary 10 Hz update.
        for(int i=1;i<=9;i++)
        {
            z+=speed.Z*.02f;
            if(discontinuity && i==6) z+=3*direction;
            Observe(1000+i*20);
        }
        var launch=new FallStart(2,1,A,FallCause.Impact,Rider().Position,-90,Point(),speed,default);
        speed=default;
        Observe(1200);
        if (replaced)
        {
            var next=new Truck(A.NetworkId,A.Generation+1);
            auth.Observe(new TruckView(next,1,new(0,0,z),0));
            Check(!auth.Fall(2,launch) && !auth.Fall(2,launch with {Id=2,Truck=next}),
                "a matching replacement truck cannot reuse the old contact");
            return;
        }
        if (discontinuity)
        {
            Check(!auth.Fall(2,launch),"a chassis discontinuity is not measured continuous travel");
            return;
        }
        if (late)
        {
            Observe(1320);
            Check(!auth.Fall(2,launch),"a stale rider observation cannot grant movement credit");
            return;
        }
        uint id=0;
        foreach(var changed in new[]{
            launch with {Feet=launch.Feet with {X=launch.Feet.X+.30f}},
            launch with {Feet=launch.Feet with {Z=launch.Feet.Z+.6f}},
            launch with {Contact=launch.Contact with {X=launch.Contact.X+.30f}},
            launch with {Velocity=launch.Velocity with {X=2.5f}},
            launch with {AngularVelocity=new(0,2,0)}})
            Check(!auth.Fall(2,changed with {Id=++id}),"no drift, slipped contact or mismatched measured impulse");
        Check(auth.Fall(2,launch with {Id=++id}),"accept the measured pre-impact release after a single missed pose");
    }

    private static void FallTests()
    {
        foreach(bool rail in new[]{true,false}) {
            MovingRailLaunch(rail,1);
            MovingRailLaunch(rail,-1);
            MovingRailLaunch(rail,1,replaced:true);
            MovingRailLaunch(rail,1,late:true);
            MovingRailLaunch(rail,-1,discontinuity:true);
        }
        Vec floor=new(1,1,0),forward=new(0,0,1),up=new(0,1,0),speed=new(0,0,11);
        var deck=new RideContact(A,up,up);
        var pose=new Pose(2,floor,90,0,false){Support=deck};
        var launch=new FallStart(2,1,A,FallCause.Brake,floor,90,floor,speed,default);
        var sample=new FallSample(2,1,5,new(1,2,1),speed,up,forward,13,false);
        var end=new FallRecovery(2,1,40,new(1,1,2),85,false);
        var quiet=sample with { Step=40, Pelvis=new(1,1.58f,2), Velocity=default, Supported=true, MaxSpeed=1 };
        var spray=new WheelSpray(A,3,GroundKind.Mud,floor,speed,.8f);
        var wear=new Wear(new(1,2,3,4),new(5,6,7,8),new(9,10,11,12),new(13,14,15,16));
        foreach(var item in new object[]{launch,sample,end,end with { Support=deck,Crouched=true },
            end with {Swimming=true,SurfaceY=1.86f},new FallDeclined(2,1,floor),spray,new SpraySeen(1,spray,3),
            wear,new WearState(2,wear,true)})
        {
            var bytes=Wire.Encode(new(5,8,1,item));
            Check(bytes.Length<110 && Wire.TryDecode(bytes,out var round) && Equals(round.Value,item),"compact outdoor messages");
            for(int n=0;n<bytes.Length;n++) Check(!Wire.TryDecode(bytes[..n],out _),"truncated field event");
            Check(!Wire.TryDecode(bytes.Append((byte)0).ToArray(),out _),"overlong field event");
        }
        var bad=Wire.Encode(new(5,8,1,sample));
        bad[^1]=2;
        Check(!Wire.TryDecode(bad,out _) && !Wire.TryDecode(Wire.Encode(new(5,8,1,
            sample with {MaxSpeed=float.NaN})),out _),"reject non-bit and nonfinite motion");

        Vec observed=speed;
        bool Point(Truck key,Vec local,out Vec world,out Vec motion,out Vec spin)
        { world=floor; motion=observed; spin=default; return key==A && local==up; }
        bool Roof(RideContact hit,out Vec world,out Vec normal,out Vec velocity)
        { world=floor;normal=up;velocity=observed;return hit==deck; }
        bool clear=true;
        var traffic=new List<(int? dest,object message)>();
        var auth=new CrewAuthority(5,(to,msg)=>traffic.Add((to,msg))) {
            ResolveRide=Roof, ResolveImpact=Point, VerifyLanding=v=>clear && v.Feet==end.Feet
        };
        auth.Observe(new TruckView(A,1,default,0));
        auth.Observe(new TruckView(B,2,new(2,0,0),0));
        auth.Observe(new ExitCheck(B,0,true,floor));
        Check(auth.Submit(2,new(5,2,1,new(ActionKind.Exit,B)),0),"leave home first");
        Check(!auth.Fall(1,launch) && !auth.Fall(2,launch) &&
            traffic.Last().dest==2 && traffic.Last().message is FallDeclined,
            "only the rider with live support can launch");
        Check(auth.Walk(2,pose),"real exposed contact required");
        uint id=1;
        foreach(var invalid in new[]{launch with{Truck=B},launch with{Feet=new(200,1,0)},
            launch with{Velocity=new(0,0,49)},launch with{Cause=FallCause.None},
            launch with{AngularVelocity=new(0,9,0)},launch with{Contact=new(1,1,2.4f)}})
            Check(!auth.Fall(2,invalid with{Id=++id}),"launch must match one measured chassis sample");
        observed=default;
        auth.Tick(100);
        launch=launch with{Id=++id};
        sample=sample with{Id=id};
        end=end with{Id=id};
        quiet=quiet with{Id=id};
        Check(auth.Fall(2,launch) && !auth.Fall(2,launch),"pre-braking contact retained, no duplicate flight");
        Check(!auth.Walk(2,pose) && !auth.Activity(2,new LampAim(true,forward),101) &&
            !auth.Submit(2,new(5,2,2,new(ActionKind.Board,A,1)),101),"no ghost support, lamp or boarding in air");
        foreach(var invalid in new[]{sample with{Step=0}, sample with{Step=5000}, sample with{Id=1},
            sample with{Up=forward},sample with{Velocity=new(150,0,0)},sample with{MaxSpeed=float.NaN},
            sample with{Pelvis=new(100,2,0)}}) Check(!auth.Fall(2,invalid),"reject flipped or impossible sample");
        Check(auth.Fall(2,sample) && !auth.Fall(2,sample),"one correction per fixed step");
        Check(auth.Activity(1,spray,120) && !auth.Activity(2,spray,120) && !auth.Activity(1,spray,121) &&
            !auth.Activity(1,spray with{Wheel=8},350) && !auth.Activity(1,spray with{Strength=2},350) &&
            !auth.Activity(1,spray with{Origin=new(0,9,0)},350) && !auth.Activity(1,spray with{Velocity=new(0,76,0)},350) &&
            auth.Activity(1,spray with{Wheel=2},120),"wheel identity, timing, bounds and ownership");
        Check(auth.Activity(2,wear,120) && !auth.Activity(2,wear,121),"individual appearance");
        traffic.Clear();
        auth.Join(3);
        Check(traffic.All(x=>x.dest==3) && traffic.Count(x=>x.message is FallStart)==1 &&
            traffic.Count(x=>x.message is FallSample)==1 && traffic.All(x=>x.message is not (Pose or SpraySeen)) &&
            traffic.Any(x=>x.message is WearState {Snapshot:true} w && w.Value==wear),
            "late join gets the last body and current clothes, no stale grip or spray");
        auth.Tick(960);
        Check(auth.Fall(2,quiet with{Step=26}) && auth.Fall(2,quiet),"two settled observations");
        clear=false;
        Check(!auth.Fall(2,end) && traffic.Last().dest==null && traffic.Last().message is FallDeclined d &&
            d.Id==id && d.LastAccepted==quiet.Pelvis,"server rejects a blocked landing for everyone");
        clear=true;
        Check(auth.Walk(2,pose) && !auth.Fall(2,launch),"declined flight cannot replay");
        observed=speed;
        Check(auth.Fall(2,launch with{Id=++id}) &&
            auth.Submit(2,new(5,2,3,new(ActionKind.ReturnHome,B)),961) &&
            !auth.Fall(2,sample with{Id=id}),"manual recovery retires the active fall");
        auth.Leave(2);
        traffic.Clear();auth.Join(4);
        Check(traffic.All(x=>x.message is not (FallStart or WearState or FallSample)),"leave clears flights and dye");

        foreach(int rider in new[]{1,2})
        {
            using var room=new Session();
            var sender=rider==1 ? room.Host : room.Guest;
            var other=rider==1 ? room.Guest : room.Host;
            var home=rider==1 ? A : B;
            var controller=room.Modules[0];
            controller.SetTerrain(Roof,null);
            controller.SetImpacts(Point,e=>e.Feet==end.Feet);
            room.Host.Emit(new ExitCheck(home,0,true,floor));
            sender.Emit(new Intent(ActionKind.Exit,home));
            room.Step(20);
            sender.Emit(new LocalPose(pose with{Player=rider}));
            room.Step(40);
            var released=launch with{Player=rider,Id=3};
            sender.Emit(released);
            sender.Emit(sample with{Player=rider,Id=3});
            room.Step(150);
            Check(sender.All<FallStart>().Length==1 && other.All<FallStart>().Single()==released &&
                other.All<FallSample>().Length==1 && sender.All<FallDeclined>().Length==0,
                "equal relayed flight with no self echo");
            sender.Emit(quiet with{Player=rider,Id=3,Step=24});
            sender.Emit(quiet with{Player=rider,Id=3});
            sender.Emit(end with{Player=rider,Id=3});
            sender.Emit(wear);
            room.Step(900);
            Check(other.All<FallRecovery>().Single().Player==rider && other.All<FallSample>().Length==3 &&
                other.All<WearState>().Single().Value==wear && sender.All<FallRecovery>().Length==1 &&
                sender.All<FallDeclined>().Length==0,"final supported correction precedes recovery on both peer roles");
            sender.Emit(new LocalPose(pose with{Player=rider,Position=end.Feet,Support=default}));
            room.Step(950);
            Check(other.Last<RemotePose>().Value.Position==end.Feet,"motion continues from new landing");
        }
    }
}
