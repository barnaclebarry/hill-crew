using System;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Foot.Tests
{
    internal class Scene : Surface, IFootPort
    {
        public bool Active, LayoutMissing, Fault, Stuck;
        public int Starts,Stops;
        public Vec Feet;
        public WalkAxes Axes;
        public readonly System.Collections.Generic.Dictionary<int,HumanRig> Visible=new();
        public bool TryLayout(TruckView truck,out ExitLayout layout)
        {
            layout=new ExitLayout(truck.Position,0);
            return !LayoutMissing;
        }
        public void SetBody(bool active,Vec feet)
        {
            if (active) Starts++; else Stops++;
            Active=active;
            Feet=feet;
        }
        public WalkAxes ReadAxes() => Axes;
        public Vec MoveBody(Vec delta)
        {
            if (Fault || !Active) throw new InvalidOperationException("Controller lost");
            if (Stuck) return Feet;
            return Feet=new Vec(Feet.X+delta.X,Feet.Y+delta.Y,Feet.Z+delta.Z);
        }
        public void Show(HumanRig actor) => Visible[actor.Player]=actor;
        public void Hide(int player) => Visible.Remove(player);
        public void Dispose() { }
    }

    public static partial class Program
    {
        private static void WalkTests()
        {
            var ground=new Surface();
            var motor=new FootMotor();
            Pose Move(WalkAxes axes,bool loaded=false,float dt=.1f) => motor.Step(dt,axes,loaded,ground,null);
            void Start() => motor.Start(2,default,0);
            Start();
            var diagonal=Move(new WalkAxes(1,1,0));
            Test(Near(diagonal.SpeedMps,2.15f) && Near(diagonal.Position.X,diagonal.Position.Z),"diagonal cap");
            Start();
            var forward=new WalkAxes(0,1,90,true);
            Test(Near(Move(forward).Position.X,.54f) && Near(motor.Pose.Position.Z,0),"camera-relative sprint");
            Test(Near(Move(forward,true).SpeedMps,2.15f),"carrying disables sprint");
            Test(Move(default).SpeedMps==0 && Move(new WalkAxes(.07f,0,0)).SpeedMps==0,"stick drift");
            Test(Move(new WalkAxes(float.NaN,1,0)).SpeedMps==0,"bad device sample");
            Test(Move(forward,dt:float.NaN).SpeedMps==0,"bad delta");
            Test(Near(Move(forward,dt:8).Position.X,1.295f),"hitch movement capped");
            Start();
            ground.FloorAt=p=>p.X>.1f ? new Floor(.24f,1) : new Floor(0,1);
            Test(Near(Move(forward).Position.Y,.24f),"small step up");
            foreach(var block in new Floor?[]{null,new(.4f,1),new(-2,1),new(0,.65f),new(0,1,.7f)})
            {
                Start();
                ground.FloorAt=p=>p.X>.1f ? block : new Floor(0,1);
                Test(Move(forward).Position.X<=.1f,"reject void, tall steps, drops, steep slope or water");
            }
            Start();
            ground.FloorAt=p=>new Floor(0,1);
            ground.Clear=p=>p.X<=.01f;
            var slide=Move(new WalkAxes(1,1,0));
            Test(slide.Position.X<=.01f && slide.Position.Z>.1f,"wall slide");
            Start();
            ground.Clear=p=>true;
            ground.FloorAt=p=>new Floor(-.65f,1);
            var falling=Move(default);
            Test(falling.Position.Y<0 && falling.Position.Y>-.2f,"gravity");
            Test(Near(Move(default).Position.Y,-.36f) && Near(Move(default).Position.Y,-.65f),"grounded");
            ground.FloorAt=p=>null;
            var edge=motor.Pose.Position;
            for (int i=0;i<25;i++) Move(forward);
            Test(motor.Pose.Position==edge && !motor.Grounded,"unloaded terrain holds the last step without returning to the car");
            ground.FloorAt=p=>new Floor(-.65f,1);
            Test(Move(forward).Position.X>edge.X && motor.Grounded,"movement resumes when terrain loads");
            HangTests();
            TrailTests();
            MantleTests();
            SurfaceLossTests();
            RideTests();
        }

        private sealed class MovingDeck : Scene,IRideGround,IWaterSurface
        {
            internal Truck Truck=T1;
            internal Vec Origin,Velocity;
            internal System.Numerics.Quaternion Attitude=System.Numerics.Quaternion.Identity;
            internal bool Water,Present=true;
            internal float Road=-2.10f;
            internal MovingDeck()
            {
                FloorAt=p=>At(p,out var hit) ? new Floor(hit.World.Y,hit.Normal.Y) :
                    Water ? null : new Floor(Road,1);
                Room=(_,_)=>true;
            }
            private static Vec Rotate(Vec v,System.Numerics.Quaternion q)
            {
                var p=System.Numerics.Vector3.Transform(new(v.X,v.Y,v.Z),q);
                return new Vec(p.X,p.Y,p.Z);
            }
            internal Vec World(Vec at) => DeckPoint.Add(Origin,Rotate(at,Attitude));
            internal RideContact Anchor(Vec at) => new(Truck,at,new Vec(0,1,0));
            private bool At(Vec near,out DeckPoint hit)
            {
                hit=default;
                var normal=Rotate(new Vec(0,1,0),Attitude);
                if (!Present || normal.Y<.75f) return false;
                var local=DeckPoint.Subtract(near,Origin);
                local=local with {Y=-(normal.X*local.X+normal.Z*local.Z)/normal.Y};
                var p=Rotate(local,System.Numerics.Quaternion.Conjugate(Attitude));
                return Locate(Anchor(p with {Y=0}),out hit);
            }
            public bool TryDeck(Vec feet,out DeckPoint hit) => At(feet,out hit) && MathF.Abs(hit.World.Y-feet.Y)<=.1f;
            public bool Locate(RideContact contact,out DeckPoint hit,bool verify=true)
            {
                var p=contact.LocalPoint;
                hit=new(contact,World(p),Rotate(contact.LocalNormal,Attitude),Velocity);
                return Present && contact.Truck==Truck && MathF.Abs(p.X)<=1.15f && MathF.Abs(p.Z)<=2 &&
                    MathF.Abs(p.Y)<=.03f && hit.Normal.Y>=.75f;
            }
            public bool TryWaterSurface(Vec near,out float y)
            {
                y=-1.45f;
                return Water && !At(near,out _);
            }
        }

        private static void RideTests()
        {
            foreach (int hz in new[]{30,60,120})
            {
                RidePose(hz);
                DeckTraction(hz);
                RideLeap(hz,false);
                RideLeap(hz,true);
            }
            FenderMantle();
            RideObserver();
            RideBus();
        }

        // Measured low fender, 0.32 m inboard, on a rolled cabin vehicle.
        // A normal climb cannot use this height. Both hands need this truck.
        private static void FenderMantle()
        {
            MovingDeck Fender(float rise=1.235f,float grade=.176f)
            {
                float tilt=MathF.Atan(grade),center=.455f+2*MathF.Cos(tilt);
                var deck=new MovingDeck
                {
                    Road=0,Origin=new Vec(0,rise+(center-.49f)*grade,center),
                    Attitude=System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX,-tilt)
                };
                var terrain=deck.FloorAt;
                deck.FloorAt=p=>terrain(p) is Floor f && p.Y+.48f>=f.Height && p.Y-1.46f<=f.Height ? f : null;
                deck.Clear=p=>p.Z<=.155f || p.Y>=rise-.08f;
                deck.SetBody(true,default);
                return deck;
            }
            var facing=new Vec(0,0,1);
            bool Reach(MovingDeck deck)=>Ledge.TryLanding(deck,default,facing,false,out _);
            var measured=Fender();
            Test(Ledge.TryLanding(measured,default,facing,false,out var pad,out var lip) &&
                Near(lip.Y,1.235f) && Near(pad.Y,1.29132f),"measured rolled fender supports a parked two-handed climb");
            Test(Reach(Fender(1.32f,0)) && !Reach(Fender(1.321f,0)),"upper truck lip is finite");
            Test(!Ledge.TryLanding(measured,default,facing,true,out _) &&
                !Ledge.TryLanding(measured,default,facing,false,out _,out _,false,ExitSolver.CrouchHeight) &&
                !Ledge.TryLanding(measured,default,facing,false,out _,out _,true),
                "no extended reach with an occupied hand, crouched or hanging");
            var wall=Fender();
            wall.Present=false;
            wall.FloorAt=measured.FloorAt;
            Test(!Reach(wall),"same slope without a confirmed truck is a wall");
            var side=Fender();
            side.Origin=side.Origin with {X=1.07f};
            side.FloorAt=measured.FloorAt;
            Test(!Reach(side),"a side ledge cannot use one palm and a different floor");
            var roof=Fender();
            roof.Clear=p=>p.Y<.63f || p.Z>.01f;
            Test(!Reach(roof),"truck mantle checks the entire overhead sweep");
            var rolling=Fender();
            rolling.Velocity=new Vec(.13f,0,0);
            Test(!Reach(rolling),"no extended mantle on a rolling vehicle");
            foreach (int hz in new[]{30,60,120})
            foreach (int interrupted in new[]{0,1,2,3})
            {
                var d=Fender();
                var motor=new FootMotor();
                motor.Start(2,default,0);
                bool seen=false,back=false;
                for(int i=0;i<hz+4;i++)
                {
                    if(i==hz/4)
                    {
                        if(interrupted==1) d.Velocity=new Vec(1,0,0);
                        if(interrupted==2) d.Truck=new Truck(T1.NetworkId,T1.Generation+1);
                        if(interrupted==3) d.Origin=d.Origin with {X=.07f};
                    }
                    motor.Step(1f/hz,new WalkAxes(0,i==0 ? 1 : 0,0,false,i==0),false,d,d,0);
                    seen|=motor.Traversal.Phase==TraversalPhase.Mantle;
                    back|=motor.Traversal.Reason=="Retreat";
                }
                Test(seen && motor.Grounded && back==(interrupted!=0) && (interrupted==0 ?
                    motor.Pose.Support.Truck==T1 && FootMath.DistanceSquared(pad,d.Feet)<.001f :
                    motor.Pose.Support==default && FootMath.DistanceSquared(d.Feet,default)<.001f),
                    $"fender continuity {hz} Hz, disruption {interrupted}");
            }
        }

        private static void RidePose(int hz)
        {
            var motor=new FootMotor();
            var deck=new MovingDeck();
            var at=new Vec(.55f,0,.75f);
            motor.Start(1,at,73);
            deck.SetBody(true,at);
            int releases=0;
            motor.Released=_=>releases++;
            float dt=1f/hz;
            Pose Step(WalkAxes input=default) => motor.Step(dt,input,false,deck,deck,73);
            Test(Step().Support==deck.Anchor(at),"standing on a tracked roof stores truck-local metres");
            for (int i=1;i<=hz*2;i++)
            {
                float t=i*dt;
                deck.Origin=new Vec(2*MathF.Sin(t*3),.13f*MathF.Sin(t*8),t<1 ? 3*t : 3*(2-t));
                deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(1.6f*t,.1f*MathF.Sin(t*5),.16f*MathF.Sin(t*2));
                motor.Follow(deck,deck,true);
                var after=deck.Feet;
                var pose=Step();
                Test(FootMath.DistanceSquared(deck.World(at),pose.Position)<.000001f &&
                    FootMath.DistanceSquared(after,pose.Position)<.000001f && pose.Yaw==73 &&
                    pose.SpeedMps<.001f && pose.Support.Truck==T1 && motor.Grounded,
                    "bend, pitch, reversing and braking move the deck once without rotating aim or adding footsteps");
            }
            Test(motor.Toggle(deck,deck),"crouch on the moving panel");
            deck.Room=(_,height)=>height<1.5f;
            for (int i=0;i<hz/4;i++)
            {
                deck.Origin=deck.Origin with {X=deck.Origin.X+.01f};
                var pose=Step(new WalkAxes(0,1,0));
                Test(pose.Crouched && pose.Support.Truck==T1 && Near(pose.SpeedMps,1.25f),
                    "crouched stride is relative to a moving support");
            }
            Test(!motor.Toggle(deck,deck) && motor.Pose.Crouched && motor.Pose.Support.Truck==T1,
                "blocked headroom preserves the contact and stance");
            deck.Room=(_,_)=>true;
            Test(motor.Toggle(deck,deck),"unblocked rise on deck");
            for (int i=0;i<hz/3;i++) Step();
            Test(!motor.Pose.Crouched && motor.Pose.Support.Truck==T1 && releases==0,
                "supported rise retains contact");
            var last=deck.Feet;
            deck.Origin=deck.Origin with {X=deck.Origin.X+.35f};
            deck.Clear=p=>p.X<=last.X+.1f;
            motor.Follow(deck,deck,true);
            Test(releases==1 && motor.Pose.Support==default && !motor.Grounded && deck.Feet==last,
                "a solid obstruction detaches instead of moving through rock");
            motor.Follow(deck,deck,true);
            Test(releases==1,"no duplicate support release");
        }

        private static void RideLeap(int hz,bool water)
        {
            var deck=new MovingDeck { Water=water, Velocity=new Vec(2.4f,.4f,0) };
            float dt=1f/hz;
            var motor=new FootMotor();
            deck.SetBody(true,default);
            motor.Start(1,default,0);
            var releases=new System.Collections.Generic.List<SupportReleased>();
            motor.Released=releases.Add;
            Pose Step(WalkAxes input=default) => motor.Step(dt,input,true,deck,deck);
            Step();
            Step(new WalkAxes(0,0,0,false,true));
            deck.Present=false;
            for (int i=1;i<hz/10;i++) Step();
            Test(releases.Count==1 && releases[0].Jumped && releases[0].Velocity==deck.Velocity &&
                motor.Pose.Position.X is >.18f and <.25f && Near(motor.Pose.Position.Y,.51f),
                "one launch inherits the actual point velocity including heave");
            for (int i=0;i<hz*2;i++) Step();
            Test(releases.Count==1 && motor.Pose.Support==default && motor.Pose.Carrying &&
                (water ? !motor.Grounded && motor.Pose.Water==WaterMotion.Swimming && Near(motor.Pose.Position.Y,-2.8f) :
                    motor.Grounded && Near(motor.Pose.Position.Y,deck.Road)),
                "swept landing on known lower terrain or deep water after leaving the roof");
            deck.Water=false;
            deck.Present=true;
            var at=new Vec(1,0,0);
            deck.SetBody(true,at);
            motor.Start(1,at,0);
            Step();
            for (int i=0;i<hz;i++) Step(new WalkAxes(1,0,0));
            Test(releases.Count==2 && !releases[1].Jumped && motor.Grounded &&
                motor.Pose.Support==default && Near(motor.Pose.Position.Y,deck.Road),
                "walking over the edge dismounts over a verified lower road");
        }

        private static void RideObserver()
        {
            var remote=new RemoteMotion();
            var deck=new MovingDeck();
            var local=new Vec(.50f,0,.1f);
            var pose=new Pose(2,local,47,0,false){Support=deck.Anchor(local)};
            remote.Start(pose);
            Test(remote.Accept(pose,10,deck),"first supported sample");
            deck.Origin=new Vec(3,.18f,-4);
            deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(1.3f,.15f,0);
            Test(remote.Sample(58).Position==deck.World(local) && remote.Sample(58).Yaw==47,
                "between samples the rider follows current truck transform and preserves aim");
            Test(remote.Accept(pose,110,deck) && remote.Travel==default && !remote.Airborne(131),
                "truck-only travel causes no peer stride or jump");
            var next=local with {X=.70f};
            remote.Accept(pose with {Support=deck.Anchor(next),SpeedMps=2},210,deck);
            deck.Origin=new Vec(4,.20f,-6);
            var halfway=remote.Sample(260);
            Test(Near(halfway.Support.LocalPoint.X,.60f) &&
                FootMath.DistanceSquared(halfway.Position,deck.World(local with {X=.6f}))<.00001f,
                "late peer interpolates a stride once in local space");
            deck.Origin=new Vec(2,.20f,-9);
            Test(remote.Sample(620).Position==deck.World(next) && remote.Sample(620).SpeedMps==0,
                "missing poses stop the stride without abandoning the support");
            deck.Truck=T1 with {Generation=2};
            Test(remote.Sample(630).Support==default,"replacement truck cannot inherit a stale remote anchor");
        }

        private static void RideBus()
        {
            var bus=new Bus();
            var deck=new MovingDeck {Present=false,Road=0};
            using var walker=new WalkerModule(deck);
            walker.Bind(bus);
            bus.Emit(View);
            bus.Emit(new CrewState(2,Mode.Walking,T2,T2,-1,default));
            bus.Tick();
            deck.Present=true;
            bus.Tick();
            deck.Origin=new Vec(.2f,0,0);
            deck.Velocity=new Vec(10,0,0);
            walker.FixedSupport();
            var shift=bus.Last<SupportMotion>();
            Test(shift.Player==2 && shift.Contact.Truck==T1 && shift.World==deck.Origin &&
                shift.Velocity==deck.Velocity && shift.Delta==deck.Origin,"support event carries measured anchor motion");
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.Position==deck.Origin && bus.Count<Intent>()==0 &&
                bus.Count<SupportReleased>()==0,"no extra seat or launch on a duplicate render pass");
            bus.Emit(new TruckLost(T1));
            Test(bus.Count<SupportReleased>()==1 && !bus.Last<SupportReleased>().Jumped && !walker.Grounded,
                "lost truck releases the contact immediately on the owning client");
        }

        private static void HangTests()
        {
            foreach (var hz in new[]{30,60,120})
            foreach (bool hook in new[]{true,false})
            {
                var motor=new FootMotor();
                var scene=new Scene();
                // A lip blocks descent over a supporting surface. The player
                // can sidestep, back off, or use one new press to hop clear.
                void Start()
                {
                    var start=new Vec(0,.255f,0);
                    scene.Clear=p=>p.Y>=.25f || p.Z<-.35f || MathF.Abs(p.X)>.6f;
                    scene.SetBody(true,start);
                    motor.Start(2,start,0);
                }
                Pose Move(WalkAxes axes=default) => motor.Step(1f/hz,axes,hook,scene,scene);
                Start();
                for(int i=0;i<hz*30;i++) Move();
                Test(motor.Traversal.Phase==TraversalPhase.Hanging && scene.Feet.Y is >=.25f and <.26f &&
                    motor.Pose.Carrying==hook && scene.Starts==1,"30 second hang preserves the body and hook");
                for(int i=0;i<hz/4;i++) Move(new WalkAxes(1,0,0));
                Test(motor.Traversal.Phase==TraversalPhase.Hanging && scene.Feet.X>.12f,
                    "sideways control along the lip");
                for(int i=0;i<hz;i++) Move(new WalkAxes(0,-1,0));
                Test(motor.Grounded && scene.Feet.Z<-.45f && Near(scene.Feet.Y,0),"back off and drop onto verified ground");
                Start();
                for(int i=0;i<hz;i++) Move();
                float high=scene.Feet.Y;
                for(int i=0;i<hz*3;i++) high=MathF.Max(high,Move(new WalkAxes(0,0,0,false,i%3==0)).Position.Y);
                Test(high is >.37f and <.8f && motor.Traversal.Phase==TraversalPhase.Hanging,
                    "one deliberate hop and no repeated vertical boost on a lip");
                scene.Clear=_=>true;
                for(int i=0;i<hz;i++) Move();
                Test(motor.Grounded && scene.Feet.Y==0,"resume gravity after removing the obstruction");

                Start();
                for(int i=0;i<hz;i++) Move();
                scene.FloorAt=p=>new Floor(p.Z>=.48f ? .86f : 0,1);
                scene.Clear=p=>p.Y>=.25f && (p.Z<=.18f || p.Y>=.85f);
                string diagnostic=$"{hz} Hz held={hook} feet={scene.Feet} phase={motor.Traversal.Phase} " +
                    $"pad={Ledge.TryPad(scene,scene.Feet,new Vec(0,0,1),hook,out _,out _,true)} " +
                    $"route={Ledge.TryLanding(scene,scene.Feet,new Vec(0,0,1),hook,out _,out _,true)}";
                Move(new WalkAxes(0,1,0,false,true));
                Test(motor.Traversal.Phase==TraversalPhase.Mantle,"fresh forward jump from hang braces on a real shelf "+diagnostic);
                for(int i=0;i<hz;i++) Move();
                Test(motor.Grounded && Near(scene.Feet.Y,.86f) && scene.Feet.Z>.6f,
                    "mantle out of a hang using the same support and hand limits");

                scene.Clear=_=>true;
                // A seam misses the central ray. Opposed sole contacts
                // must agree on a shallow dry surface, not a single point.
                scene.FloorAt=p=>MathF.Abs(p.X)<.02f && MathF.Abs(p.Z)<.02f ? null : new Floor(0,1);
                scene.SetBody(true,default);
                motor.Start(2,default,0);
                Move();
                Test(motor.Grounded && scene.Feet==default,"two-sided support across a seam");
                scene.FloorAt=p=>p.X>.04f ? new Floor(0,1) : null;
                Move();
                Test(!motor.Grounded && motor.Traversal.Phase==TraversalPhase.Waiting,
                    "one isolated ray is not a floor");
                scene.FloorAt=_=>new Floor(0,1);
                scene.Clear=p=>p.X>.10f;
                Test(FootMotor.TrySupport(scene,default,default,out var safe) && safe.X>.1f && safe.X<=.22f,
                    "shallow penetration resolves to a neighbouring clear pad");
                scene.Clear=p=>p.X<.25f || p.X>.55f;
                var air=new Vec(0,.8f,0);
                Test(!FootMotor.TrySupport(scene,air,new Vec(1,0,0),out _),"never recover through a wall");
                scene.Clear=_=>true;
                Test(FootMotor.TrySupport(scene,air,new Vec(1,0,0),out var prior) && prior==new Vec(1,0,0),
                    "last verified pad remains a local fallback");
            }
        }

        private static void MantleTests()
        {
            // Same usable ray window as UnityFootPort. A top above the normal
            // walking ray needs the higher deliberate reach sample.
            Scene Step(float rise,float depth=4,float width=4,float water=0,float slope=1)
            {
                var s=new Scene();
                s.FloorAt=p=>
                {
                    bool top=p.Z>=.48f && p.Z<=.48f+depth && MathF.Abs(p.X)<width/2;
                    float y=top ? rise : 0;
                    if (p.Y+.48f<y || p.Y-1.46f>y) return null;
                    return new Floor(y,top ? slope : 1,top ? water : 0);
                };
                s.Clear=p=>p.Z<=.18f || p.Y>=rise-.03f;
                s.SetBody(true,default);
                return s;
            }
            bool Valid(Scene scene,bool carry=false) => Ledge.TryLanding(scene,default,new Vec(0,0,1),carry,out _);
            Test(!Valid(Step(.32f)) && Valid(Step(.33f)) && Valid(Step(1.10f)) && !Valid(Step(1.11f)),
                "finite step between ordinary walking and a tall wall");
            Test(Valid(Step(.74f),true) && !Valid(Step(.75f),true),"a hook leaves one hand to brace");
            Test(!Valid(Step(.9f,width:.32f)) && !Valid(Step(.9f,depth:.46f)),"both boots fit the landing");
            Test(!Valid(Step(.85f,water:.43f)) && !Valid(Step(.8f,slope:.70f)),"steep or submerged landing");
            var roof=Step(1);
            roof.Clear=p=>p.Y<.77f || p.Z>.24f;
            Test(!Valid(roof),"head clearance throughout lift");
            roof.Clear=p=>p.Z<.38f || p.Z>.43f;
            Test(!Valid(roof),"narrow overhang across the path despite a clear endpoint");
            var gap=Step(.9f);
            var prior=gap.FloorAt;
            gap.FloorAt=p=>p.Z>.25f && p.Z<.45f ? null : prior(p);
            Test(!Valid(gap),"no reaching over missing ground");

            foreach (int hz in new[]{30,60,120})
            {
                foreach (bool carry in new[]{false,true})
                {
                    float height=carry ? .68f : 1.04f;
                    var scene=Step(height);
                    var motor=new FootMotor();
                    motor.Start(2,default,0);
                    var observer=new RemoteMotion();
                    observer.Start(motor.Pose);
                    int peerChecks=0;
                    var visible=new Surface{FloorAt=scene.FloorAt,Clear=_=>{peerChecks++;return true;}};
                    observer.Accept(motor.Pose,0,visible);
                    bool observed=false;
                    bool seen=false,continuous=true;
                    float progress=0;
                    for (int i=0;i<hz+4;i++)
                    {
                        var previous=scene.Feet;
                        var axes=new WalkAxes(0,i==0 ? 1 : 0,0,false,true);
                        var p=motor.Step(1f/hz,axes,carry,scene,scene,i==0 ? 0 : 90);
                        int time=(i+1)*1000/hz;
                        if (time%100==0) observer.Accept(p,time,visible);
                        var held=observer.Brace(observer.Sample(time).Position,time);
                        observed|=held.Mantle>.47f && held.Lip is Vec rim && Near(rim.Z,.49f) &&
                            Near(rim.Y,height) && Near(held.Heading,0);
                        continuous &= p.Position==scene.Feet && p.Carrying==carry &&
                            FootMath.DistanceSquared(previous,scene.Feet)<.036f;
                        if (motor.Traversal.Phase==TraversalPhase.Mantle)
                        {
                            seen=true;
                            continuous &= !motor.Grounded && motor.Traversal.Progress>=progress &&
                                motor.Traversal.Climb==1 && motor.Traversal.LastSafeFeet==default &&
                                motor.Brace.Mantle==motor.Traversal.Progress && Near(motor.Brace.Height,height) &&
                                motor.Brace.Lip is Vec lip && Near(lip.Y,height) && Near(lip.Z,.49f) &&
                                Near(motor.Brace.Heading,0) && (i==0 || p.Yaw==90);
                            progress=motor.Traversal.Progress;
                        }
                    }
                    Test(continuous && seen && progress>.92f && motor.Grounded && scene.Starts==1 &&
                        Near(scene.Feet.Y,height) && Near(scene.Feet.Z,.81f),
                        $"continuous supported lift, {hz} Hz, carry={carry}, {scene.Feet}");
                    Test(observed && peerChecks==1 && observer.Brace(scene.Feet,2000)==default,
                        $"remote bracing uses the observed lift and a single pad check, {hz} Hz, carry={carry}, checks={peerChecks}");
                    scene.Clear=_=>true;
                    for (int i=0;i<hz;i++) motor.Step(1f/hz,new WalkAxes(0,-1,0),carry,scene,scene);
                    Test(motor.Grounded && scene.Feet.Z<0 && Near(scene.Feet.Y,0),"land safely after walking down");
                }
                foreach (string interruption in new[]{"Hook","Unload","Block","Back"})
                {
                    var scene=Step(1.02f);
                    var motor=new FootMotor();
                    motor.Start(2,default,0);
                    motor.Step(1f/hz,new WalkAxes(0,1,0,false,true),false,scene,scene);
                    for(int i=0;i<hz/4;i++) motor.Step(1f/hz,default,false,scene,scene);
                    Test(motor.Traversal.Phase==TraversalPhase.Mantle && scene.Feet.Y>.38f,"lift began");
                    if (interruption=="Unload") scene.FloorAt=p=>p.Z<.48f ? new Floor(0,1) : null;
                    if (interruption=="Block") scene.Clear=p=>p.Z<.18f || p.Z>.38f;
                    for (int i=0;i<hz;i++)
                        motor.Step(1f/hz,new WalkAxes(0,interruption=="Back" && i==0 ? -1 : 0,0),
                            interruption=="Hook",scene,scene);
                    Test(motor.Grounded && scene.Starts==1 && Near(scene.Feet.Y,0) && Near(scene.Feet.Z,0),
                        $"reverse interrupted lift, {interruption}, {hz} Hz");
                }
                var high=Step(1.4f);
                var fall=new FootMotor();
                fall.Start(2,default,0);
                bool mantle=false;
                for(int i=0;i<hz*3;i++)
                {
                    fall.Step(1f/hz,new WalkAxes(0,1,0,true,i%3==0),false,high,high);
                    mantle |= fall.Traversal.Phase==TraversalPhase.Mantle;
                }
                Test(!mantle && high.Feet.Z<=.18f,"no wall ascent by repeated forward jumps");
                // Jump beside a real, reachable shelf. Vary when the player
                // begins moving in flight and where in the 10 Hz pose stream
                // takeoff lands. A late forward input must not imply a lift.
                bool falseBrace=false,landed=true;
                foreach (float rise in new[]{.35f,.52f,.68f,.74f,.8f,.86f,.96f})
                for (int delay=1;delay<=hz/2;delay++)
                for (int shift=0;shift<hz/10;shift++)
                {
                    var scene=Step(rise);
                    var motor=new FootMotor();
                    motor.Start(2,default,0);
                    var remote=new RemoteMotion();
                    remote.Start(motor.Pose);
                    for (int i=0;i<hz;i++)
                    {
                        int time=i*1000/hz;
                        var local=motor.Step(1f/hz,new WalkAxes(0,i>=delay ? 1 : 0,0,true,i==0),false,scene,scene);
                        if ((i+shift)%(hz/10)==0) remote.Accept(local,time,scene);
                        if (remote.Brace(remote.Sample(time).Position,time).Mantle>0)
                        {
                            if (!falseBrace) Console.WriteLine($"Unexpected brace at {hz} Hz rise={rise} delay={delay} shift={shift} t={time} {local}");
                            falseBrace=true;
                        }
                    }
                    landed &= motor.Grounded && scene.Starts==1;
                }
                Test(!falseBrace,$"ordinary jumps near a ledge never request a remote brace at {hz} Hz");
                Test(landed,$"late forward input always lands on one of the two verified surfaces at {hz} Hz");
            }
            var bank=new Scene {FloorAt=p=>new Floor(p.Z,.7071f)};
            var peer=new RemoteMotion();
            peer.Start(new Pose(1,default,0,0,false));
            Test(peer.Accept(new Pose(1,new Vec(0,1.14f,1),0,1,false),250,bank) &&
                peer.Climb>.5f && !peer.Airborne(250),"peer braces on a steep bank instead of floating");
        }

        private static void SurfaceLossTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var walker=new WalkerModule(world);
            walker.Bind(bus);
            bus.Emit(View with { Truck=T2,Driver=2 });
            bus.Emit(Riding with { Mode=Mode.Walking, Seat=-1, Position=default });
            bus.Tick();
            var parked=world.Feet;
            world.Axes=new WalkAxes(0,1,0,true,true);
            foreach(string reason in new[]{"MissingFloor","Water","Slope","Height"})
            {
                world.FloorAt=_=>reason switch {
                    "Water" => new Floor(0,1,1),
                    "Slope" => new Floor(0,.1f),
                    "Height" => new Floor(3,1),
                    _ => null
                };
                for(int i=0;i<48;i++) bus.Tick(50);
                Test(walker.Traversal.Phase==TraversalPhase.Waiting && walker.Traversal.Reason==reason &&
                    world.Active && world.Feet==parked && bus.Count<Intent>()==0,
                    $"hold position without a forced return during {reason}");
            }
            world.FloorAt=p=>p.Z<0 ? new Floor(0,1) : null;
            world.Axes=new WalkAxes(0,-1,0);
            bus.Tick(50);
            Test(walker.Grounded && world.Feet.Z<0 && world.Starts==1,"retreat onto verified footing");
            world.FloorAt=_=>null;
            bus.Tick(50);
            bus.Emit(new Input(ActionKind.ReturnHome,true));
            Test(bus.Count<Intent>()==1 && bus.Last<Intent>()==new Intent(ActionKind.ReturnHome,T2),
                "manual recovery remains available while waiting");
        }

        private static void TrailTests()
        {
            BankProfile();
            CompoundBank();
            // The field capture stopped on a 27 degree face while a ray just
            // 15 cm uphill met a 48.4 degree bank 13 cm higher.
            var lower=new Floor(0,.8908f);
            var join=new Surface { FloorAt=p=>p.Z<=.06f ? new Floor(p.Z*.51f,.8908f) :
                new Floor(.0306f+(p.Z-.06f)*1.11f,.6633f) };
            Test(Trail.Shoulder(join,default,lower,0,1,out var upper) &&
                MathF.Abs(upper.Height-.13f)<.002f && !ExitSolver.Walkable(upper),
                "start the bank contact at the lower hemisphere");
            Test(!Trail.Shoulder(join,default,lower,0,-1,out _) &&
                Trail.Neighbour(join,default,lower,out _),"stationary support does not require an active key");
            var continuous=join.FloorAt;
            foreach (string invalid in new[]{"Rise","Steep","Water","Hole"})
            {
                join.FloorAt=p=>p.Z<.07f ? lower : invalid switch {
                    "Rise"=>new Floor(.31f,.66f), "Steep"=>new Floor(.13f,.52f),
                    "Water"=>new Floor(.13f,.66f,.60f), _=>MathF.Abs(p.X)>.14f ? null : continuous(p)
                };
                Test(!Trail.Shoulder(join,default,lower,0,1,out _),$"reject seam at {invalid}");
            }
            foreach(int fps in new[]{30,60,120})
            {
                foreach(float degrees in new[]{35,42,45,50,52,55,65,90})
                {
                    float a=degrees*MathF.PI/180;
                    float grade=degrees==90 ? 10 : MathF.Tan(a);
                    var scene=new Scene {FloorAt=p=>new Floor(MathF.Max(0,p.Z)*grade,p.Z>0 ? MathF.Cos(a) : 1)};
                    var motor=new FootMotor();
                    scene.SetBody(true,default);
                    motor.Start(2,default,0);
                    for (int i=0;i<fps;i++)
                        motor.Step(1f/fps,new WalkAxes(0,1,0,true),false,scene,scene);
                    var top=motor.Pose.Position;
                    if (degrees>52)
                    {
                        Test(top==default && motor.Grounded,$"block {degrees} degree bank at {fps} Hz");
                        for (int i=0;i<fps*3;i++)
                            motor.Step(1f/fps,new WalkAxes(0,1,0,true,i%3==0),false,scene,scene);
                        Test(motor.Pose.Position.Z==0,"no repeated jumps up a cliff");
                        continue;
                    }
                    Test(top.Z>1 && Near(top.Y,top.Z*grade) && motor.Grounded,"traverse a supported bank");
                    if (degrees>42)
                        Test(top.Z<1.21f && motor.Traversal.Phase==TraversalPhase.Scramble &&
                            !ExitSolver.Walkable(new Floor(0,MathF.Cos(a))),"scramble only after exit");
                    for(int i=0;i<fps*2 && motor.Pose.Position.Z>0;i++)
                        motor.Step(1f/fps,new WalkAxes(0,-1,0,true),false,scene,scene);
                    Test(motor.Grounded && motor.Pose.Position.Z<=0 && Near(motor.Pose.Position.Y,0),
                        $"supported descent {degrees}° {fps}Hz from {top} to {motor.Pose.Position}, {motor.Traversal}");
                }
                var walker=new FootMotor();
                var world=new Scene {FloorAt=p=>p.Z>0 ? new Floor(p.Z,.7071f) : new Floor(0,1)};
                world.SetBody(true,default);
                walker.Start(2,default,0);
                for (int i=0;i<fps;i++) walker.Step(1f/fps,new WalkAxes(0,1,0,true),true,world,world);
                Test(Near(walker.Pose.Position.Z,.9f) && walker.Pose.Carrying,"one free hand on the bank");
                world.FloorAt=p=>new Floor(0,1);
                world.SetBody(true,default);
                walker.Start(2,default,0);
                world.FloorAt=p=>p.Z>0 ? null : new Floor(0,1);
                for (int i=0;i<fps*2;i++) walker.Step(1f/fps,new WalkAxes(0,1,0,true,true),false,world,world);
                Test(walker.Grounded && world.Feet==default && walker.Pose.Position==default,
                    "jump toward an unloaded tile returns to verified takeoff");
            }
        }

        private static void CompoundBank()
        {
            // The lower normal and the sample at +15 cm are from a real
            // 43.52° to 46.42° seam. The direction was oblique to both faces.
            static Floor Sample(float z) => z<.063f
                ? new Floor(.697f*z,.7251869f)
                : new Floor(.043911f+.853f*(z-.063f),.6894026f);
            var terrain=new Scene { FloorAt=p=>Sample(p.Z) };
            var under=Sample(.02f);
            var p=new Vec(0,under.Height,.02f);
            Test(MathF.Abs(Sample(.15f).Height-.118f)<.001f && Trail.Bank(terrain,p,under) &&
                Trail.SteeperBank(terrain,p,under,out var high) && high.NormalY==.6894026f,
                "neighbour contact on two verified steep faces");
            Test(!Trail.SteeperBank(terrain,p with {Y=p.Y+.05f},under,out _) &&
                !Trail.SteeperBank(terrain,p,under with { WaterDepth=.7f },out _),
                "no slope credit off the surface or in deep water");

            // A sphere tangent to the upper plane needs another few mm of
            // clearance during a short portion of this stride.
            float Need(float z)=>ExitSolver.Radius/.6894026f+.043911f+.853f*(z-.063f)-Sample(z).Height;
            float Height(float normal)=>ExitSolver.Radius/normal+.012f;
            Test(Height(under.NormalY)<Need(p.Z) && Height(.6894026f)>Need(p.Z),
                "reproduce the measured contact before the higher ray");
            terrain.Clear=feet=>
            {
                var center=Sample(feet.Z);
                return Height(center.NormalY)>=Need(feet.Z) ||
                    Trail.SteeperBank(terrain,feet,center,out var next) && Height(next.NormalY)>=Need(feet.Z);
            };
            foreach (int hz in new[]{30,60,120})
            foreach (bool holding in new[]{false,true})
            {
                var walker=new FootMotor();
                terrain.SetBody(true,default);
                walker.Start(2,default,0);
                for (int i=0;i<hz/2;i++) walker.Step(1f/hz,new WalkAxes(0,1,0),holding,terrain,terrain);
                Test(walker.Pose.Position.Z>.40f && walker.Grounded,"two-bank ascent with a verified footprint");
                for (int i=0;i<hz/2;i++) walker.Step(1f/hz,new WalkAxes(0,-1,0),holding,terrain,terrain);
                Test(walker.Pose.Position.Z<0 && walker.Grounded,"two-bank descent through the same contact");
            }
            foreach (var rejected in new Floor?[]{null,new Floor(.132f,.58f),new Floor(.132f,.68f,.62f),
                new Floor(.45f,.69f),new Floor(.132f,.74f)})
            {
                terrain.FloorAt=q=>q.Z<.063f ? Sample(q.Z) : rejected;
                Test(!Trail.SteeperBank(terrain,p,under,out _),"no unsupported high contact");
            }
        }

        // Heights and normals sampled relative to the bank toe, from the
        // paired climb and descent. These are terrain samples, not poses.
        // Replay through the normal motor at three update rates, with and
        // without a hook. Unity capsule contact is still a field check.
        private static void BankProfile()
        {
            static Floor Height(float z)
            {
                float up(float angle) => MathF.Cos(angle*MathF.PI/180);
                if (z<.35f) return new Floor(.314f*Math.Clamp(z,0,.35f),up(27.03f));
                if (z<1.045f) return new Floor(.11f+1.10f*(z-.35f),up(48.45f));
                return new Floor(.8745f+.65f*Math.Clamp(z-1.045f,0,.20f),up(35.51f));
            }
            foreach (int fps in new[]{30,60,120})
            foreach (bool loaded in new[]{false,true})
            {
                var bank=new Scene {FloorAt=p=>Height(p.Z)};
                bank.SetBody(true,default);
                var walker=new FootMotor();
                walker.Start(2,default,0);
                bool uphill=false,downhill=false,supported=true;
                void Walk(int sign)
                {
                    for (int f=0;f<fps*2;f++)
                    {
                        var pose=walker.Step(1f/fps,new WalkAxes(0,sign,0),loaded,bank,bank);
                        supported&=walker.Grounded && pose.Carrying==loaded &&
                            MathF.Abs(pose.Position.Y-Height(pose.Position.Z).Height)<.001f;
                        if (walker.Traversal.Phase==TraversalPhase.Scramble)
                        {
                            if (sign>0) uphill|=Near(pose.SpeedMps,loaded ? .9f : 1.2f);
                            else downhill|=Near(pose.SpeedMps,loaded ? 1.2f : 1.6f);
                        }
                        if (sign>0 ? pose.Position.Z>=1.12f : pose.Position.Z<=0) break;
                    }
                }
                Walk(1);
                Test(uphill && supported && walker.Pose.Position.Y>.90f,
                    $"48.45 degree field ascent at {fps} Hz, carrying {loaded}");
                Walk(-1);
                Test(downhill && supported && walker.Pose.Position.Z<=0,
                    $"field descent and return at {fps} Hz, carrying {loaded}");
            }
        }

        private static void PinnedJumpTests()
        {
            // Reproduce the long walk's final jump in takeoff-local coordinates.
            // The toe meets a lip after .688 m of travel. The centre ray still
            // sees ground .257 m below the pinned, descending capsule.
            void Replay(int hz,bool carrying,string fault="")
            {
                bool far=fault=="far";
                float stop=far ? 5.4f*.5785f : .688f;
                bool Clear(Vec p) => p.Z<=stop+.001f && (p.Z<stop-.03f || p.Y>=.227f);
                var scene=new Scene
                {
                    FloorAt=p=>new Floor(p.Z>.6f ? -.02895f : 0,1),
                    Clear=Clear
                };
                scene.SetBody(true,default);
                var motor=new FootMotor();
                motor.Start(1,default,0);
                var axes=new WalkAxes(0,1,0,far,true);
                void Advance(float seconds)
                {
                    while (seconds>.00001f)
                    {
                        float dt=MathF.Min(seconds,1f/hz);
                        motor.Step(dt,axes,carrying,scene,scene);
                        seconds-=dt;
                    }
                }
                Advance(.32f);
                Advance(.2585f);
                var edge=scene.Feet;
                Advance(.49f);
                Test(Near(edge.Z,stop) && Near(edge.Y,.227675f) && scene.Feet==edge &&
                    motor.Traversal.Phase==TraversalPhase.Airborne && motor.Traversal.Reason=="Clearance",
                    $"hold the pinned descent before the deadline, {hz} Hz {fault}");
                switch (fault)
                {
                    case "missing": scene.FloorAt=p=>p.Z<.05f ? null : new Floor(-.02895f,1); break;
                    case "changed": scene.FloorAt=p=>new Floor(p.Z<.05f ? .2f : -.02895f,1); break;
                    case "water": scene.FloorAt=p=>new Floor(-.02895f,1,p.Z<.05f ? .8f : 0); break;
                    case "occupied": scene.Clear=p=>p.Z>.05f && Clear(p); break;
                    case "wall": scene.Clear=p=>MathF.Abs(p.Z-.35f)>.05f && Clear(p); break;
                    case "stuck": scene.Stuck=true; break;
                }
                Advance(.01f);
                if (fault!="")
                {
                    Test(scene.Feet==edge && scene.Starts==1 && motor.Traversal.Phase==TraversalPhase.Hanging &&
                        motor.Pose.Position==scene.Feet && motor.Pose.Carrying==carrying,
                        $"unsafe jump retreat refused without recall: {fault}");
                    return;
                }
                Test(motor.Traversal.Phase==TraversalPhase.Waiting &&
                    motor.Traversal.Reason=="Clearance" && !motor.Grounded &&
                    scene.Feet==default && scene.Starts==1 && motor.Pose.Position==scene.Feet &&
                    motor.Travel==default && motor.Pose.SpeedMps==0 && motor.Pose.Carrying==carrying,
                    $"return to takeoff with the same controller, {hz} Hz carry={carrying}");
                axes=new WalkAxes(0,-1,0,false,true);
                Advance(.1f);
                Test(motor.Grounded && scene.Feet.Z<-.2f,"back away without another jump from held input");
            }
            foreach (int hz in new[]{30,60,120})
                foreach (bool carry in new[]{false,true}) Replay(hz,carry);
            foreach (string fault in new[]{"missing","changed","water","occupied","wall","stuck","far"})
                Replay(60,false,fault);
        }

        private static void JumpTests()
        {
            PinnedJumpTests();
            var flat=new FlatGround();
            var high=new Vec(-317,640,411);
            flat.TryFloor(high,out _);
            var sample=new FootMotor();
            sample.Start(1,high,0);
            for (int i=0;i<80;i++) sample.Step(.016f,new WalkAxes(0,0,0,false,true),false,flat,null);
            Test(sample.Grounded && sample.Pose.Position==high,"land on elevated synthetic plane");
            var stuck=new Scene();
            stuck.SetBody(true,default);
            sample.Start(1,default,0);
            sample.Step(.1f,new WalkAxes(0,0,0,false,true),false,stuck,stuck);
            stuck.Stuck=true;
            for (int i=0;i<18;i++) sample.Step(.1f,default,false,stuck,stuck);
            Test(sample.Traversal.Phase==TraversalPhase.Hanging && sample.Pose.Position==stuck.Feet,
                "a controller with no descent cannot accumulate velocity or falsify a landing");
            stuck.Stuck=false;
            for (int i=0;i<25;i++) sample.Step(.02f,default,false,stuck,stuck);
            Test(sample.Grounded && Near(stuck.Feet.Y,0),"a released body starts a bounded fall and lands");
            foreach (int fps in new[]{30,60,120})
            {
                var ground=new Surface();
                var motor=new FootMotor();
                Pose Tick(bool press=true,float z=1,float x=0) =>
                    motor.Step(1f/fps,new WalkAxes(x,z,-30,true,press),false,ground,null,-30);
                motor.Start(2,default,-30);
                float peak=0;
                int jumps=0;
                for (int i=0;i<fps*2;i++)
                {
                    bool was=motor.Grounded;
                    var pose=Tick();
                    if (was && !motor.Grounded) jumps++;
                    peak=MathF.Max(peak,pose.Position.Y);
                }
                Test(jumps==1 && motor.Grounded && Near(motor.Pose.Position.Y,0),$"{fps} Hz no auto-hop");
                Test(MathF.Abs(peak-.871f)<.004f && Near(motor.Pose.Position.X,-5.4f),$"{fps} Hz flight and distance");
                Tick(false);
                Tick();
                var before=motor.Pose;
                Test(!motor.Grounded && Tick(false,-1).Position.Z>before.Position.Z,"limited mid-air reversal");

                motor.Start(2,default,0);
                ground.Clear=p=>p.Y<=.26f;
                peak=0;
                for (int i=0;i<fps;i++) peak=MathF.Max(peak,Tick().Position.Y);
                Test(peak>.15f && peak<=.26f && motor.Grounded && motor.Pose.Position.Z>4.5f,"low roof");
                ground.Clear=p=>p.Z<.3f;
                motor.Start(2,default,0);
                for (int i=0;i<fps;i++) Tick();
                Test(motor.Pose.Position.Z<.3f && motor.Pose.Position.X < -2 && motor.Grounded,"jump slides at wall");

                ground.Clear=_=>true;
                ground.FloorAt=p=>p.Z>.1f && p.Z<2.4f ? null : new Floor((p.Z-2.4f)*.15f, .98f);
                motor.Start(2,new Vec(0,-.36f,0),0);
                for (int i=0;i<fps;i++) Tick();
                var feet=motor.Pose.Position;
                Test(motor.Grounded && feet.Z>4.5f && Near(feet.Y,(feet.Z-2.4f)*.15f),"clear a gap and land on slope");
                ground.FloorAt=p=>p.Z>.1f ? new Floor(-.8f,1) : new Floor(0,1);
                motor.Start(2,default,0);
                for (int i=0;i<fps/15;i++) Tick(false);
                Test(!motor.Grounded && Tick().Position.Y>0,"jump just after leaving ledge");
                motor.Start(2,default,0);
                for (int i=0;i<fps/5;i++) Tick(false);
                Test(!motor.Grounded && Tick().Position.Y<-.2f,"no late jump after grace expires");
                ground.FloorAt=_=>new Floor(0,1);
                foreach (bool buffered in new[]{false,true})
                {
                    motor.Start(2,default,0);
                    int edge=(int)(fps*(buffered ? .56f : .4f));
                    for (int i=0;i<fps*4/5;i++) Tick(i==0 || i==edge);
                    Test(motor.Grounded!=buffered,"only a recent edge survives landing");
                }
                motor.Start(2,default,0);
                Tick();
                ground.FloorAt=_=>null;
                int waiting=0;
                for (;waiting<fps*2 && motor.Traversal.Phase!=TraversalPhase.Waiting;waiting++) Tick();
                Test(waiting>fps*.54f && waiting<fps*.75f && !motor.Grounded &&
                    motor.Pose.Position.Y>=-.07f,"bound falling when an entire tile unloads in air");
                var hold=motor.Pose.Position;
                for (int i=0;i<fps;i++) Tick();
                Test(motor.Pose.Position==hold && motor.Traversal.Reason=="MissingFloor","wait for streamed floor");
                ground.FloorAt=_=>new Floor(0,1);
                Tick();
                Test(motor.Grounded && Near(motor.Pose.Position.Y,0),"regain loaded floor without a fresh jump");
            }
        }

        private static void RigTests()
        {
            var human=new HumanRig(1);
            var p=new Pose(1,default,0,0,false);
            human.Walk(p,.1f);
            var parts=human.Pieces.ToArray();
            Test(parts.Length>=32 && parts.All(a=>a.Size.X>0 && Near(a.Rotation.Length(),1)),"rig pieces");
            Test(human.Jacket!=new HumanRig(2).Jacket,"crew colors");
            Test(parts.Any(a=>a.Center.Y>1.6f) && parts.Any(a=>a.Center.Y<.08f),"head and boots");
            var resting=human.Hand;
            human.Walk(p with {SpeedMps=2},.1f);
            Test(human.Hand!=resting && human.Pieces.Length==parts.Length,"walking swing");
            human.Walk(p with {Carrying=true},.1f);
            var glove=human.Pieces[^1].Center;
            Test(human.Hand==new Vec(glove.X,glove.Y,glove.Z) && human.Hand.Z>resting.Z+.2f,"actual glove");
            var held=human.Hand;
            human.Reach();
            human.Walk(p with {Carrying=true},.1f);
            Test(human.Hand.Z>held.Z,"reach");
            human.Sit(new SeatPose(T1,1,new Vec(10,1,0),new Vec(6,90,12)),.1f);
            Test(human.Seated && !human.Carrying && Near(human.Pieces[0].Center.X,10) &&
                Near(human.Pieces[0].Center.Y,1) && human.Hand.X>10,"seat root and orientation");
            foreach(float speed in new[]{0,1.5f,2.15f,5.4f})
            {
                bool planted=true;
                int flight=0;
                for(int frame=0;frame<100;frame++)
                {
                    human.Walk(p with {SpeedMps=speed},.016f);
                    var soles=human.Pieces.ToArray().Where(a=>a.Rgb==0x282523).ToArray();
                    float low=soles.Min(a=>a.Center.Y-a.Size.Y/2);
                    if (!Near(low,0)) flight++;
                    planted &= soles.Length==2 && low>=-.0001f && low<.19f;
                }
                Test(planted && (speed<=2.15f ? flight==0 : flight is >=25 and <=55),
                    "grounded walk and bounded sprint flight");
            }
        }

        private static void StanceTests()
        {
            foreach (int hz in new[]{30,60,120})
            foreach (int me in new[]{1,2})
            {
                var world=new Scene();
                var bus=new Bus();
                bus.SetPlayer(me,me==1);
                using var walker=new WalkerModule(world);
                walker.Bind(bus);
                var drive=new CrewState(me,Mode.Driving,me==1 ? T1 : T2,me==1 ? T1 : T2,0,default);
                var walk=drive with { Mode=Mode.Walking, Seat=-1 };
                var opening=1.5f;
                world.Room=(p,height)=>p.Z<=.20f || p.Y+height<=opening;
                void Toggle()=>bus.Emit(new CrouchToggle());
                int ms=(int)MathF.Round(1000f/hz);
                Pose Step(WalkAxes axes=default)
                {
                    world.Axes=axes;
                    bus.Tick(ms);
                    return bus.Last<LocalPose>().Value;
                }
                bus.Emit(drive);
                Toggle();
                bus.Emit(walk);
                Step();
                walker.Suspend();
                Toggle();
                walker.Resume();
                Test(bus.Count<StanceChanged>()==0,"ignore crouch while seated or in a menu");
                var forward=new WalkAxes(0,1,0);
                for(int i=0;i<hz/2;i++) Step(forward);
                Test(world.Feet.Z<=.20f && world.Feet.Z>.12f,"standing volume stops at the beam");
                var start=world.Feet;
                Toggle();
                var low=Step();
                Test(low.Crouched && world.Feet==start && bus.Last<StanceChanged>()==new StanceChanged(me,true) &&
                    Near(bus.Last<CameraTarget>().World.Y,1.06f),"feet fixed while eyes and pose follow accepted crouch");
                // Attempt to stand just before entry, then walk into cover
                // while rising. No standing sample can leak to the peer.
                Toggle();
                bool crouched=true;
                for(int i=0;i<hz/2;i++) crouched &= Step(forward).Crouched;
                Test(crouched && bus.Count<StanceChanged>()==1 && world.Feet.Z>.7f,
                    "movement during rise remains possible under a 1.50m portal");
                Toggle();
                Test(Step().Crouched && bus.Events.OfType<string>().Count(s=>s=="Not enough headroom to stand.")==2,
                    "attempted and interrupted stands each give one headroom cue");
                var exert=forward with {Sprint=true,Jump=true};
                var sprint=Step(exert);
                Test(sprint.Crouched && walker.Grounded && Near(sprint.SpeedMps,1.25f) && Near(sprint.Position.Y,0),
                    "no sprint or jump under a beam without a hook");
                bus.Emit(new Decision(new Request(1,me,1,new Intent(ActionKind.TakeHook,T1)),true,""));
                var carried=Step(exert);
                Test(carried.Crouched && carried.Carrying && Near(carried.SpeedMps,1.25f),
                    "hook remains in the lowered hand");
                var sideways=Step(new WalkAxes(-1,0,0));
                Test(sideways.Position.X<0 && Near(sideways.SpeedMps,1.25f),"strafe under cover");
                var under=world.Feet;
                world.Fault=true;
                Step();
                world.Fault=false;
                for(int i=0;i<hz/2;i++) Step();
                Test(world.Active && world.Feet==under && bus.Last<LocalPose>().Value.Crouched &&
                    bus.Last<LocalPose>().Value.Carrying && bus.Count<Intent>()==0,"recover locally at actual stance");
                for(int i=0;i<hz;i++) Step(new WalkAxes(0,-1,0));
                Test(world.Feet.Z<0 && Step().Crouched,"no forced stand when leaving cover");
                Toggle();
                for(int i=0;i<hz/2;i++) Step();
                Test(!Step().Crouched && bus.Count<StanceChanged>()==2 && !bus.Last<StanceChanged>().Crouched &&
                    Near(bus.Last<CameraTarget>().World.Y,1.55f),"rise only after clear full-volume samples");
                opening=1.18f;
                Toggle();
                for(int i=0;i<hz;i++) Step(forward);
                Test(world.Feet.Z<=.20f && Step().Crouched,"a 1.18m slot rejects the lower capsule");
                Toggle();
                for(int i=0;i<hz/2;i++) Step();
                for(int i=0;i<hz;i++) Step(forward);
                Test(world.Feet.Z<=.20f && !Step().Crouched,"a 1.18m slot rejects standing");
                opening=1.95f;
                for(int i=0;i<hz;i++) Step(forward);
                Test(world.Feet.Z>1.5f && !Step().Crouched,"a 1.95m slot admits standing");
                Toggle();
                Step();
                bus.Emit(drive);
                Test(!bus.Last<StanceChanged>().Crouched && !world.Active,"boarding clears stance");
                bus.Emit(walk);
                Test(!Step().Crouched,"unrelated exit starts upright");

                var motor=new FootMotor();
                world.FloorAt=q=>new Floor(q.Z,.7071f);
                world.Room=(q,h)=>h<=1.27f;
                world.SetBody(true,default);
                motor.Start(me,default,0,true);
                for(int i=0;i<hz;i++) motor.Step(1f/hz,exert,true,world,world);
                Test(motor.Grounded && motor.Traversal.Phase==TraversalPhase.Scramble && motor.Pose.Crouched &&
                    Near(motor.Pose.Position.Y,.9f),"current stance on a one-handed steep bank");
                world.FloorAt=q=>new Floor(q.Z>.48f ? .65f : 0,1);
                Test(Ledge.TryLanding(world,default,new Vec(0,0,1),true,out _,out _,false,ExitSolver.CrouchHeight) &&
                    !Ledge.TryLanding(world,default,new Vec(0,0,1),true,out _),
                    "ledge probes use the supplied clearance volume");
            }
        }

        private static void InputTests()
        {
            var bus=new Bus();
            var world=new Scene();
            using var walker=new WalkerModule(world);
            walker.Bind(bus);
            bus.Emit(Riding with { Mode=Mode.Walking, Seat=-1, Position=default });
            world.Axes=new WalkAxes(0,-1,180);
            walker.SetView(90,true,false);
            walker.SetModifiers(true,true);
            bus.Tick(50);
            var pose=bus.Last<LocalPose>().Value;
            Test(walker.Grounded && Near(pose.SpeedMps,2.15f) && pose.Position.X<0 && Near(pose.Yaw,90),
                "backpedal with held seat inputs inhibited");
            walker.SetModifiers(false,false);
            bus.Tick(50);
            walker.SetModifiers(true,true);
            bus.Tick(50);
            Test(!walker.Grounded && Near(bus.Last<LocalPose>().Value.SpeedMps,5.4f),"host sprint and jump");
            walker.Suspend();
            var feet=world.Feet;
            for (int i=0;i<9;i++) bus.Tick(100);
            Test(walker.Grounded && Near(world.Feet.X,feet.X),"suspended input stops drift and permits landing");
            walker.Resume();
            bus.Tick(50);
            Test(walker.Grounded && Near(bus.Last<LocalPose>().Value.SpeedMps,2.15f),"fresh press after focus");
            walker.SetView(90,false,false);
            bus.Tick(100);
            Test(MathF.Abs(bus.Last<LocalPose>().Value.Yaw-90)>90,"orbit decouples facing from look");
            walker.SetView(60,false,true);
            world.Axes=default;
            bus.Tick(50);
            Test(Near(bus.Last<LocalPose>().Value.Yaw,60),"steer even when standing");
            bus.Emit(Riding);
            Test(!walker.Grounded,"boarding releases the controller");
        }

        private static void PlayerTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var module=new WalkerModule(world);
            module.Bind(bus);
            bus.Emit(View);
            bus.Emit(View with { Truck=T2,Driver=2 });
            bus.Emit(Riding);
            var seat=new SeatPose(T1,1,new Vec(.44f,1,0),default);
            bus.Emit(seat);
            bus.Tick();
            Test(!world.Active && world.Visible[2].Seated,"riding no collider");
            bus.Emit(seat with {World=new Vec(3,1,8)});
            Test(Near(world.Visible[2].Pieces[0].Center.Z,8),"seat tracks current frame");
            bus.Emit(seat with {World=new Vec(float.NaN,1,8)});
            Test(!world.Visible.ContainsKey(2),"invalid transform hidden");
            bus.Emit(seat);
            bus.Tick();
            world.LayoutMissing=true;
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(bus.Count<Intent>()==0 && !bus.Last<ExitCheck>().Safe,"missing truck");
            world.LayoutMissing=false;
            bus.Emit(new Input(ActionKind.Exit,true));
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(bus.Count<Intent>()==1 && !world.Active,"one pending intent");
            var walking=Riding with { Mode=Mode.Walking, Seat=-1, Position=bus.Last<ExitCheck>().Ground };
            bus.Emit(walking);
            world.Axes=new WalkAxes(0,1,0);
            bus.Tick(100);
            var moved=world.Feet;
            Test(world.Active && moved.Z>walking.Position.Z && !world.Visible[2].Seated,"approved walk");
            bus.Emit(Riding with {Seat=-1});
            Test(world.Active,"invalid mode and seat combination ignored");
            bus.Emit(walking);
            bus.Tick(100);
            Test(world.Starts==1 && world.Feet.Z>moved.Z,"no snap on repeated state");
            moved=world.Feet;
            module.Suspend();
            bus.Tick(100);
            Test(world.Feet==moved,"menus");
            module.Resume();
            void Action(ActionKind action,bool accepted=true,uint epoch=1) =>
                bus.Emit(new Decision(new Request(epoch,2,1,new Intent(action,T1)),accepted,""));
            Action(ActionKind.TakeHook,false);
            Action(ActionKind.TakeHook,epoch:99);
            bus.Tick();
            Test(!world.Visible[2].Carrying && world.Feet!=moved,"resume, rejected and stale take");
            Action(ActionKind.TakeHook);
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.Carrying && world.Visible[2].Carrying &&
                bus.Last<Hand>().World==world.Visible[2].Hand,"carry relayed");
            Action(ActionKind.Clip);
            bus.Emit(new WinchReadback(T2,3,true,3,0,false,false));
            bus.Tick();
            Test(world.Visible[2].Carrying,"wait for correct truck readback");
            bus.Emit(new WinchReadback(T1,3,true,3,0,false,false));
            bus.Tick();
            Test(!world.Visible[2].Carrying,"drop on attached");
            Action(ActionKind.TakeHook);
            Action(ActionKind.CancelHook);
            bus.Tick();
            Test(!world.Visible[2].Carrying,"cancel");
            Action(ActionKind.TakeHook);
            bus.Emit(new Intent(ActionKind.CancelHook,T2));
            bus.Tick();
            Test(world.Visible[2].Carrying,"unrelated cancel leaves this hook");
            bus.Emit(new Intent(ActionKind.CancelHook,T1));
            bus.Tick();
            Test(!world.Visible[2].Carrying && !bus.Last<LocalPose>().Value.Carrying,
                "drop local hook with the rope before network approval");
            bus.Emit(Riding);
            Test(!world.Active && world.Stops==1,"release before boarding");
            bus.Tick();
            Test(world.Visible[2].Seated,"ride after exit");
            bus.Emit(walking);
            bus.Tick();
            int beforeLoss=bus.Count<Intent>();
            world.Fault=true;
            bus.Tick();
            bus.Tick();
            Test(!world.Active && bus.Count<Intent>()==beforeLoss,
                "controller loss releases the body, never the committed on-foot state");
            world.Fault=false;
            for(int i=0;i<15;i++) bus.Tick();
            Test(world.Active && bus.Count<Intent>()==beforeLoss,"reacquire local control without a new seat message");
            bus.Emit(Riding);
            bus.Emit(walking);
            bus.Tick();
            bus.Emit(new Reset(2,"scene unload"));
            Test(!world.Active && world.Starts==world.Stops && world.Visible.Count==0,"reset resources");
            bus.Emit(walking);
            world.Clear=_=>false;
            bus.Tick();
            Test(!world.Active && bus.Count<Intent>()==beforeLoss,"a collision just after approval prevents unsafe spawning");
            world.Clear=_=>true;
            for(int i=0;i<15;i++) bus.Tick();
            Test(world.Active && bus.Count<Intent>()==beforeLoss,"resume once the approved landing is clear");
            bus.Emit(Riding);
            bus.Emit(walking);
            bus.Tick();
            module.Dispose();
            Test(!world.Active && world.Visible.Count==0 && world.Starts==world.Stops,"plugin unload");
        }

        // A stationary walker returned home during a loaded pull on build
        // 27598189. The obstruction and repeat trip here are synthetic.
        private static void RecoveryWarningTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var module=new WalkerModule(world);
            module.Bind(bus);
            var driver=Riding with { Mode=Mode.Driving, Current=T2, Seat=0 };
            var walking=driver with { Mode=Mode.Walking, Seat=-1, Position=default };
            for (int trip=1;trip<=2;trip++)
            {
                world.Clear=_=>true;
                bus.Emit(driver);
                bus.Emit(walking);
                bus.Tick();
                world.Clear=_=>false;
                for (int i=0;i<24;i++) bus.Tick(20);
                Test(world.Active && bus.Count<Intent>()==0,"short loss of clearance waits for recovery");
                bus.Tick(20);
                bus.Emit(walking);
                for (int i=0;i<90;i++) bus.Tick(20);
                Test(world.Active && bus.Count<Intent>()==0 && bus.Last<LocalPose>().Value.Position==default,
                    "remain at the last position with the same input and camera on a fully obstructed trip");
                Test(bus.Events.OfType<string>().Count(s=>s=="Footing blocked. Move to clear ground or use Ctrl+Home.")==trip,
                    "report a repeated loss of clearance once on each trip");
                world.Clear=_=>true;
                world.Axes=new WalkAxes(1,0,0);
                bus.Tick(50);
                Test(module.Grounded && world.Feet.X>.09f,"control returns when the obstruction clears");
                world.Axes=default;
            }
        }

        private static void RemoteTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var module=new WalkerModule(world);
            module.Bind(bus);
            var walking=Riding with { Player=1,Home=T1,Mode=Mode.Walking,Seat=-1,Position=default };
            bus.Emit(walking);
            var pose=new Pose(1,default,179,1,false);
            bus.Emit(new RemotePose(pose));
            bus.Tick(100);
            void Hook(ActionKind action,uint sequence,bool accepted=true) =>
                bus.Emit(new Decision(new Request(1,1,sequence,new Intent(action,T1)),accepted,""));
            Hook(ActionKind.TakeHook,1);
            bus.Emit(new RemotePose(pose with {Position=new Vec(1,0,0),Yaw=-179,Carrying=false}));
            bus.Tick(50);
            Test(module.TryGetHuman(1,out var rig) && rig.Carrying && MathF.Abs(rig.Pieces[0].Center.X-.5f)<.025f &&
                MathF.Abs(rig.Pieces[0].Rotation.Y)>.99f,"remote lerp and shortest yaw");
            Test(!world.Active && bus.Count<LocalPose>()==0 && bus.Count<CameraTarget>()==0 &&
                bus.Last<Hand>().World==rig.Hand,"remote visual only");
            bus.Emit(new RemotePose(pose with {Position=new Vec(float.NaN,0,0)}));
            bus.Tick(500);
            Test(Near(rig.Pieces[0].Center.X,1),"invalid pose ignored, stale idle");
            Test(rig.Carrying,"a late idle pose cannot reverse an approved pickup");
            bus.Emit(new RemotePose(pose with {Position=new Vec(20,0,0),SpeedMps=0}));
            bus.Tick();
            Test(Near(rig.Pieces[0].Center.X,20),"warp snap");
            bus.Tick(3100);
            Test(world.Visible.Count==0,"stale remote hidden");
            bus.Emit(new RemotePose(pose));
            bus.Tick();
            Test(world.Visible.ContainsKey(1),"remote visibility restored");
            bus.Emit(new Intent(ActionKind.CancelHook,T1));
            bus.Tick();
            Test(rig.Carrying,"local cancel never drops a remote carrier");
            Hook(ActionKind.CancelHook,2);
            bus.Emit(new RemotePose(pose with {Carrying=true}));
            bus.Tick();
            Test(!rig.Carrying,"a late carry pose cannot reverse a cancellation");
            Hook(ActionKind.TakeHook,3,false);
            bus.Tick();
            Test(!rig.Carrying,"a refused pickup cannot activate a stale carry pose");
            Hook(ActionKind.TakeHook,4);
            bus.Tick();
            Test(rig.Carrying,"remote pickup survives missing movement packets");
            bus.Emit(new WinchReadback(T1,3,true,3,0,false,false));
            bus.Emit(new RemotePose(pose with {Carrying=true}));
            bus.Tick();
            Test(!rig.Carrying,"attached readback clears remote carry even after a delayed pose");
            bus.Emit(View);
            bus.Emit(new SeatPose(T1,0,View.Position,default));
            bus.Emit(walking with {Mode=Mode.Driving,Seat=0});
            bus.Emit(new RemotePose(pose));
            bus.Tick();
            Test(rig.Seated && !world.Active,"late walk packet ignored");
            bus.Emit(View with {Truck=new Truck(T1.NetworkId,2)});
            bus.Tick();
            Test(!module.TryGetHuman(1,out _) && world.Visible.Count==0,"retire stale seat");
        }
    }
}
