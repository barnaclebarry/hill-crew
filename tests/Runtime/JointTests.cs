using System;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

// Deterministic contact world. It deliberately returns the first point
// touched by the sphere, as the adapter does, not a pre-slid endpoint.
internal static class JointTests
{
    private static readonly Truck Truck = new(53,2);

    private sealed class Plane : IFallWorld
    {
        internal Vector3 Up = Vector3.UnitY;
        internal Vec Speed;
        internal int Calls, Hits, FailAt;
        internal bool Overlap;
        public Vec Gravity => new(0,-9.81f,0);
        public bool Sweep(Vec point,Vec motion,float radius,out Vec allowed,out Vec normal,out Vec velocity)
        {
            var from = V(point);
            var move = V(motion);
            allowed = Game(from+move);
            normal = velocity = default;
            if (++Calls == FailAt) return false;
            float height = Vector3.Dot(from,Up)-radius;
            if (height < -.001f) Overlap = true;
            float approach = -Vector3.Dot(Up,move);
            if (approach <= 0 || approach < height || height < -.001f) return true;
            float travel = MathF.Max(0,height/approach-.002f/move.Length());
            allowed = Game(from+travel*move);
            normal = Game(Up);
            velocity = Speed;
            ++Hits;
            return true;
        }
    }

    private sealed class Bank : IFallWorld
    {
        internal Vector3 Wall;
        internal float Gap;
        internal int FloorHits,WallHits;
        internal float MaxPenetration;
        public Vec Gravity => new(0,-9.81f,0);
        public bool Sweep(Vec point,Vec motion,float radius,out Vec allowed,out Vec normal,out Vec velocity)
        {
            var p=V(point);
            var v=V(motion);
            var t=1f;
            Vector3 n=default;
            void Clip(Vector3 axis,float offset)
            {
                float clearance=Vector3.Dot(p,axis)+offset-radius;
                MaxPenetration=MathF.Max(MaxPenetration,-clearance);
                float speed=-Vector3.Dot(v,axis);
                if (speed<=0 || speed*t<clearance) return;
                t=MathF.Max(0,clearance/speed);
                n=axis;
            }
            Clip(Vector3.UnitY,0);
            Clip(Wall,Gap);
            if (n!=default)
            {
                if (n==Wall) WallHits++; else FloorHits++;
                t=MathF.Max(0,t-.002f/v.Length());
            }
            allowed=Game(p+t*v);
            normal=Game(n);
            velocity=default;
            return true;
        }
    }

    // A reversing truck released the rider between its deck and a bank
    // at roughly 5.1 m/s. Exercise a hip-first impact, a trapped elbow
    // and a boot sliding into the ground/wall seam against two intersecting planes.
    private static void Strike(Action<bool,string> check,float yaw,float pitch,float offset)
    {
        var world=new Bank { Wall=Vector3.Transform(Vector3.UnitZ,Turn(pitch,yaw,0)),Gap=offset };
        var start=new FallStart(3,1,Truck,FallCause.Brake,new(0,1.95f,0),164,new(0,1.95f,0),
            new(.22f,.67f,-5.08f),new(-.017f,.022f,-.055f));
        var actor=new HumanRig(3);
        var fall=new FallRig(_=>actor,world);
        actor.Walk(new(3,start.Feet,start.Yaw,0,false),.02f);
        check(fall.Begin(start),"bank reuses standing pose");
        float peak=0;
        int quiet=0,steps=0;
        while (steps<200 && quiet<18)
        {
            if (!fall.Step(3,1,.02f) || !fall.TrySample(3,1,out var s) || s.Step!=++steps)
                throw new InvalidOperationException("bank interrupted or advanced physics more than once");
            peak=MathF.Max(peak,Error(actor));
            bool rests=s.Supported && s.MaxSpeed<=1.4f && V(s.Velocity).Length()<=.75f;
            quiet=rests ? quiet+1 : 0;
        }
        check(world.FloorHits>0 && world.WallHits>0 && quiet==18,$"bank {yaw} contacts settle");
        check(peak<.012f,$"bank {yaw} segment error {1000*peak:F2} mm");
        check(world.MaxPenetration<.001f,$"bank {yaw} corner penetration {1000*world.MaxPenetration:F2} mm");
    }

    private static float Error(HumanRig rig)
    {
        float max = 0;
        for (int side = -1; side <= 1; side += 2)
        {
            void Check(Joint a,float length)
            {
                float d = Vector3.Distance(rig.Joints[(int)a].P,rig.Joints[(int)a+1].P);
                max = MathF.Max(max,MathF.Abs(d-length));
            }
            Check(Side(side,Joint.ShoulderL,Joint.ShoulderR),.302f);
            Check(Side(side,Joint.ElbowL,Joint.ElbowR),.288f);
            Check(Side(side,Joint.ThighL,Joint.ThighR),.424f);
            Check(Side(side,Joint.KneeL,Joint.KneeR),.401f);
        }
        return max;
    }

    public static int Run()
    {
        int passed = 0;
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException("Joint solver " + message);
            ++passed;
        }
        var plane = new Plane();
        var rig = new HumanRig(3);
        var fall = new FallRig(n=>n==3 ? rig : null,plane);
        var start = new FallStart(3,1,Truck,FallCause.Brake,new(0,1.1f,0),0,new(0,1.1f,0),new(0,0,8),default);
        FallSample Read()
        {
            if (!fall.TrySample(3,1,out var s)) throw new InvalidOperationException("No body sample");
            return s;
        }

        Check(!fall.Begin(start with { Id=0 }) && !fall.Begin(start with { Player=5 }) &&
            !fall.Begin(start with { Velocity=new(float.NaN,0,0) }),"invalid release cannot start or allocate an actor");
        rig.Sit(new(Truck,1,default,default),.02f);
        Check(!fall.Begin(start),"interior occupant stays in the seat");
        rig.Walk(new(3,start.Feet,0,0,false),.02f);
        Check(fall.Begin(start) && !fall.Begin(start) && !rig.TryMassCenter(out _,out _),
            "one transfer releases the supported mass");
        var initial = Read();
        Check(!fall.Step(3,2,.02f) && !fall.Step(3,1,float.NaN) && !fall.Step(3,1,.11f),
            "wrong release or unsupported elapsed time");
        plane.FailAt = 21;
        Check(!fall.Step(3,1,.06f) && Read() == initial && rig.Pelvis.World == initial.Pelvis,
            "failed query in a later substep rolls the entire frame back");
        Check(fall.Step(3,1,.02f),"free fixed step");
        var free = Read();
        Check(free.Step == 1 && !free.Supported && MathF.Abs(free.Velocity.Y+.1962f)<.01f &&
            MathF.Abs(free.Pelvis.Z-initial.Pelvis.Z-.16f)<.001f,
            "gravity once and original contact speed");
        for (int i=0; i<8; i++) fall.Step(3,1,.02f);
        var update = free with
        {
            Step = 6, Pelvis = new(4,2,1.4f), Velocity = new(-2,1,3),
            Up = new(1,0,0), Forward = new(0,0,1)
        };
        fall.Correct(update);
        var corrected = Read();
        Check(corrected.Step == 9 && corrected.Pelvis == update.Pelvis && corrected.Velocity == update.Velocity &&
            corrected.Up.X>.999f && corrected.Forward.Z>.999f && Error(rig)<.006f,
            "late sender correction turns the whole skeleton despite an ahead-of-sender local counter");
        fall.Correct(free);
        fall.Correct(update with { Step=10, Up=new(0,0,1) });
        Check(Read()==corrected,"stale and nonorthogonal corrections rejected");
        fall.Cancel(3,2);
        Check(Read()==corrected,"wrong release id cannot cancel");
        fall.Cancel(3,1);
        Check(!rig.Falling && !fall.TrySample(3,1,out _),"despawn retires the body");
        Check(fall.Begin(start with { Id=2 }),"a new release can reuse the actor");
        var water = new FallRecovery(3,2,1,new(2,0,3),27,false) { Swimming=true, SurfaceY=1.35f };
        fall.Recover(water);
        var floating = new Pose(3,water.Feet,water.Yaw,0,false)
            { Water=WaterMotion.Swimming, SurfaceY=water.SurfaceY };
        for (int i=0; i<14; ++i) rig.Walk(floating,.02f);
        Check(!rig.Falling && rig.RecoveryWeight==0 && rig.Water==WaterMotion.Swimming &&
            !rig.Crouched && !rig.OnDeck,"deep-water recovery returns to the stroke instead of standing");

        var spin = start with { Cause=FallCause.Rollover, Velocity=new(4,-2,7), AngularVelocity=new(3,0,4) };
        var bed = start with { Cause=FallCause.Impact, Velocity=new(0,0,12), AngularVelocity=new(2,0,0) };
        var hang = start with { Cause=FallCause.Bump, Velocity=new(0,1,8), AngularVelocity=new(2,1,3),
            Contact=new(0,2.87f,.34f) };
        Case(Check,start,50);
        Case(Check,start with {Velocity=new(0,0,5), AngularVelocity=new(1,2,-1)},50,firstLanding:true);
        Case(Check,bed,50,bed:true);
        Case(Check,hang,50,hang:true);
        foreach (int rate in new[]{30,50,60,120}) Case(Check,spin,rate);
        Case(Check,start,50,slope:18);
        Case(Check,start,50,slope:56);
        Case(Check,start with { Velocity=new(0,0,6) },50,deckSpeed:4);
        Strike(Check,20,0,3.1f);
        Strike(Check,30,-6,1.9f);
        Strike(Check,-10,0,2.7f);
        return passed;
    }

    private static void Case(Action<bool,string> check,FallStart start,int rate,
        bool bed=false,bool hang=false,float slope=0,float deckSpeed=0,bool firstLanding=false)
    {
        var world = new Plane
        {
            Up = Vector3.Transform(Vector3.UnitY,Turn(roll:slope)),
            Speed = new(0,0,deckSpeed)
        };
        var actor = new HumanRig(start.Player);
        var fall = new FallRig(_=>actor,world);
        var pose = new Pose(start.Player,start.Feet,start.Yaw,0,false);
        float dt = 1f/rate;
        if (bed)
        {
            var support = new RideContact(Truck,default,new(0,1,0));
            pose = pose with { Crouched=true, BedSeated=true, Support=support };
            actor.SetDeck(support,new(0,1,0),default);
        }
        if (hang)
        {
            var grip = new GripContact(Truck,GripPart.RoofRack,default,new(0,0,-1));
            pose = pose with { Grip=grip,Hanging=true };
            actor.SetGrip(grip,start.Contact,grip.LocalNormal,start.Velocity);
        }
        actor.Walk(pose,dt);
        string name = $"{start.Cause} {rate} Hz, {slope} degrees, deck {deckSpeed}, first recovery={firstLanding}";
        check(fall.Begin(start) && actor.GripWeight==0 && actor.BedWeight==0 && !actor.OnDeck,
            name+" releases hands, deck and seated posture once");
        fall.TrySample(3,1,out var sample);
        var spin = Vector3.Cross(V(start.AngularVelocity),V(sample.Pelvis)-V(start.Contact));
        check(Vector3.Distance(V(sample.Velocity),V(start.Velocity)+spin)<.001f &&
            sample.MaxSpeed >= V(sample.Velocity).Length()-.001f,name+" launch includes displacement from contact");
        float quiet = 0, error = 0;
        bool settled = false, valid = true;
        bool boots=start.Cause==FallCause.Brake && slope==0 && deckSpeed==0;
        float lastRoll=0;
        Quaternion previous=default;
        for (int i=0; i<rate*4; ++i)
        {
            if (!fall.Step(3,1,dt) || !fall.TrySample(3,1,out sample))
                throw new InvalidOperationException("No fixed-step response");
            valid &= sample.Step == i+1 && sample.Pelvis == actor.Pelvis.World &&
                MathF.Abs(Vector3.Dot(V(sample.Up),V(sample.Forward)))<.001f;
            error = MathF.Max(error,Error(actor));
            bool rests = sample.Supported && sample.MaxSpeed<=1.4f && V(sample.Velocity).Length()<=.75f;
            quiet = rests ? quiet+dt : 0;
            settled |= quiet >= .35f;
            if (boots && i==0)
            {
                foreach (int side in new[]{-1,1})
                {
                    int ankle=(int)Side(side,Joint.AnkleL,Joint.AnkleR);
                    var free=actor.Joints[ankle-1].Q*Turn(9,side*7);
                    check(MathF.Abs(Quaternion.Dot(actor.Joints[ankle].Q,free))>.99999f,
                        name+" no boot correction before a measured hit");
                }
            }
            if (boots && i>=rate*3)
            {
                var at=actor.Joints[(int)Joint.AnkleL].Q;
                if (previous!=default)
                    lastRoll=MathF.Max(lastRoll,1-MathF.Abs(Quaternion.Dot(at,previous)));
                previous=at;
            }
            // Exercise the actual .35 second quiet window as well as the
            // existing four-second holds. The latter include later bounces.
            if (firstLanding && settled) break;
        }
        check(valid && world.Hits>0 && !world.Overlap && error<.012f,name+" constrained contact, limb error "+error);
        if (deckSpeed != 0)
        {
            check(!settled && MathF.Abs(sample.Velocity.Z-deckSpeed)<.1f,
                "travelling deck cannot report a stationary body");
            return;
        }
        if (slope > 45)
        {
            check(!settled && !sample.Supported && sample.Pelvis.Y < -2,
                "steep bank cannot provide stationary support");
            return;
        }
        check(settled && sample.Supported,name+" supports a sustained landing");
        // Inspect the rigid leather and sole vertices themselves. A swept
        // 95 mm ankle can be above the floor with its toe still underground.
        float Lowest(Pattern skin)
        {
            float depth=float.MaxValue;
            foreach(var v in skin.Data)
                if ((v.W.A is Joint.AnkleL or Joint.AnkleR) && v.W.Blend==0)
                {
                    int j=(int)v.W.A;
                    depth=MathF.Min(depth,actor.Joints[j].Point(v.P-Bind[j]).Y);
                }
            return depth;
        }
        var shoe=boots ? new TrailMesh(actor.Jacket).Skins[(int)Garment.Body] : null;
        if (boots)
        {
            float depth=Lowest(shoe);
            check(depth>-.02f && depth<.02f,name+" prone boot clears the floor at rest, m="+depth);
            if (!firstLanding)
                check(lastRoll<1-MathF.Cos(5*Rad/2),name+" resting ankle stays quiet between sweep hits");
        }
        bool crouch = bed || hang;
        var end = new FallRecovery(3,1,sample.Step,sample.Pelvis with { Y=0 },0,crouch);
        if (slope > 0)
            end = end with { Feet=sample.Pelvis with { Y=-sample.Pelvis.X*world.Up.X/world.Up.Y } };
        fall.Recover(end);
        check(!actor.Falling && actor.RecoveryWeight==1 && !fall.TrySample(3,1,out _),
            name+" one get-up transition");
        var target = new Pose(3,end.Feet,0,0,false) { Crouched=crouch };
        float last = 1;
        float low=float.MaxValue;
        for (int j=0; j<rate; ++j)
        {
            actor.Walk(target,dt);
            if (boots) low=MathF.Min(low,Lowest(shoe));
            valid &= actor.RecoveryWeight<=last && Error(actor)<.004f;
            last = actor.RecoveryWeight;
        }
        if (boots) check(low>-.02f,name+" soles clear the floor through get-up, m="+low);
        check(valid && last==0 && actor.Crouched==crouch && !actor.Airborne && actor.GripWeight==0 &&
            actor.TryMassCenter(out _,out _),name+" animation follows the accepted clearance posture");
    }
}
