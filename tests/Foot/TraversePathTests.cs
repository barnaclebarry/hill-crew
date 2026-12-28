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
        foreach (string scene in new[] { "lip","mirror" })
            Test(WalkCorridor(scene,0,1000),$"final kilometre leg around {scene} and back");
        Test(WalkCorridor("offset",0,1000),"keep the fine grid at the next junction after a partial search");
        Test(WalkCorridor("shelf",-1.77f,1000),"a 145 m flank leads to a supported return");
        Test(WalkCorridor("sealed",0,1000),"a sealed kilometre approach must time out without success");
        foreach (string scene in new[] { "leftFork","rightFork" })
            Test(WalkCorridor(scene,-1.7733f,1000),$"leave the blocked valley through {scene} and return");
        Test(WalkCorridor("southExit",-1.773468f,1000),"a cabin trail bypasses the northern dead end and returns");
        Test(WalkCorridor("noExit",-1.773468f,1000),"a sealed cabin trail stops without reaching a kilometre");
        Test(WalkCorridor("lateLip",0,1000),"a distant plan checks the last ridge before entering its approach");
        Test(WalkCorridor("decoy",-1.77237f,1000),"pass a short southern spur and return by the northern contour");
        Test(WalkCorridor("border",-1.77237f,1000),"a closed northern contour still blocks the kilometre");
        Test(WalkCorridor("elbow",-1.77237f,1000),"take an earlier northwest elbow before the short ridge and return");
        Test(WalkCorridor("ravine",-1.77237f,1000),"a truncated northwest elbow cannot certify the kilometre");
        TraverseSurveyTests();
        TightCorners();
        var stationary=new TraversePath();
        var plane=new Surface();
        for(int ms=0;ms<=22000;ms+=50) stationary.Tick(plane,default,new Vec(0,0,6),0,250,ms);
        Test(stationary.Plans>1 && stationary.Arrivals==0,"replanning without walking earns no progress");
    }

    // A 90-degree turn on the last 60 m can be accepted a metre early.
    // Hold at the inside wall, recenter, then force a replan to a second turn.
    private static void TightCorners()
    {
        var path=new TraversePath();
        var floor=new Surface { Clear=q =>
            (MathF.Abs(q.X)<.85f && q.Z is >947 and <961) ||
            (MathF.Abs(q.Z-957.5f)<.9f && q.X is >-.5f and <6) || (MathF.Abs(q.X-5)<.85f && q.Z>957) ||
            (MathF.Abs(q.Z-955)<.9f && q.X is >-6 and <.5f) || (MathF.Abs(q.X+5)<.85f && q.Z>954) };
        for(int pass=0;pass<2;pass++)
        {
            float z=960-2.5f*pass;
            void Tick(int ms,float step) => path.Tick(floor,default,new Vec(0,0,z-step),0,1000,3500*pass+ms);
            for(int t=0;t<500 && !path.Ready;t+=5) Tick(t,0);
            Tick(600,1.5f);
            Tick(1200,1.5f);
            Test(MathF.Abs(path.Bearing) is >95 and <125,"initial aim cuts the corner");
            Tick(1300,1.5f);
            Test(MathF.Abs(path.Bearing)>179,"retry the previous corner after a stall");
            Tick(1500,2.5f);
            Test(MathF.Abs(path.Bearing)==90 && path.Arrivals==pass+1,"retry earns no new progress");
            Tick(3300,2.5f);
            Test(path.Detours==pass+1 && !path.Ready,"continued obstruction triggers replan");
        }
        for(int ms=6900;ms<27000;ms+=50) path.Tick(floor,default,new Vec(0,0,955),0,1000,ms);
        Test(path.Arrivals==2,"stationary corner retries cannot refresh the 19 s watchdog");
    }

    private static bool WalkCorridor(string scene,float yaw,int goal)
    {
        var path=new TraversePath();
        // A 120 m inward leg at 5.4 m/s outlasts the 19 s radial watchdog.
        var p=scene=="dogleg" ? new Vec(120,0,200) : scene=="fork" ? new Vec(0,0,760) : new Vec(-1.3f,0,6);
        if (scene is "lip" or "mirror" or "sealed") p=new Vec(0,0,971);
        if (scene=="shelf") p=new Vec(-217,0,946.5f);
        if (scene=="offset") p=new Vec(0,0,944);
        bool valley=scene is "leftFork" or "rightFork";
        if (valley) p=new Vec(-178,0,588);
        if (scene is "southExit" or "noExit") p=new Vec(-1.8287f,0,5.7334f);
        if (scene=="lateLip") p=new Vec(0,0,614);
        bool enclosed=scene is "closed" or "sealed" or "noExit" or "border" or "ravine";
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
                "elbow" or "ravine" when MathF.Abs(q.X-p.X)>=390 || MathF.Abs(q.Z-p.Z)>=390 => null,
                "offset" when p.Z<958 && q.Z>984.5f => null,
                "stream" when Gap(p,q)>97 => null,
                _ when valley && (MathF.Abs(q.X-p.X)>=225 || MathF.Abs(q.Z-p.Z)>=225) => null,
                "retreat" when q.X<2 => new Floor(Ramp(q.Z),q.Z>965.3f ? .753f : 1f),
                "bank" when q.X is < -40 and > -56 && q.Z is > -30 and < 50 => new Floor(0,.53f),
                "water" when q.X is < -50 and > -260 && q.Z is > -75 and < 78 => new Floor(0,1,.5f),
                _ => new Floor(0,1)
            },
            Clear=q=>scene switch
            {
                // A live walk stopped near (-233,+878) on this approach.
                // Both synthetic trails offer an earlier turn. Only the first
                // continues beyond the survey window and out to a kilometre.
                "elbow" or "ravine" =>
                    q.Z is >-154 and <6 && MathF.Abs(q.X-.48f*q.Z)<29 ||
                    q.Z is >-3 and <879 && MathF.Abs(q.X+.25f*q.Z)<22 ||
                    q.X < -140 && (scene=="elbow" || q.X> -350) && MathF.Abs(q.Z-632+.6f*(q.X+150))<6,
                // A southern dead end near (-74,-154) and two failed northern
                // approaches inspired this synthetic fork. Only the first
                // case has a walkable shelf leading around the northern tip.
                "decoy" or "border" =>
                    q.Z is >-154 and <6 && MathF.Abs(q.X-.48f*q.Z)<29 ||
                    q.Z is >-3 and <951 && MathF.Abs(q.X+.225f*q.Z)<26 ||
                    scene=="decoy" && q.Z is >887 and <932 && q.X is >-440 and <-187,
                // Repeated approaches stopped around (-216,955) relative
                // to the truck. The corridor and southern exit are synthetic.
                "noExit" or "southExit" => q.Z is >-5 and <954.32f && MathF.Abs(q.X+.225f*q.Z)<20 ||
                    scene=="southExit" && q.X is >0 and <85 && (q.Z is >0 and <24 || q.X>57 && q.Z<24),
                // The 614 m plan sampled an apparent crossing at 977 m.
                // A narrow barrier requires taking the earlier fork.
                "lateLip" => q.Z>600 && MathF.Abs(q.X)<3 && (q.Z is <977.01f or >977.19f) ||
                    MathF.Abs(q.Z-604)<3 && q.X is >0 and <33 || MathF.Abs(q.X-30)<3 && q.Z>601,
                // Measured fourth-search origin and terminal range, synthetic
                // forks. The only supported exit starts behind the blind tip.
                "leftFork" or "rightFork" => q.Z is >508 and <952 &&
                    (MathF.Abs(q.X+178)<30 || q.Z>663 &&
                    ((scene=="leftFork" ? -1 : 1)*(q.X+178)>(q.Z<723 ? -30 : 110))),
                // A narrow obstruction between the old 62.5 cm probes.
                // Each side needs a different 20 m detour, then a return.
                "lip" => q.Z is <987.37f or >987.66f || q.X>20,
                "mirror" => q.Z is <987.37f or >987.66f || q.X< -20,
                // The far corner falls short. A longer approach starts
                // over 120 m inward across a wide, fully supported shelf.
                "shelf" => q.X is > -249 and < -33 && q.Z>668 &&
                    (q.X>= -72 || q.Z<840 || q.X< -80 && q.Z<963),
                // A wide approach exhausts the first search before the
                // next tile loads. Its 2.5 m offset lies between 5 m lanes.
                "offset" => (q.Z is >716 and <951 && MathF.Abs(q.X)<170) ||
                    (q.Z is >944 and <984 && MathF.Abs(q.X)<1.2f) ||
                    (q.Z is >976 and <984 && q.X is > -1.2f and <3.7f) ||
                    (q.Z>976 && MathF.Abs(q.X-2.5f)<1.2f),
                "sealed" => MathF.Abs(q.X)<12 && q.Z is >903 and <987.3f,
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
            if ((scene is "noExit" or "southExit") && Gap(p,new Vec(-216,0,955))<65) return false;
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
                return !enclosed && (scene!="changed" || path.Detours>0) &&
                    (scene!="retreat" || path.Retreats==1) &&
                    (scene!="offset" || path.Plans==2) &&
                    (scene is not ("lip" or "mirror" or "lateLip") || path.Detours==0 && path.Plans==1);
            float gain=outward ? radius : goal+1-radius;
            if (gain>best+.4f) { best=gain; progressAt=ms; }
            if (ms-progressAt>19000) return enclosed && outward && path.Samples>0;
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
