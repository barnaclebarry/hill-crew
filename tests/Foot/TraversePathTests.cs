using System;
using System.Collections.Generic;
using HillCrew.Local;
using HillCrew.V1;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    // Artificial obstacles in metres. Exercise the actual guidance with an
    // eight-direction walker and a breadcrumb return, without Unity or input.
    private static void TraversePathTests()
    {
        foreach (string scene in new[] { "plain","cliff","bank","water","stream","changed","closed" })
        foreach (float yaw in new[] { -1.77f,0f,3.2f })
        {
            bool pass=WalkCorridor(scene,yaw,scene is "plain" or "stream" ? 1000 : 250);
            Test(pass,$"dry walking corridor {scene} at yaw {yaw}");
        }
        Test(WalkCorridor("dogleg",0,350),"inward traverse around a ridge before gaining distance");
        Test(WalkCorridor("fork",0,1000),"recognize a terminal spur before passing the last junction");
        Test(WalkCorridor("retreat",0,1000),"back out of a narrow tip onto a side route and return");
        var stationary=new TraversePath();
        var plane=new Surface();
        for(int ms=0;ms<=22000;ms+=50) stationary.Tick(plane,default,new Vec(0,0,6),0,250,ms);
        Test(stationary.Plans>1 && stationary.Arrivals==0,"replanning without walking earns no progress");
    }

    private static bool WalkCorridor(string scene,float yaw,int goal)
    {
        var path=new TraversePath();
        // A 120 m inward leg at 5.4 m/s outlasts the 19 s radial watchdog.
        var p=scene=="dogleg" ? new Vec(120,0,200) : scene=="fork" ? new Vec(0,0,760) : new Vec(-1.3f,0,6);
        var trail=new List<Vec> { p };
        // Start on a tip with no acceptable 5 m or 2.5 m grid link. A
        // previously walked 41-degree ramp leads back to a narrow turn.
        static float Ramp(float z) => Math.Clamp((z-965.3f)*.875f,0,2.1f);
        if (scene=="retreat")
        {
            trail.Clear();
            for(int i=0;i<=7;i++)
            {
                float z=957.9f+i*1.4f;
                trail.Add(new Vec(0,Ramp(z),z));
            }
            p=trail[^1];
        }
        bool changed=false,outward=true;
        int heading=-1,turnAt=0,progressAt=0;
        float best=0;
        static float Gap(Vec a,Vec b) =>
            MathF.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
        var ground=new Surface
        {
            FloorAt=q=>scene switch
            {
                "stream" when Gap(p,q)>97 => null,
                "retreat" when q.X<2 => new Floor(Ramp(q.Z),q.Z>965.3f ? .753f : 1f),
                "bank" when q.X is < -40 and > -56 && q.Z is > -30 and < 50 => new Floor(0,.53f),
                "water" when q.X is < -50 and > -260 && q.Z is > -75 and < 78 => new Floor(0,1,.5f),
                _ => new Floor(0,1)
            },
            Clear=q=>scene switch
            {
                "cliff" => !(q.X< -90 && q.Z is > -32 and < 132 || q.Z>231 && q.X> -42 || q.Z>130 && q.X>20),
                "changed" when changed => !(q.X is < -45 and > -50 && q.Z is < 90 and > -22),
                "closed" => MathF.Abs(q.X)<=16 && MathF.Abs(q.Z)<=16,
                "retreat" => (MathF.Abs(q.X)<1 && q.Z is >955 and <968) ||
                    (MathF.Abs(q.Z-958)<1.7f && q.X is > -1 and <8.5f) ||
                    (MathF.Abs(q.X-7.5f)<1 && q.Z>956.3f),
                // A 150 m horizon commits to the straight spur. Returning
                // to its junction means retracing over 130 m of visited cells.
                "fork" => (MathF.Abs(q.X)<3 && q.Z is >750 and <928) ||
                    (MathF.Abs(q.Z-775)<3 && q.X is > -3 and <113) ||
                    (MathF.Abs(q.X-110)<3 && q.Z>772),
                "dogleg" => (q.X is > -39 and < 124 && MathF.Abs(q.Z-200)<4) ||
                    (MathF.Abs(q.X+35)<4 && q.Z>=196),
                _ => true
            }
        };
        bool Clear(Vec q) => ground.Clear(q) && ground.TryFloor(q,out var floor) && ExitSolver.Walkable(floor);
        Vec Step(int i,float d)
        {
            float a=(yaw+i*45)*MathF.PI/180;
            return p with { X=p.X+d*MathF.Sin(a), Z=p.Z+d*MathF.Cos(a) };
        }
        float[] probes={.42f,.9f,1.4f,1.95f};
        int deadline=goal==1000 ? 840000 : 720000;
        for (int ms=0;ms<deadline;ms+=18)
        {
            float radius=Gap(default,p);
            if (outward && radius>=goal+.35f)
            {
                outward=false;
                progressAt=ms;
                best=0;
                turnAt=0;
                heading=-1;
            }
            if (!outward && Gap(trail[0],p)<1.3f)
                return scene!="closed" && (scene!="changed" || path.Detours>0) &&
                    (scene!="retreat" || path.Retreats==1);
            float gain=outward ? radius : goal+1-radius;
            if (gain>best+.4f) { best=gain; progressAt=ms; }
            if (ms-progressAt>19000) return scene=="closed" && outward && path.Samples>0;
            if (outward)
            {
                if (Gap(trail[^1],p)>=1.4f) trail.Add(p);
                int before=path.Arrivals;
                path.Tick(ground,default,p,yaw,goal,ms,trail);
                if (scene=="retreat" && p.X<1 && path.Arrivals>0) return false;
                if (path.Arrivals>before) progressAt=ms;
                if (!path.Ready) continue;
            }
            else while (trail.Count>1 && Gap(trail[^1],p)<1.10f)
            {
                trail.RemoveAt(trail.Count-1);
                progressAt=ms;
            }
            if (ms>=turnAt)
            {
                float aim=outward ? path.Aim : MathF.Atan2(trail[^1].X-p.X,trail[^1].Z-p.Z);
                float reach=outward ? probes[^1] : MathF.Min(probes[^1],Gap(trail[^1],p));
                float score=float.NegativeInfinity;
                int choice=-1;
                for (int i=0;i<8;i++)
                {
                    float free=0;
                    foreach (float d in probes) { if (!Clear(Step(i,d))) break; free=d; }
                    if (free<.4f) continue;
                    float merit=2*MathF.Cos((yaw+45*i)*MathF.PI/180-aim)+(heading==i ? .13f : 0)
                        -2.65f*MathF.Max(0,1-free/reach);
                    if (merit<=score) continue;
                    choice=i;
                    score=merit;
                }
                heading=choice;
                turnAt=ms+120;
            }
            if (radius>25) changed=true;
            if (heading>=0 && Clear(Step(heading,.098f)))
            {
                p=Step(heading,.098f);
                if (scene=="retreat" && ground.TryFloor(p,out var floor)) p=p with { Y=floor.Height };
            }
        }
        return false;
    }
}
