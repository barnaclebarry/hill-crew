using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.VehicleActions;
using UnityEngine;

// Three observed people on one moving body. Unity ray hits come from two
// measured planes and named rail faces. The normal resolver, animation,
// load transfer and fall solver all run as they do for an observing driver.
internal static partial class RagdollTests
{
    private static void HangingRiders(Action<bool,string> check,int sign)
    {
        var truck=new Truck(141,1);
        var car=new Car();
        var body=car.cachedRigidbody;
        const float half=.93f,height=1.95f,speed=4f;
        float angle=sign*9.95f*MathF.PI/180,c=MathF.Cos(angle),s=MathF.Sin(angle);
        body.position=new(0,.5f,0);
        body.rotation=new(0,0,MathF.Sin(angle/2),MathF.Cos(angle/2));
        body.speed=speed;
        body.angularVelocity=default;
        using var crew=new CrewBus(new Frame(1,1,true,0,.02f));
        using var port=new UnityFootPort(crew);
        using var walker=new WalkerModule(port);
        using var loads=new RiderLoadModule(walker);
        walker.Bind(crew);
        walker.FallRig=new FallRig(walker.ImpactRig,walker.FallWorld);
        loads.Bind(crew);
        var off=new List<RiderOff>();
        crew.On<RiderOff>(off.Add);
        crew.Track(truck,car);
        crew.Emit(new TruckView(truck,1,new(0,.5f,0),speed));
        crew.Emit(new CrewState(1,Mode.Driving,truck,truck,0,default));
        var prior=Physics.Exterior;
        object rail=new { transform=new { name="Roof_Rack" } };
        int hidden=0;
        static int Side(int player) => player==2 ? -1 : player==3 ? 1 : 0;
        static Truck Home(int player) => new((uint)(200+player),1);
        Vec Point(int player)
        {
            float x=Side(player)*half;
            return new(x*c-height*s,.5f+x*s+height*c,body.position.z);
        }
        Pose Ride(int player)
        {
            int side=Side(player);
            var p=Point(player);
            if (side==0) return new Pose(player,p,0,0,false)
                {Support=new RideContact(truck,new(0,height,0),new(0,1,0))};
            var hand=new GripContact(truck,GripPart.RoofRack,new(side*half,height,0),new(side,0,0));
            var hang=new Vec(p.X+.34f*side,p.Y-1.77f,p.Z);
            return new Pose(player,hang,-90*side,0,false) {Grip=hand,Hanging=true};
        }
        try
        {
            Physics.Exterior=(o,d,length)=>
            {
                if (MathF.Abs(d.x)>.95f)
                {
                    int side=-Math.Sign(d.x);
                    if (hidden==side || MathF.Abs(o.z-body.position.z)>.20f) return null;
                    float distance=(o.x*c+(o.y-.5f)*s)*side-half;
                    var p=new Vector3(o.x+distance*d.x,o.y+distance*d.y,o.z);
                    if (distance<0 || distance>length || MathF.Abs(-p.x*s+(p.y-.5f)*c-height)>.08f) return null;
                    return new RaycastHit(p,new(side*c,side*s,0),body,rail);
                }
                if (d.y>-.99f) return null;
                float top=.5f+(height+o.x*s)/c;
                if (o.y>=top && o.y-top<=length && MathF.Abs(o.x*c+(top-.5f)*s)<half &&
                    MathF.Abs(o.z-body.position.z)<1.2f)
                    return new RaycastHit(new(o.x,top,o.z),new(-s,c,0),body);
                return o.y>=0 && o.y<=length ? new RaycastHit(new(o.x,0,o.z),new(0,1,0),null) : null;
            };
            void Board(int p)
            {
                var pose=Ride(p);
                crew.Emit(new CrewState(p,Mode.Walking,Home(p),Home(p),-1,pose.Position));
                crew.Emit(new RemotePose(pose));
            }
            foreach(int rider in new[]{2,3,4}) Board(rider);
            int n=0;
            void Step(params int[] people)
            {
                n++;
                body.position=body.position with {z=.08f*n};
                if (n%5==0)
                    foreach(var p in people) crew.Emit(new RemotePose(Ride(p)));
                crew.Advance(crew.Current with {NowMs=n*20});
                int before=body.Loads;
                walker.FixedImpact(n*.02);
                walker.FixedSupport();
                loads.FixedLoad(n*.02);
                loads.FixedLoad(n*.02);
                check(body.Loads-before==people.Length,$"step {n} has {body.Loads-before} rather than {people.Length} loads");
                foreach (var p in people)
                {
                    int side=Side(p);
                    check(loads.TryWeight(p,out var w) && MathF.Abs(w.Newtons-784.8f)<.01f && w.Fraction==1 &&
                        w.Velocity==new Vec(0,0,speed) && FootMath.DistanceSquared(Point(p),w.Contact)<.0001f &&
                        w.Center==w.EffectivePoint,"one body and a fresh load through the actual contact");
                    var force=body.Applied.Skip(before).Single(f=>
                        MathF.Abs(f.at.x-w.Center.X)+MathF.Abs(f.at.z-w.Center.Z)<.001f);
                    float moment=force.at.x*force.push.y;
                    if (side!=0) check(-side*moment>500 && MathF.Abs(force.push.y+784.8f)<.01f,
                        "suspended riders apply distinct opposing moments");
                }
            }
            for(int i=0;i<35;i++) Step(2,3,4);
            check(off.Count==0,"steady hanging and standing with no transient removals");
            Console.WriteLine($"Projected moving roof and rails on {sign*9.95f:F2} degree bank. "+
                $"Nm {string.Join(", ",body.Applied.TakeLast(3).Select(f=>(f.at.x*f.push.y).ToString("F1")))}.");
            // The roof rider remains supported while a hanging rider falls.
            var f=Ride(2);
            var release=new FallStart(2,1,truck,FallCause.Impact,f.Position,f.Yaw,Point(2),new(0,0,speed),default);
            crew.Emit(release);
            check(off.Count==1 && off[0].Player==2 && off[0].Velocity==release.Velocity &&
                walker.ImpactRig(2).Falling,"handoff to the local solver releases the load without an extra impulse");
            for(int i=0;i<4;i++)
            {
                crew.Emit(new RemotePose(Ride(2)));
                Step(3,4);
            }
            crew.Emit(new MemberLeft(2,Home(2)));
            Step(3,4);
            check(off.Count==1 && walker.ImpactRig(2)==null,"departure during a roll retires only the fallen rider");
            hidden=1;
            Step(4);
            check(off.Count==2 && off[1].Player==3 && !loads.TryWeight(3,out _),"missing handhold removes only its load");
            crew.Forget(truck);
            Step();
            check(off.Count==3 && off[2].Player==4,"lost truck frees the final standing rider");
        }
        finally {Physics.Exterior=prior;}
    }

    private sealed class GrabJump : IWalkingInput
    {
        internal bool Up;
        public WalkAxes ReadAxes()=>new(0,0,0,false,Up);
    }

    private static void HangLaunch(Action<bool,string> check)
    {
        var truck=new Truck(141,1);
        var car=new Car();
        var body=car.cachedRigidbody;
        body.position=new(0,.50f,0);
        body.speed=0;
        body.angularVelocity=default;
        using var bus=new CrewBus(new Frame(1,2,false,0,.02f));
        var input=new GrabJump();
        bus.Register<IWalkingInput>(input);
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        using var loads=new RiderLoadModule(walker);
        walker.Bind(bus);
        walker.FallRig=new FallRig(walker.ImpactRig,walker.FallWorld);
        loads.Bind(bus);
        bus.Track(truck,car);
        bus.Emit(new TruckView(truck,1,new(0,.5f,0),0));
        bus.Emit(new CrewState(1,Mode.Driving,truck,truck,0,default));
        bus.Emit(new CrewState(2,Mode.Walking,new(143,1),truck,-1,new(0,0,-1.27f)));
        var prior=Physics.Exterior;
        var sweep=Physics.Sweep;
        object rail=new { transform=new { name="Roof_Rack" } };
        Pose pose=default;
        int lost=0,ends=0,launches=0,drops=0;
        FallStart launched=default;
        bus.On<LocalPose>(p=>pose=p.Value);
        bus.On<RiderOff>(_=>lost++);
        bus.On<GripReleased>(_=>drops++);
        bus.On<FallStart>(s=>{launched=s;launches++;});
        bus.On<FallRecovery>(_=>ends++);
        try
        {
            Physics.Exterior=(o,d,length)=>
            {
                if (d.z>.95f && MathF.Abs(o.x)<.30f && o.y is >2.50f and <2.68f)
                {
                    float z=body.position.z-.93f;
                    if (o.z<=z && z-o.z<=length) return new RaycastHit(new(o.x,o.y,z),new(0,0,-1),body,rail);
                }
                return d.y<-.99f && o.y>=0 && o.y<=length ? new RaycastHit(new(o.x,0,o.z),new(0,1,0),null) : null;
            };
            Physics.Sweep=(o,r,d,length)=>
            {
                if (d.y>=0 || o.y+d.y*length>r) return null;
                float distance=MathF.Max(0,(r-o.y)/d.y);
                return new RaycastHit(new(o.x+d.x*distance,0,o.z+d.z*distance),new(0,1,0),null){distance=distance};
            };
            int n=0;
            void Next()
            {
                n++;
                body.position=body.position with {z=body.position.z+body.speed*.02f};
                walker.FixedImpact(.02*n);
                walker.FixedSupport();
                loads.FixedLoad(.02*n);
                walker.SetView(0,true,false);
                bus.Advance(bus.Current with {NowMs=n*20});
            }
            Next();
            check(walker.Grounded && walker.GripOffer==default,"rail out of reach from ground");
            input.Up=true;
            for(int frame=0;frame<20 && walker.GripOffer==default;frame++) Next();
            input.Up=false;
            check(walker.GripOffer.Part==GripPart.RoofRack && !walker.Grounded,"jump exposes the actual rail");
            bus.Emit(new GripHold(true));
            Next();
            check(pose.Hanging && pose.Grip.Part==GripPart.RoofRack && pose.Support==default,
                "held input acquires the rail independently of the deck");
            for(int i=1;i<=60;i++)
            {
                body.speed=i*.10f;
                bus.Emit(new GripHold(true));
                Next();
                check(pose.Hanging && !walker.Fallen && loads.TryWeight(2,out var w) &&
                    MathF.Abs(w.Newtons-784.8f)<.01f && MathF.Abs(w.Velocity.Z-body.speed)<.001f &&
                    MathF.Abs(pose.Position.Z-body.position.z+1.27f)<.005f,
                    $"a single load through ordinary acceleration at step {i} (lost {lost}, releases {drops})");
            }
            int applied=body.Loads;
            car.isHardImpact=true;
            car.m_lastImpactTime=12;
            car.localImpactVelocity=new(0,0,6);
            body.speed=0;
            Next();
            check(walker.Fallen && drops==1 && lost==1 && launches==1 && launched.Cause==FallCause.Impact &&
                launched.Velocity==new Vec(0,0,6) && !loads.TryWeight(2,out _),
                "one hard-impact launch with the measured pre-impact velocity and no residual force");
            bus.Emit(new GripHold(false));
            for(int i=0;i<300 && walker.Fallen;i++) Next();
            check(!walker.Fallen && walker.Grounded && ends==1 && drops==1 && lost==1 && launches==1 &&
                !pose.Hanging && pose.Grip==default && pose.Support==default && body.Loads==applied &&
                pose.Position.Z>launched.Feet.Z+1,"land clear of the moving grip and restore free walking");
        }
        finally {Physics.Exterior=prior;Physics.Sweep=sweep;}
    }
}
