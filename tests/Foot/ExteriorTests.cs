using System;
using HillCrew.V1;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static void ExteriorTests()
    {
        RearDoorExit();
        BedTests();
        foreach(int direction in new[]{0,-1,1}) BedPeer(direction);
        BedTravel();
        PassingRider();
        GripTests();
        BankedRoof();
    }

    private static void RearDoorExit()
    {
        foreach (var seat in new[]{2,3})
        {
            var bus=new Bus();
            bus.SetPlayer(2,true);
            var scene=new Scene();
            using var walker=new WalkerModule(scene);
            walker.Bind(bus);
            float side=seat==2 ? -1 : 1;
            var row=new CabinSeat(T1,seat,new Vec(side*.43f,.84f,-.68f),new Vec(side*1.1f,.15f,-.83f),
                new Vec(side*.43f,1.35f,-.66f));
            var state=Riding with {Seat=seat};
            var feet=new Vec(side*1.65f,0,-.83f);
            bus.Emit(View);
            bus.Emit(state);
            Test(!walker.ValidateExit(2,T1,seat,feet,false),"rear door requires this truck's verified seat layout");
            var pose=new SeatPose(T1,seat,row.LocalPosition,default);
            bus.Emit(pose);
            Test(!walker.TryGetHuman(2,out _),"unknown rear geometry cannot create an occupant");
            bus.Emit(row);
            bus.Emit(pose with {World=new Vec(1,0,8)});
            Test(!walker.TryGetHuman(2,out _),"unrelated seat transform cannot displace the rear passenger");
            bus.Emit(pose);
            bus.Tick();
            Test(walker.TryGetHuman(2,out var human) && human.Seated &&
                walker.ValidateExit(2,T1,seat,feet,false),"rear seat follows the correct sill and side");
            Test(!walker.ValidateExit(2,T1,seat,feet with {Z=.18f},false),
                "front opening is not the rear passenger's requested direct exit");
            scene.Clear=p=>p.X*side<0;
            Test(!walker.ValidateExit(2,T1,seat,feet,false) &&
                walker.ValidateExit(2,T1,seat,feet with {X=-feet.X},false),"recheck overhead and opposite rear opening");
            scene.Clear=_=>true;
            bus.Emit(new TruckLost(T1));
            bus.Emit(View);
            bus.Tick();
            Test(!walker.TryGetHuman(2,out _),"removal clears rear avatar and cached seat pose");
            Test(!walker.ValidateExit(2,T1,seat,feet,false),"lost cabin cannot leave an old door available");
            bus.Emit(row with { LocalDoor=new Vec(-side,0,-.83f) });
            Test(!walker.ValidateExit(2,T1,seat,feet,false),"mirrored door metadata rejected");
            bus.Emit(row);
            bus.Emit(View with {Truck=T1 with {Generation=2}});
            Test(!walker.ValidateExit(2,T1,seat,feet,false),"new truck does not inherit rear door metadata");
        }
    }

    private sealed class PickupDeck : MovingDeck,IBedSurvey
    {
        internal bool Floor=true;
        internal float Left=.8f,Right=.8f,Tail=1.3f;
        internal int Surveys;
        public bool Measure(RideContact anchor,out BedPatch patch)
        {
            Surveys++;
            var p=anchor.LocalPoint;
            patch=new(World(p),World(p with {Z=p.Z-.60f}),Left,Right,Tail);
            return Floor && Locate(anchor,out _) && p.Z<0;
        }
    }

    private static void BedTests()
    {
        foreach (var hz in new[]{30,60,120})
        {
            var bus=new Bus();
            var deck=new PickupDeck { Road=0,Present=false };
            using var walker=new WalkerModule(deck);
            walker.Bind(bus);
            var start=new Vec(.1f,0,-.7f);
            var state=new CrewState(2,Mode.Walking,T2,T2,-1,start);
            bus.Emit(View);
            bus.Emit(state);
            bus.Tick();
            deck.Present=true;
            bus.Tick();
            bus.Tick();
            var anchor=deck.Anchor(start);
            Test(walker.BedAvailable && walker.IsBed(anchor),"real moving support permits a pickup bed survey");
            deck.Right=.28f;
            Test(!walker.IsBed(anchor),"measured wheel arch leaves no room");
            deck.Right=.36f;
            Test(!walker.IsBed(anchor),"the hip capsule fits but the seated right elbow would clip");
            deck.Right=.80f;
            deck.Left=.39f;
            Test(!walker.IsBed(anchor),"allow the left forearm to settle clear of the wall");
            deck.Left=.40f;
            Test(walker.IsBed(anchor),"the measured seated shoulder envelope clears the wall");
            deck.Left=0;
            Test(!walker.IsBed(anchor),"flat rack without side support is not a seat");
            deck.Left=.85f;
            deck.Tail=.79f;
            Test(!walker.IsBed(anchor),"tailgate within reach of boots");
            deck.Tail=1.25f;
            deck.Clear=p=>p.Z>-1.16f;
            Test(!walker.IsBed(anchor),"cargo under seated knees");
            deck.Clear=_=>true;
            bus.Emit(state with {Player=1,Home=T1,Current=T1,Position=start with {Z=-1.39f}});
            bus.Emit(new BedToggle());
            bus.Tick();
            Test(!bus.Last<LocalPose>().Value.BedSeated,"walkers reserve physical space under legs");
            bus.Emit(new CrewState(1,Mode.Driving,T1,T1,0,View.Position));
            walker.SetView(42,true,false);
            bus.Emit(new BedToggle());
            deck.Axes=new WalkAxes(1,1,0,true,true);
            bus.Emit(new CrouchToggle());
            int surveys=deck.Surveys;
            for (int i=1;i<=hz;i++)
            {
                float t=(float)i/hz;
                deck.Origin=new Vec(t*3,.12f*MathF.Sin(9*t),t);
                deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(t,.14f*MathF.Cos(t*8),.15f*t);
                walker.FixedSupport();
                bus.Tick((int)MathF.Round(1000f/hz));
                var p=bus.Last<LocalPose>().Value;
                var eye=bus.Last<CameraTarget>();
                Test(p.BedSeated && p.Crouched && p.Support==anchor && p.SpeedMps==0 &&
                    FootMath.DistanceSquared(p.Position,deck.World(start))<.00001f &&
                    Near(p.Yaw,t*180/MathF.PI-180),"turn, pitch and bumps leave the seated rider planted");
                Test(Near(eye.World.Y,p.Position.Y+.77f) && Near(eye.Yaw,42) &&
                    walker.TryGetHuman(2,out var rig) && !rig.Seated,"independent seated-bed eye and exterior body");
            }
            Test(deck.Surveys-surveys<=9 && bus.Count<Intent>()==0 && bus.Count<SupportReleased>()==0,
                "bounded occupancy checks and no cabin or deck transfer on a turn");
            deck.Axes=default;
            deck.Room=(_,h)=>h<1.30f;
            bus.Emit(new BedToggle());
            for (int i=0;i<14;i++) bus.Tick();
            var low=bus.Last<LocalPose>().Value;
            Test(!low.BedSeated && low.Crouched && low.Support.Truck==T1,
                "cannot stand under a load but can move out crouched");
            deck.Axes=new WalkAxes(1,0,0);
            bus.Tick();
            Test(Near(bus.Last<LocalPose>().Value.SpeedMps,1.25f),"walk in bed crouched");
            deck.Axes=default;
            deck.Room=(_,_)=>true;
            bus.Emit(new BedToggle());
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.BedSeated,"sit again after moving");
            bus.Emit(new BedToggle());
            for (int i=0;i<14;i++) bus.Tick();
            Test(!bus.Last<LocalPose>().Value.Crouched,"clear headroom permits full stand");
            bus.Emit(new BedToggle());
            bus.Tick();
            deck.Floor=false;
            bus.Tick(130);
            Test(!bus.Last<LocalPose>().Value.BedSeated && bus.Last<LocalPose>().Value.Crouched,
                "cargo arrival vacates the sitting pose while retaining the supported crouch");
            deck.Floor=true;
            bus.Emit(new BedToggle());
            bus.Tick();
            bus.Emit(new TruckLost(T1));
            deck.Present=false;
            deck.Road=deck.Feet.Y-.70f;
            bus.Tick();
            Test(!bus.Last<LocalPose>().Value.BedSeated && !walker.BedAvailable &&
                bus.Count<SupportReleased>()==1 && bus.Count<Intent>()==0,"lost bed drops to foot without a seat request");
        }
    }

    // The deck can move more than a capsule before the next peer packet.
    // A supported rider must occupy the projected local point on this tick.
    private static void BedTravel()
    {
        foreach(bool adjacent in new[]{true,false})
        foreach(bool peerFirst in new[]{false,true})
        {
            var bus=new Bus();
            var deck=new PickupDeck {Road=0,Present=false};
            using var walker=new WalkerModule(deck);
            walker.Bind(bus);
            var local=new Vec(0,0,-.70f);
            var other=new Vec(adjacent ? .27f : .85f,0,-1.3f);
            bus.Emit(View);
            var p1=new CrewState(1,Mode.Walking,T1,T1,-1,other);
            var p2=new CrewState(2,Mode.Walking,T2,T2,-1,local);
            bus.Emit(peerFirst ? p1 : p2);
            bus.Emit(peerFirst ? p2 : p1);
            bus.Tick();
            deck.Present=true;
            bus.Tick();
            bus.Emit(new RemotePose(new Pose(1,other,0,0,false) {Support=deck.Anchor(other)}));
            bus.Tick();
            if(!adjacent)
            {
                bus.Emit(new BedToggle());
                bus.Tick();
                Test(bus.Last<LocalPose>().Value.BedSeated,"known free space before deck translation");
            }
            deck.Velocity=new(adjacent ? -4 : 4,0,0);
            for(int step=0;step<8;step++)
            {
                deck.Origin=deck.Origin with { X=deck.Origin.X+deck.Velocity.X*.02f };
                walker.FixedSupport();
                bus.Tick();
            }
            if(adjacent) { bus.Emit(new BedToggle()); bus.Tick(); }
            Test(bus.Last<LocalPose>().Value.BedSeated==!adjacent,
                adjacent ? "the supported peer remains in front of the boots" : "moving the bed never drives the boots through a stale position");
        }
    }

    private static void PassingRider()
    {
        var bus=new Bus();
        bus.SetPlayer(2,true);
        var other=new Truck(103,1);
        var deck=new PickupDeck {Truck=other,Road=0,Present=false};
        using var walker=new WalkerModule(deck);
        walker.Bind(bus);
        bus.Emit(View);
        bus.Emit(Riding);
        bus.Tick();
        var exit=bus.Last<ExitCheck>();
        Test(exit.Safe,"open passenger exit before another vehicle arrives");
        deck.Present=true;
        deck.Origin=exit.Ground with {X=exit.Ground.X+1.1f};
        bus.Emit(new TruckView(other,3,deck.Origin,5));
        bus.Emit(new CrewState(3,Mode.Walking,other,other,-1,deck.Origin));
        bus.Emit(new RemotePose(new Pose(3,deck.Origin,0,0,false) {Support=deck.Anchor(default)}));
        bool Clear()=>walker.ValidateExit(2,T1,1,exit.Ground,false);
        Test(Clear(),"passing rider still clear of the door");
        deck.Origin=exit.Ground;
        Test(!Clear(),"new E sees the other deck rider, even before a pose arrives");
        deck.Origin=exit.Ground with {X=exit.Ground.X+1.1f};
        Test(Clear(),"next E uses the latest truck pose");
    }

    private static void BedPeer(int direction)
    {
        var bus=new Bus();
        var deck=new PickupDeck {Road=0,Present=false};
        using var walker=new WalkerModule(deck);
        walker.Bind(bus);
        var seat=new Vec(0,0,-.7f);
        var start=new Vec(-.82f,0,-1.32f);
        bus.Emit(View);
        bus.Emit(new CrewState(2,Mode.Walking,T2,T2,-1,start));
        bus.Emit(new CrewState(1,Mode.Walking,T1,T1,-1,seat));
        bus.Tick();
        deck.Present=true;
        bus.Tick();
        var peer=new Pose(1,seat,180,0,false) {Support=deck.Anchor(seat),BedSeated=true,Crouched=true};
        bus.Emit(new RemotePose(peer));
        bus.Tick();
        deck.Axes=new WalkAxes(1,0,0);
        deck.Velocity=new(direction*4,0,0);
        for (int i=0;i<20;i++)
        {
            deck.Origin=deck.Origin with {X=deck.Origin.X+deck.Velocity.X*.02f};
            walker.FixedSupport();
            bus.Tick();
        }
        deck.Velocity=default;
        Test(deck.Feet.X-deck.Origin.X is >=-.66f and <=-.59f,"moving occupants reserve the same boot space");
        bus.Emit(new RemotePose(peer with { Crouched=false }));
        bus.Tick();
        Test(deck.Feet.X-deck.Origin.X<=-.59f,"malformed standing seat does not change the known occupancy");
        bus.Emit(new RemotePose(peer with { BedSeated=false }));
        for (int i=0;i<10;i++) bus.Tick();
        Test(deck.Feet.X-deck.Origin.X>-.4f,"aisle clears when the peer stands");
    }

    private sealed class GripDeck : MovingDeck,IGripSurvey
    {
        internal bool Exists=true;
        internal GripPart Part=GripPart.Door;
        internal Vec Panel=new Vec(0,1,.34f);
        internal GripContact Point => new(Truck,Part,Panel,new Vec(0,0,-1));
        internal GripPoint Sample => new(Point,World(Panel),
            DeckPoint.Subtract(World(Point.LocalNormal),Origin),Velocity);
        public bool Read(GripContact contact,out GripPoint hit)
        {
            hit=Sample;
            return Exists && contact==Point;
        }
        public bool Find(Pose actor,float yaw,bool high,out GripPoint hit)
        {
            hit=Sample;
            return Exists && MathF.Abs(FootMath.Angle(hit.Facing,yaw,1)-hit.Facing)<15;
        }
    }

    private static WalkerModule StartGrip(GripDeck deck,Bus bus,int player=2)
    {
        var walker=new WalkerModule(deck);
        bus.SetPlayer(player,player==1);
        walker.Bind(bus);
        bus.Emit(View);
        bus.Emit(new CrewState(player,Mode.Walking,player==1 ? T1:T2,T2,-1,default));
        walker.SetView(0,true,false);
        bus.Tick();
        return walker;
    }

    private static void BankedRoof()
    {
        // Measured right.y of the third parked truck at Emerald Lake. The
        // old .34 m stance put the bottom sphere inside the uphill panel.
        const float tilt=.176485f;
        var c=new GripContact(T1,GripPart.RoofEdge,new(-.78f,1.87f,.21f),new(-1,0,0));
        float cosine=MathF.Sqrt(1-tilt*tilt);
        foreach (var sign in new[]{-1,1})
        {
            var normal=new Vec(sign*cosine,tilt,0);
            var p=new GripPoint(c,new Vec(1,2,3),normal,default);
            Vec delta=DeckPoint.Subtract(p.Hang,p.World);
            float gap=delta.X*normal.X+(delta.Y+ExitSolver.Radius+.115f)*tilt;
            Test(gap>ExitSolver.Radius+.02f && gap<.37f &&
                sign*delta.X is >.58f and <=.61f && MathF.Abs(delta.Z)<.0001f &&
                -delta.Y is >=1.709f and <1.72f,"banked roof leaves full capsule room under both hands");
            var old=.34f*cosine-(1.77f-ExitSolver.Radius-.115f)*tilt;
            Test(old<ExitSolver.Radius,"a fixed offset would intersect the measured uphill panel");
            var lower=p with {Normal=normal with {Y=-tilt}};
            Test(MathF.Abs(lower.Hang.X-lower.World.X-sign*.34f)<.0001f &&
                MathF.Abs(lower.Hang.Y-.23f)<.0001f,"downhill arm placement unchanged");
            var named=p with {Contact=c with {Part=GripPart.RoofRack}};
            Test(MathF.Abs(named.Hang.X-p.World.X-sign*.34f)<.0001f,"rack keeps its measured reach");
        }

        // A second rider can roll the loaded uphill panel from 13 to
        // almost 17 degrees after the first climber is already hanging.
        // Simulate the real rise and hop. Re-evaluate the side against
        // the lower capsule as the unoccupied side takes its new load.
        foreach(int hz in new[]{30,60,120})
        {
            var lip=c with {LocalNormal=new Vec(0,0,-1)};
            var hand=new Vec(0,2.05845f,0);
            GripPoint Face(float t)=>new(lip,hand,new(0,t,-MathF.Sqrt(1-t*t)),default);
            var start=Face(.225903f);
            var feet=start.Hang with {Y=0};
            var scene=new Scene {FloorAt=_=>new Floor(0,1)};
            scene.SetBody(true,feet);
            var motor=new FootMotor();
            motor.Start(2,feet,0);
            Test(start.Valid && motor.BeginReach(start),"normal uphill pad has a physical takeoff");
            for(int i=0;i<hz && motor.AboveReach;i++)
            {
                motor.Step(1f/hz,default,false,scene,scene);
                Test(motor.Pose.Grip==default,"no grip or load before the roof hop reaches its apex");
            }
            Test(motor.InReach(start,scene) && MathF.Abs(motor.Pose.Position.Y-start.Hang.Y)<.035f,
                $"normal jump reaches the surveyed lip at {hz} Hz");
            motor.Hold(start,1000);
            int tick=0;
            foreach(float t in new[]{.225903f,.189f,.20772f,.22216f,.23522f,.24360f,.248f,.26009f,.28637f,.30f})
            {
                var rim=Face(t);
                var n=rim.Normal;
                float Separation(Vec feet)=>feet.Z*n.Z+(feet.Y+ExitSolver.Radius+.115f-hand.Y)*t;
                scene.Clear=p=>Separation(p)>=ExitSolver.Radius;
                Test(motor.FollowGrip(rim,1000+50*tick++,scene,scene) && motor.Pose.Hanging &&
                    FootMath.DistanceSquared(motor.Pose.Position,rim.Hang)<.000001f &&
                    Separation(scene.Feet)>ExitSolver.Radius+.02f,"hanging capsule clears the rolling truck");
                if(t==.28637f)
                    Test(Separation(new Vec(0,hand.Y-1.71f,-.68f))<ExitSolver.Radius,
                        "the earlier capped offset clips the loaded uphill panel");
            }
            scene.Clear=_=>false;
            Test(!motor.FollowGrip(Face(.30f),1600,scene,scene),"an intervening wheel or rock still breaks the grip");
            scene.Clear=_=>true;
            Test(!motor.FollowGrip(Face(.31f),1650,scene,scene),"release when full lean cannot clear the lower sphere");
        }

        var crest=RoofHang.At(GripPart.RoofEdge,.22596f);
        Test(crest.Outward is >.685f and <.686f && MathF.Abs(crest.Drop-1.707f)<.0001f,
            "clear the measured uphill knee obstruction without stretching past the tested pose");
        var previous=RoofHang.At(GripPart.RoofEdge,0);
        for (int i=1;i<=600;i++)
        {
            var next=RoofHang.At(GripPart.RoofEdge,i*.001f);
            Test(next.Outward<=.74f && next.Drop>=1.6769f &&
                next.Outward>=previous.Outward && next.Outward-previous.Outward<.002f &&
                next.Drop<=previous.Drop+.000001f && previous.Drop-next.Drop<.001f,
                "the shoulder and feet move continuously to the anatomical limit");
            previous=next;
        }
    }

    private static void GripTests()
    {
        foreach (int me in new[]{1,2})
        {
            foreach (var part in new[]{GripPart.Door,GripPart.Bumper,GripPart.Ladder,GripPart.RollBar,GripPart.RoofRack})
            {
                var deck=new GripDeck {Present=false,Road=0,Part=part};
                var bus=new Bus();
                using var walker=StartGrip(deck,bus,me);
                Test(walker.GripOffer==deck.Point,"nearby handhold advertised");
                bus.Emit(new GripHold(true));
                bus.Tick();
                var held=bus.Last<LocalPose>().Value;
                Test(held.Grip==deck.Point && !held.Hanging && held.Support==default,
                    "grounded grip preserves the actor's own footing");
                deck.Origin=new Vec(0,0,.16f);
                deck.Velocity=new Vec(0,0,1);
                bus.Emit(new GripHold(true));
                bus.Tick();
                Test(walker.ResolveGrip(held.Grip,out var world,out var normal,out var speed) &&
                    world==deck.Sample.World && normal==deck.Sample.Normal && speed==deck.Velocity,
                    "moving world hand contact is reprojected from the truck");
                bus.Emit(new GripHold(false));
                bus.Emit(new GripHold(false));
                bus.Tick();
                Test(bus.Last<LocalPose>().Value.Grip==default && bus.Last<LocalPose>().Value.Position==default &&
                    bus.Count<GripReleased>()==1 && bus.Last<GripReleased>().Velocity==deck.Velocity,
                    "release edge is idempotent and a grounded actor stays planted");
                bus.Emit(new GripHold(true));
                bus.Tick();
                Test(bus.Last<LocalPose>().Value.Grip==deck.Point,"fresh press after intentional drop");
                deck.Exists=false;
                bus.Tick();
                deck.Exists=true;
                bus.Emit(new GripHold(true));
                bus.Tick();
                Test(bus.Count<GripReleased>()==2 && bus.Last<LocalPose>().Value.Grip==default,
                    "missing part drops once and a held button cannot recapture");
            }
            foreach (int hz in new[]{30,60,120}) SwingGrip(me,hz);
        }
        GripGuards();
        GripTransfer();
        GripLanding();
        GripPeer();
    }

    private static void SwingGrip(int me,int hz)
    {
        var deck=new GripDeck { Road=0,Present=false,Part=GripPart.RoofRack,Panel=new Vec(0,2.60f,.34f) };
        var bus=new Bus();
        using var walker=StartGrip(deck,bus,me);
        Test(walker.GripOffer==default,"standing below the rack is not a grab");
        deck.Axes=new WalkAxes(0,0,0,false,true);
        for (int i=0;i<12;i++) bus.Tick();
        Test(walker.GripOffer==deck.Point && !walker.Grounded,"jump reaches an actual high rail");
        bus.Emit(new GripHold(true));
        bus.Tick();
        Test(bus.Last<LocalPose>().Value.Hanging,"high grip takes load near the jump apex");
        deck.Axes=default;
        walker.SetView(-65,true,false);
        for (int i=1;i<=hz;i++)
        {
            float t=(float)i/hz;
            deck.Origin=new Vec(t,.10f*MathF.Sin(6*t),0);
            deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(t,.05f*MathF.Sin(6*t),0);
            deck.Velocity=new Vec(1,0,0);
            bus.Emit(new GripHold(true));
            walker.FixedSupport();
            var end=deck.Feet;
            bus.Tick((int)MathF.Round(1000f/hz));
            var pose=bus.Last<LocalPose>().Value;
            Test(pose.Hanging && pose.Grip==deck.Point && pose.Support==default &&
                FootMath.DistanceSquared(pose.Position,deck.Sample.Hang)<.0001f && end==pose.Position &&
                pose.SpeedMps==0 && Near(bus.Last<CameraTarget>().Yaw,-65),
                "truck-local hold follows turns and bumps once without locking camera yaw");
        }
        float x=deck.Feet.X;
        bus.Emit(new GripHold(false));
        bus.Tick();
        var released=bus.Last<LocalPose>().Value;
        Test(deck.Feet.X-x is >.015f and <.0201f && !released.Hanging && released.Grip==default &&
            bus.Last<GripReleased>()==new GripReleased(me,deck.Point,deck.Velocity) &&
            bus.Count<GripReleased>()==1 && bus.Count<SupportReleased>()==0,
            "deliberate drop takes exactly one measured point velocity");
        for (int i=0;i<28;i++) bus.Tick();
        Test(walker.Grounded && Near(deck.Feet.Y,0) && bus.Count<Intent>()==0,"release descends onto ground on foot");
    }

    private static void GripGuards()
    {
        var bus=new Bus();
        var deck=new GripDeck { Road=0,Present=false,Velocity=new Vec(2.6f,0,0)};
        using var walker=StartGrip(deck,bus);
        Test(walker.GripOffer==default,"passing truck cannot snatch the actor");
        deck.Velocity=default;
        deck.Origin=new Vec(0,0,.40f);
        bus.Tick(100);
        Test(walker.GripOffer==default,"hand range checked independently of surface identity");
        deck.Origin=default;
        bus.Tick(100);
        deck.Velocity=new Vec(8,0,0);
        bus.Emit(new GripHold(true));
        bus.Tick();
        Test(bus.Last<LocalPose>().Value.Grip==default,"fresh speed check overrides a stale offer");
        void Grab()
        {
            deck.Velocity=default;
            bus.Emit(new GripHold(false));
            bus.Tick(100);
            bus.Emit(new GripHold(true));
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.Grip==deck.Point,"eligible new press");
        }
        Grab();
        deck.Velocity=new Vec(3,0,0);
        bus.Tick(70);
        Test(bus.Count<GripReleased>()==1,"measured acceleration breaks the grip");
        Grab();
        bus.Tick(340);
        Test(bus.Count<GripReleased>()==2,"missing hold heartbeat");
        Grab();
        walker.Suspend();
        walker.Resume();
        Test(bus.Count<GripReleased>()==3,"lost focus");
        Grab();
        bus.Emit(new Decision(new Request(1,2,1,new Intent(ActionKind.TakeHook,T1)),true,""));
        bus.Tick();
        Test(bus.Count<GripReleased>()==4 && bus.Last<LocalPose>().Value.Carrying,
            "a hook cannot share bracing hands");
        bus.Emit(new Intent(ActionKind.CancelHook,T1));
        Grab();
        bus.Emit(View with { Truck=T1 with {Generation=2} });
        bus.Tick();
        Test(bus.Count<GripReleased>()==5 && !walker.ResolveGrip(deck.Point,out _,out _,out _),
            "new generation cannot reuse contact on the old body");
    }

    private static void GripTransfer()
    {
        var bus=new Bus();
        var deck=new GripDeck {Road=0,Present=false,Velocity=new Vec(8,0,0)};
        using var walker=StartGrip(deck,bus);
        deck.Present=true;
        bus.Tick(100);
        Test(walker.GripOffer==deck.Point,"relative speed gates same-truck braces");
        bus.Emit(new GripHold(true));
        for (int i=1;i<=12;i++)
        {
            deck.Origin=new Vec(i*.16f,0,0);
            deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(i*.02f,0,0);
            bus.Emit(new GripHold(true));
            walker.FixedSupport();
            bus.Tick();
            var p=bus.Last<LocalPose>().Value;
            Test(p.Grip.Truck==T1 && p.Support.Truck==T1 && !p.Hanging &&
                FootMath.DistanceSquared(p.Position,deck.Origin)<.00001f,"deck and rail carry the rider once");
        }
        bus.Emit(new GripHold(false));
        bus.Tick();
        Test(bus.Last<LocalPose>().Value.Support.Truck==T1 && bus.Count<SupportReleased>()==0 &&
            bus.Count<GripReleased>()==1,"release hands while keeping feet on the same vehicle");
        bus.Emit(new CrouchToggle());
        bus.Tick(100);
        Test(walker.GripOffer==deck.Point,"lowered hand range while crouching");
        bus.Emit(new GripHold(true));
        bus.Tick();
        Test(bus.Last<LocalPose>().Value is {Crouched:true,Hanging:false} &&
            bus.Last<LocalPose>().Value.Grip!=default,"crouch and grip are compatible");
    }

    private static void GripLanding()
    {
        foreach (bool blocked in new[]{false,true})
        {
            var bus=new Bus();
            var deck=new GripDeck {Road=0,Present=false,Part=GripPart.Ladder,Panel=new Vec(0,2.6f,.34f)};
            using var walker=StartGrip(deck,bus);
            deck.Axes=new WalkAxes(0,0,0,false,true);
            for (int i=0;i<12;i++) bus.Tick();
            bus.Emit(new GripHold(true));
            bus.Tick();
            var p=bus.Last<LocalPose>().Value;
            Test(p.Hanging,"suspended before transfer");
            deck.Axes=default;
            if (blocked)
            {
                deck.Clear=v=>v.X<=.04f;
                deck.Origin=new Vec(.40f,0,0);
            }
            else deck.Road=p.Position.Y;
            walker.FixedSupport();
            bus.Tick();
            Test(!bus.Last<LocalPose>().Value.Hanging && deck.Feet.X==0 && bus.Count<GripReleased>()==1 &&
                walker.Grounded!=blocked,"solid ground takes the weight, occupied space breaks the grip");
        }
    }

    private static void GripPeer()
    {
        var deck=new GripDeck {Road=0,Present=false,Panel=new Vec(0,2.60f,.34f)};
        var bus=new Bus();
        using var walker=new WalkerModule(deck);
        walker.Bind(bus);
        Pose visible=default;
        walker.PrepareEquipment=(_,pose)=>visible=pose;
        bus.Emit(View);
        bus.Emit(new CrewState(1,Mode.Walking,T1,T1,-1,default));
        var peer=new Pose(1,deck.Sample.Hang,0,0,false) {Grip=deck.Point,Hanging=true};
        bus.Emit(new RemotePose(peer with { Position=new Vec(0,0,30) }));
        bus.Tick();
        Test(!visible.Hanging,"remote grip cannot reach across an unrelated world location");
        bus.Emit(new RemotePose(peer with {Crouched=true}));
        bus.Tick();
        Test(!visible.Hanging,"remote cannot combine hanging with crouch");
        bus.Emit(new RemotePose(peer));
        bus.Tick();
        deck.Origin=new Vec(.92f,.15f,0);
        deck.Attitude=System.Numerics.Quaternion.CreateFromYawPitchRoll(.8f,.15f,0);
        bus.Tick();
        Test(visible.Hanging && visible.Position==deck.Sample.Hang && Near(visible.Yaw,deck.Sample.Facing),
            "peer hand and body stay aligned on a turning truck between packets");
        bus.Emit(new TruckLost(T1));
        bus.Tick();
        Test(!visible.Hanging && visible.Grip==default,"lost peer carrier cannot render an attachment");
    }
}
