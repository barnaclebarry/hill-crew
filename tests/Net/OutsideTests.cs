#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using HillCrew.Net;
using HillCrew.V1;

namespace NetworkTests;

internal static partial class Program
{
    static void OutsideTests()
    {
        var foot=new Vec(0,1,0);
        var upper=new Vec(0,1,0);
        var pose=new Pose(1,foot,0,0,false);
        var support=new RideContact(B,foot,upper);
        var ride=pose with {Support=support,Crouched=true};
        var swim=pose with {Water=WaterMotion.Swimming,SurfaceY=2.35f,Stroke=.5f,SwimDirection=new(1,0,0),SpeedMps=1.65f};
        var start=new TrailSignal(A,182,1,TrailStep.Start,0,3,0);
        foreach(var value in new object[] {ride,swim,pose with {Water=WaterMotion.Wading,SurfaceY=1.24f},start,
            new TrailState(1,31,start,true)})
        {
            var packet=new Wire.Packet(1,92,234,value);
            var bytes=Wire.Encode(packet);
            Check(bytes.Length<=104 && Wire.TryDecode(bytes,out var read) && read==packet,"bounded exterior message");
            for(int i=0;i<bytes.Length;++i) Check(!Wire.TryDecode(bytes[..i],out _),"partial exterior packet");
            Check(!Wire.TryDecode(bytes.Append((byte)0).ToArray(),out _),"trailing exterior packet");
        }
        foreach(int hz in new[]{30,60,120})
        {
            var stream=new List<object>();
            var auth=new CrewAuthority(1,(_,m)=>stream.Add(m));
            auth.Observe(new TruckView(A,1,default,0));
            auth.Observe(new TruckView(B,2,default,0));
            auth.Observe(new ExitCheck(A,0,true,foot));
            Check(auth.Submit(1,new Request(1,1,1,new Intent(ActionKind.Exit,A)),0),"exit before mounting deck");
            Check(!auth.Walk(1,ride) && !auth.Walk(1,swim),"unmeasured surfaces are unavailable");
            float x=0,surface=2.35f;
            bool flipped=false;
            bool Resolve(RideContact r,out Vec world,out Vec up,out Vec velocity)
            {
                world=r.LocalPoint with { X=r.LocalPoint.X+x };
                up=flipped ? new Vec(0,-1,0) : upper;
                velocity=new Vec(25,0,0);
                return r.Truck==B;
            }
            bool Lake(Vec near,out float level) {level=surface;return float.IsFinite(level);}
            auth.ResolveRide=Resolve;
            auth.ResolveWater=Lake;
            Check(!auth.Walk(1,ride with {Support=support with {Truck=B with {Generation=2}}}) &&
                !auth.Walk(1,ride with {Support=support with {LocalNormal=default}}) &&
                !auth.Walk(1,ride with {Support=support with {LocalPoint=new(0,8,0)}}),
                "no replacement tag, missing normal or detached motion");
            flipped=true;
            Check(!auth.Walk(1,ride),"flipped support releases");
            flipped=false;
            for(int step=0;step<=hz*3;step++)
            {
                x=25f*step/hz;
                auth.Tick(1000*step/hz);
                auth.Observe(new TruckView(B,2,new Vec(x,0,0),25));
                Check(auth.Walk(1,ride with {Position=foot with {X=x},Crouched=step<hz}),"standing or crouching above moving truck");
            }
            Check(stream.OfType<Pose>().Last().Position.X==75 && !stream.OfType<Pose>().Last().Crouched,
                "deck velocity does not eat the walking budget");
            auth.Tick(3100);
            Check(!auth.Walk(1,ride with {Position=new(109,1,0)}),"cannot teleport via forged support position");
            for(int i=1;i<=13;++i)
            {
                auth.Tick(3000+100*i);
                Check(auth.Walk(1,pose with {Position=new Vec(75+i*2.5f,1,0)}),"one measured release velocity");
            }
            auth.Tick(4600);
            Check(!auth.Walk(1,pose with {Position=new(142,1,0)}),"release expires");
            var wet=swim with {Position=new(108,1,0)};
            Check(auth.Walk(1,wet),"confirmed deep water");
            foreach(var bad in new Pose[]{wet with{Crouched=true},wet with{Support=support},wet with{SurfaceY=5},
                wet with{Stroke=float.NaN},wet with{SwimDirection=new Vec(0,1,0)},wet with{SpeedMps=4.8f},
                wet with{Position=new(111,1,0)},wet with{Water=WaterMotion.Wading}})
                Check(!auth.Walk(1,bad),"unverified swimming pose refused");
            Check(!auth.Activity(1,new RadioChoice(A,0,0,true,false),4600) &&
                !auth.Activity(1,new Footstep(GroundKind.Mud,wet.Position,.8f,true,false),4600),
                "swimmers cannot use the previous cabin or generate dry footfalls");
            var splash=new Footstep(GroundKind.ShallowWater,wet.Position with {Y=wet.SurfaceY},.68f,true,false);
            foreach (var wrong in new Footstep[]{splash with {Landing=true},splash with {Strength=1.1f},
                splash with {World=wet.Position},splash with {World=splash.World with{Z=1.2f}}})
                Check(!auth.Activity(1,wrong,4600),"reject a splash without a matching hand stroke");
            Check(auth.Activity(1,splash,4600) && !auth.Activity(1,splash,4600),"one entry or stroke");
            for(int i=1;i<=hz*2;++i)
            {
                auth.Tick(4600+1000*i/hz);
                surface=2.35f+.15f*MathF.Sin(i*.1f);
                var p=wet with {Position=new Vec(108+1.65f*i/hz,surface-1.35f,0),SurfaceY=surface,Stroke=i/(float)hz%1};
                Check(auth.Walk(1,p),"active swimming and moving waterline");
            }
            surface=float.NaN;
            Check(!auth.Walk(1,wet),"lost registry denies new swim state");
        }

        foreach(bool swapped in new[]{false,true})
        {
            using var s=new Session();
            var driver=swapped ? s.Guest : s.Host;
            var rider=swapped ? s.Host : s.Guest;
            var truck=swapped ? B : A;
            var first=start with {Truck=truck};
            void Post(TrailSignal message,long at) {s.Step(at);driver.Emit(message);s.Step(at);}
            Post(first,1);
            Check(driver.All<TrailState>().Length==1 && rider.All<TrailState>().Length==0,"private trail before boarding");
            rider.Emit(new Intent(ActionKind.Board,truck,1));s.Step(4);
            Check(rider.Last<TrailState>() is {Snapshot:true} late && late.Value==first,"late rider receives status only");
            rider.Emit(first with {Attempt=5});s.Step(5);
            Post(first with {Step=TrailStep.Progress,ElapsedMs=8},9);
            Post(first with {Step=TrailStep.Waypoint,Index=1,ElapsedMs=250},251);
            Post(first with {Step=TrailStep.Waypoint,Index=1,ElapsedMs=250},252);
            Post(first with {Step=TrailStep.Waypoint,Index=4,ElapsedMs=500},501);
            Check(rider.All<TrailState>().Length==2 && rider.Last<TrailState>().Value.Index==1 &&
                driver.Last<TrailState>()==rider.Last<TrailState>(),"only observed ordered driver checkpoints");
            var retry=first with {Step=TrailStep.Restart,Attempt=2};
            Post(retry,600);
            Post(first with {Step=TrailStep.Finish,Index=3,ElapsedMs=600},601);
            Post(retry with {Step=TrailStep.Progress,Index=1,ElapsedMs=1100},1700);
            Post(retry with {Step=TrailStep.Finish,Index=3,ElapsedMs=2500},3100);
            Post(retry with {Step=TrailStep.Finish,Index=3,ElapsedMs=2500},3101);
            Check(rider.All<TrailState>().Length==5 && rider.Last<TrailState>().Value.Step==TrailStep.Finish &&
                rider.Last<TrailState>().Value.Attempt==2,"retry rejects old and duplicate finishes");
            Post(first with {Attempt=3},3200);
            rider.Emit(new Intent(ActionKind.ReturnHome,swapped ? A:B));s.Step(3300);
            Post(first with {Step=TrailStep.Abandon,Attempt=3,ElapsedMs=500},3700);
            Check(rider.All<TrailState>().Length==6 && driver.Last<TrailState>().Value.Step==TrailStep.Abandon,
                "left cabin receives no later trail notification");

            var next=first with {Attempt=4};
            Post(next,4000);
            s.Step(7600);
            rider.Emit(new Intent(ActionKind.Board,truck,1));s.Step(7601);
            Check(rider.All<TrailState>().Length==6,
                "boarding after the driver stopped reporting must not revive a stale start");
            Post(next with {Step=TrailStep.Progress,ElapsedMs=4000},8000);
            Check(rider.All<TrailState>().Length==7 && rider.Last<TrailState>() is {Snapshot:false} current &&
                current.Value.Step==TrailStep.Progress && current.Value.Attempt==4,
                "new stock progress reaches a late passenger without replaying the start");
            Post(next with {Step=TrailStep.Progress,ElapsedMs=4000},8500);
            var point=next with {Step=TrailStep.Waypoint,Index=2,ElapsedMs=4700};
            Post(point,8700);
            Post(point with {Step=TrailStep.Progress,ElapsedMs=5700},9700);
            Post(point with {ElapsedMs=5800},9800);
            Check(rider.All<TrailState>().Length==9 && rider.Last<TrailState>().Value.Step==TrailStep.Progress,
                "a replay cannot extend elapsed time or repeat a checkpoint through a heartbeat");
            Post(point with {Step=TrailStep.Abandon,ElapsedMs=5900},9900);
            Post(point with {Step=TrailStep.Finish,Index=3,ElapsedMs=6400},10400);
            Check(rider.All<TrailState>().Length==10 && rider.Last<TrailState>().Value.Step==TrailStep.Abandon,
                "late boarding cannot convert a native abandonment to a finish");
        }
    }
}
