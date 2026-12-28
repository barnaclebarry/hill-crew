using System;
using HillCrew.V1;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private sealed class Lake : Scene,IWaterSurface
    {
        public Func<Vec,float?> SurfaceAt = _=>0;
        public bool TryWaterSurface(Vec near,out float y)
        {
            y=SurfaceAt(near) ?? float.NaN;
            return float.IsFinite(y);
        }
    }

    private static class Registry
    {
        public static bool TryGetWaterSurface(UnityEngine.Vector3 point,out float y)
        {
            y=10+.1f*point.x;
            return point.z>0;
        }
    }

    private static void SwimTests()
    {
        Test(UnityFootPort.ReadSurface(typeof(Registry),new Vec(2,20,1),out var y)==true && Near(y,10.2f) &&
            UnityFootPort.ReadSurface(typeof(Registry),new Vec(2,-50,1),out y)==true && Near(y,10.2f),
            "same projected river surface above and below the bed-independent probe");
        Test(UnityFootPort.ReadSurface(typeof(Registry),default,out _)==false &&
            UnityFootPort.ReadSurface(typeof(Lake),default,out _)==null,"dry and unavailable water probes differ");
        var exit=new Lake {FloorAt=_=>new Floor(0,1,.43f), SurfaceAt=_=>.43f};
        Test(!ExitSolver.Find(View,1,new ExitLayout(View.Position,0),exit,out _).Safe,
            "swimming does not extend vehicle exit depth");
        foreach (int rate in new[]{30,60,120})
        {
            FollowRipples(rate);
            WalkToLake(rate);
            JumpToWater(rate);
            ShoreTests(rate);
            BankToShore(rate);
            SwimToTruck(rate);
            DropToWater(rate);
            StreamedBed(rate);
        }
        var bank=new Lake { FloorAt=p=>new Floor(-1+p.Z,.7071f,1-p.Z) };
        var center=new Floor(-1,.7071f);
        Test(Trail.Standable(bank,new Vec(0,-1,0),center),"four depth-confirmed bank neighbours");
        bank.SurfaceAt=p=>p.Z<0 ? .11f : 0;
        Test(!Trail.Standable(bank,new Vec(0,-1,0),center),"mismatched downhill depth cannot support a bank");
        bank.SurfaceAt=p=>p.Z<0 ? null : 0;
        Test(!Trail.Standable(bank,new Vec(0,-1,0),center),"missing downhill waterline cannot support a bank");
        WetBankCasts();
        var remote=new RemoteMotion();
        var wet=new Pose(2,new Vec(0,-1.35f,0),10,1.65f,false)
        {
            Water=WaterMotion.Swimming, SwimDirection=new Vec(1,0,0), Stroke=.97f
        };
        remote.Start(wet);
        remote.Accept(wet,0,exit);
        remote.Accept(wet with {Stroke=.05f},100,exit);
        Test(Near(remote.Sample(150).Stroke,.01f) && !remote.Airborne(150) &&
            remote.Sample(470).SwimDirection==default,"remote phase wraps forward and delayed swimmer stops stroking");
    }

    private sealed class LakeProbe : Bus,IServiceProvider,IWaterProbe,IWaterSurface
    {
        public object GetService(Type type) => type==typeof(IWaterProbe) ? this : null;
        public bool TryWaterSurface(Vec near,out float y) { y=2; return true; }
        public bool TryDepth(Vec ground,out float metres) { metres=MathF.Max(0,2-ground.Y); return true; }
    }

    // Same measured depth and capsule casts as walking in the game. The fixture
    // supplies an inclined plane and exact lower-sphere intersection.
    private static void WetBankCasts()
    {
        const float angle=47.8f*MathF.PI/180;
        float up=MathF.Cos(angle), ramp=MathF.Tan(angle);
        float Bed(float z) => .4f+z*ramp;
        try
        {
            UnityEngine.Physics.Bank=p=>new(new(p.x,Bed(p.z),p.z),new(0,up,-MathF.Sin(angle)),null);
            UnityEngine.Physics.OverlapBank=(p,r)=>(p.y-Bed(p.z))*up<r;
            using var port=new UnityFootPort(new LakeProbe());
            var world=new WalkTerrain(port);
            var start=new Vec(0,.65f,0);
            var motor=new FootMotor();
            port.SetBody(true,start);
            motor.Start(2,start,0);
            motor.Step(.02f,default,false,world,port);
            Test(motor.Pose.Water==WaterMotion.Swimming,"real capsule begins floating");
            var forward=new WalkAxes(0,1,0);
            UnityEngine.Physics.WallZ=1.2f;
            for (int i=0;i<90;i++) motor.Step(1f/60,forward,false,world,port);
            var wait=motor.Pose;
            Test(wait.Position.Z is >.84f and <.901f && wait.Water==WaterMotion.Wading &&
                motor.Grounded,$"tangent clearance never bypasses a wall {wait.Position} {wait.Water}");
            Test(motor.RecoverWater(world,wait.Position),"interrupted wader recovers at supported bank");
            UnityEngine.Physics.WallZ=null;
            for (int i=0;i<60;i++) motor.Step(1f/60,forward,false,world,port);
            Test(motor.Pose.Water==WaterMotion.Dry && motor.Grounded &&
                motor.Pose.Position.Z>1.6f,"controller clears submerged tangent and reaches dry bank");
        }
        finally
        {
            UnityEngine.Physics.Bank=null;
            UnityEngine.Physics.OverlapBank=null;
            UnityEngine.Physics.WallZ=null;
        }
    }

    private static void FollowRipples(int rate)
    {
        float y=1.45f;
        var world=new Lake { FloorAt=_=>new Floor(0,1,y), SurfaceAt=_=>y };
        var motor=new FootMotor();
        motor.Start(1,new Vec(0,.10f,0),0);
        foreach (float next in new[]{1.45f,1.30f,1.25f,1.50f,1.35f,1.20f,1.34f})
        {
            y=next;
            var pose=motor.Step(1f/rate,default,false,world,null);
            Test(pose.Water==WaterMotion.Swimming && !motor.Grounded && Near(pose.Position.Y,MathF.Max(y-1.35f,0)),
                "small measured waves above exit depth do not reset swimming");
        }
        y=1.19f;
        var shallow=motor.Step(1f/rate,default,false,world,null);
        Test(motor.Grounded && shallow.Water==WaterMotion.Wading && shallow.Stroke==0,
            "leave only after the bed is shallower than the lower threshold");
    }

    private static void WalkToLake(int rate)
    {
        var bus=new Bus();
        var world=new Lake { Room=(_,_)=>true };
        float floorLimit=1.58f;
        world.FloorAt=p=>p.Z>=floorLimit ? null : new Floor(-MathF.Max(0,p.Z),.80f,MathF.Max(0,p.Z));
        world.SurfaceAt=p=>p.Z<=0 ? null : .02f*MathF.Max(0,p.Z-2);
        using var walker=new WalkerModule(world);
        walker.Bind(bus);
        bus.Emit(new CrewState(2,Mode.Walking,T2,T2,-1,default));
        int ms=(int)MathF.Round(1000f/rate);
        Pose Step(WalkAxes axes=default)
        {
            world.Axes=axes;
            bus.Tick(ms);
            return bus.Last<LocalPose>().Value;
        }
        Step();
        bus.Emit(new CrouchToggle());
        var forward=new WalkAxes(0,1,0);
        bool wade=false,swim=false,dry=false;
        world.Room=(p,height)=>height<1.3f || p.Z<=.7f;
        for (int i=0;i<rate;i++) Step(forward);
        var blocked=Step();
        Test(blocked.Crouched && blocked.Position.Z is >.7f and <.8f &&
            blocked.Water==WaterMotion.Wading && bus.Count<StanceChanged>()==1,
            "low tunnel cannot force a full-height swimmer through overhead rock");
        world.Room=(_,_)=>true;
        bus.Emit(new Decision(new Request(1,2,1,new Intent(ActionKind.TakeHook,T2)),true,""));
        for (int i=0;i<rate*2;i++)
        {
            var p=Step(forward);
            wade |= p.Water==WaterMotion.Wading && !p.Crouched && p.SurfaceY-p.Position.Y>1;
            swim |= p.Water==WaterMotion.Swimming;
            if (p.Water!=WaterMotion.Dry)
                Test(bus.Last<CameraTarget>().World.Y>=p.SurfaceY+.12f && p.Carrying,
                    "accepted eyes stay dry through automatic rise with a hook");
        }
        var deep=Step();
        Test(wade && swim && !deep.Crouched && deep.Water==WaterMotion.Swimming &&
            deep.Position.Z>3.4f && Near(deep.SurfaceY-deep.Position.Y,1.35f) && !walker.Grounded &&
            bus.Count<StanceChanged>()==2 && !bus.Last<StanceChanged>().Crouched,
            "waist depth, stand once, swim into a channel with no reachable bottom");
        bus.Emit(new CrouchToggle());
        var tread=Step(new WalkAxes(0,0,0,true,true));
        Test(!tread.Crouched && tread.Position==deep.Position && tread.SwimDirection==default &&
            Near((tread.Stroke-deep.Stroke+1)%1,.35f*ms/1000) && !walker.CanClimbShore,
            "tread steadily, no summit hint or jump over open water");
        var diag=Step(new WalkAxes(1,1,0,true));
        var dx=diag.Position.X-tread.Position.X;
        Test(Near(dx,ms*.001f*1.65f/MathF.Sqrt(2)) && Near(diag.SwimDirection.X,MathF.Sqrt(.5f)),
            "diagonal swimming cannot exceed stroke speed");
        bool hysteresis=false,shallow=false;
        for (int i=0;i<rate*3;i++)
        {
            var back=Step(new WalkAxes(0,-1,0));
            if (back.Position.Z is >1.23f and <1.35f) hysteresis|=back.Water==WaterMotion.Swimming;
            shallow|=back.Water==WaterMotion.Wading && back.Position.Z<1.20f && walker.Grounded;
            dry|=back.Water==WaterMotion.Dry && back.Position.Z<0 && walker.Grounded;
        }
        Test(hysteresis && shallow && dry && bus.Count<Intent>()==0 && world.Starts==1,
            "hysteresis, wade ashore, no recall or forced body rebind");
    }

    private static void JumpToWater(int rate)
    {
        var world=new Lake { FloorAt=p=>p.Z<.20f ? new Floor(1.25f,1) : null };
        var motor=new FootMotor();
        motor.Start(2,new Vec(0,1.25f,0),0);
        for (int i=0;i<rate*2;i++)
            motor.Step(1f/rate,new WalkAxes(0,1,0,false,i==0),false,world,null);
        Test(motor.Pose.Water==WaterMotion.Swimming && Near(motor.Pose.Position.Y,-1.35f) &&
            motor.Pose.Position.Z>3 && !motor.Grounded,"jump arc reaches an observed surface without a bottom");
        var was=motor.Pose.Position;
        world.Clear=p=>p.Z<=was.Z+.01f;
        motor.Step(.1f,new WalkAxes(0,1,0),false,world,null);
        Test(motor.Pose.Position==was && motor.Pose.Water==WaterMotion.Swimming,
            "underwater obstacle holds a swimmer at the nearest clear surface");
        world.Clear=_=>true;
        world.SurfaceAt=_=>float.NaN;
        motor.Step(.1f,new WalkAxes(0,1,0),false,world,null);
        Test(motor.Pose.Position==was && motor.Traversal.Phase==TraversalPhase.Waiting &&
            motor.Pose.Water==WaterMotion.Dry && motor.Pose.Stroke==0,
            "lost surface plus absent floor cannot grant flight");
        world.SurfaceAt=_=>0;
        motor.Step(.1f,new WalkAxes(0,1,0),false,world,null);
        Test(motor.Pose.Position.Z>was.Z && motor.Pose.Water==WaterMotion.Swimming,
            "resume on measured water without a truck reset");
    }

    private static void BankToShore(int rate)
    {
        foreach(float grade in new[]{47.8f,35,55})
        {
            float up=MathF.Cos(grade*MathF.PI/180);
            float ramp=MathF.Tan(grade*MathF.PI/180);
            var world=new Lake { FloorAt=p=>{
                float height=MathF.Min(.18f,p.Z*ramp-1.6f);
                return new Floor(height,height<.18f ? up : 1,MathF.Max(0,-height));
            }};
            var motor=new FootMotor();
            motor.Start(2,new Vec(0,-1.35f,0),0);
            motor.Step(.02f,default,false,world,null);
            bool waded=false;
            for(int i=0;i<rate*4;i++)
            {
                motor.Step(1f/rate,new WalkAxes(0,1,0),false,world,null);
                waded|=motor.Pose.Water==WaterMotion.Wading;
            }
            var pose=motor.Pose;
            Test(grade>Trail.MaxSlope ? pose.Water==WaterMotion.Swimming && !waded :
                motor.Grounded && pose.Water==WaterMotion.Dry && waded && pose.Position.Z>2,
                $"slope {grade} ends {pose.Water} at {pose.Position} with {motor.Traversal.Phase}");
            if (grade>Trail.MaxSlope) continue;
            for(int i=0;i<rate*5 && motor.Pose.Water!=WaterMotion.Swimming;i++)
                motor.Step(1f/rate,new WalkAxes(0,-1,0),false,world,null);
            Test(motor.Pose.Water==WaterMotion.Swimming && motor.Pose.Position.Z<.30f,
                $"slope {grade} returns from dry ground to swimming at {motor.Pose.Position}");
        }
    }

    private static void SwimToTruck(int rate)
    {
        var start=new Vec(0,-2.8f,0);
        var forward=new Vec(0,0,1);
        foreach (int interruption in new[]{0,1,2,3})
        {
            var deck=new MovingDeck { Water=true, Origin=new Vec(0,-1.30f,2.38f) };
            var motor=new FootMotor();
            deck.SetBody(true,start);
            motor.Start(2,start,0);
            motor.Step(1f/rate,default,false,deck,deck);
            Test(motor.Shore(deck,start,forward,false,out _,out _),"parked hood in reach above water");
            deck.Velocity=new Vec(.13f,0,0);
            Test(!motor.Shore(deck,start,forward,false,out _,out _),"moving hood cannot offer a water climb");
            deck.Velocity=default;
            bool seen=false,retreat=false;
            for (int i=0;i<rate;i++)
            {
                if (i==rate/4)
                {
                    if (interruption==1) deck.Velocity=new Vec(.13f,0,0);
                    if (interruption==2) deck.Truck=new Truck(T1.NetworkId,T1.Generation+1);
                    if (interruption==3) deck.Origin=deck.Origin with {X=.07f};
                }
                motor.Step(1f/rate,new WalkAxes(0,i==0 ? 1 : 0,0,false,i==0),false,deck,deck);
                seen|=motor.Traversal.Phase==TraversalPhase.Mantle;
                retreat|=motor.Traversal.Reason=="Retreat";
            }
            var pose=motor.Pose;
            Test(seen && (interruption==0 ?
                !retreat && motor.Grounded && pose.Water==WaterMotion.Dry && pose.Support.Truck==T1 :
                retreat && !motor.Grounded && pose.Water==WaterMotion.Swimming && pose.Support==default &&
                FootMath.DistanceSquared(start,pose.Position)<.001f),
                $"swim to truck at {rate} Hz, disruption {interruption}, {pose.Position}, {pose.Water}");
        }
    }

    private static void ShoreTests(int rate)
    {
        var world=new Lake {FloorAt=p=>p.Z<.38f ? null : new Floor(.15f,1)};
        var motor=new FootMotor();
        motor.Start(2,new Vec(0,-1.35f,0),0);
        motor.Step(.02f,default,false,world,null);
        var at=motor.Pose.Position;
        var forward=new Vec(0,0,1);
        Test(motor.Shore(world,at,forward,false,out _,out _) && !motor.Shore(world,at,forward,true,out _,out _),
            "only an unoccupied arm pair can brace above the waterline");
        world.Clear=p=>p.Y<-.4f || p.Z>.2f;
        motor.Step(.1f,new WalkAxes(0,1,0,false,true),false,world,null);
        Test(motor.Pose.Water==WaterMotion.Swimming,"headroom blocks the lift, even with a clear pad");
        world.Clear=_=>true;
        motor.Step(.02f,default,false,world,null);
        for (int i=0;i<rate;i++)
            motor.Step(1f/rate,new WalkAxes(0,1,0,false,i==0),false,world,null);
        Test(motor.Grounded && motor.Pose.Water==WaterMotion.Dry && Near(motor.Pose.Position.Y,.15f),
            "verified shore lift lands on a broad clear pad");

        motor.Start(2,at,0);
        motor.Step(.02f,default,false,world,null);
        for (int i=0;i<rate/4;i++)
            motor.Step(1f/rate,new WalkAxes(0,1,0,false,i==0),false,world,null);
        Test(motor.Traversal.Phase==TraversalPhase.Mantle,"shore rise in progress");
        world.FloorAt=_=>null;
        for (int i=0;i<rate/2;i++) motor.Step(1f/rate,default,false,world,null);
        Test(motor.Pose.Water==WaterMotion.Swimming && Near(motor.Pose.Position.Y,at.Y) &&
            Near(motor.Pose.Position.Z,at.Z),"lost pad safely retreats to actual surface");
        world.FloorAt=p=>p.Z<.38f ? null : new Floor(.41f,1);
        Test(!motor.Shore(world,at,forward,false,out _,out _),"shore is too high above the measured water");
        world.FloorAt=p=>p.Z<.38f ? null : new Floor(-.20f,1,.20f);
        for (int i=0;i<rate;i++)
            motor.Step(1f/rate,new WalkAxes(0,1,0,false,i==0),true,world,null);
        Test(motor.Grounded && motor.Pose.Carrying && motor.Pose.Water==WaterMotion.Wading,
            "one arm can clear a submerged shelf without dropping the line");
    }
}
