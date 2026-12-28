#nullable enable
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;

internal static partial class Spec
{
    private sealed class CabNode
    {
        public string name="root";
        public Vector3 position=new(15,2,-12);
        public List<CabNode> parts=new();
        public int childCount=>parts.Count;
        public int visits;
        public CabNode GetChild(int i) { visits++; return parts[i]; }
        public bool enabled=true;
        public object gameObject=>new { activeInHierarchy=enabled };
        public Vector3 InverseTransformPoint(Vector3 p)=>new(p.x-position.x,p.y-position.y,p.z-position.z);
        public void AddPair(string label,float x,float y,float z)
        {
            foreach(int sign in new[]{-1,1})
                parts.Add(new CabNode {name=label, position=new(position.x+sign*x,position.y+y,position.z+z)});
        }
    }

    private static CabNode FourSeats()
    {
        var root=new CabNode();
        root.AddPair("Front Seat",.48f,.80f,.32f);
        root.AddPair("Rear_Seat",.45f,.86f,-.61f);
        root.AddPair("Door_Rear",.92f,.65f,-.62f);
        return root;
    }

    private static void CapacityTests()
    {
        PassengerBrakeSources();
        EarlyPassengerSnapshot();
        var root=FourSeats();
        CabinLayout Layout() => CabinLayout.Read(T1,new {transform=root},SeatLayout.Standard);
        var layout=Layout();
        Check(layout.Slots.Length==4 && layout.Basis=="seats" && layout.Complete &&
            layout.Slots.Select(x=>x.LocalPosition).Distinct().Count()==4 &&
            layout.Slots.Select(x=>x.LocalView).Distinct().Count()==4 &&
            layout.Slots[2].LocalDoor.X is >-.93f and <-.91f && layout.Slots[3].LocalDoor.Z<-.6f,
            "four distinct local seats, measured rear doors and four views on an offset truck");
        foreach(var slot in layout.Slots.Where(s=>s.Seat>=2))
        {
            var view=new HoodLook();
            view.Configure(true,1.05f,.25f,default,60,30,15,300);
            view.RearWindow(slot);
            var hood=new System.Numerics.Vector3(0,1.40f,1.13f);
            var eye=hood+view.Offset(hood,.02f);
            Check(eye.X*slot.LocalDoor.X>1 && eye.Y>=slot.LocalView.Y &&
                System.MathF.Abs(eye.Z-slot.LocalDoor.Z)<.001f,"each rear passenger looks along their own side from the measured row");
        }
        root.parts[3].enabled=false;
        Check(Layout().Slots.Length==2,"inactive rear trim cannot grant an extra seat");
        root.parts[3].enabled=true;
        root.parts[3].name="Seat Belt";
        Check(Layout().Slots.Length==2,"a strap is not evidence of a rear bench");
        root=new CabNode();
        root.AddPair("Front Door",1,.85f,.25f);
        root.AddPair("Rear Door",1,.85f,-.66f);
        root.AddPair("Window",.97f,1.36f,.25f);
        root.AddPair("Rear Cargo Window",.97f,1.36f,-.66f);
        Check(Layout().Slots.Length==2,"rear panels and cargo glass do not establish a cabin");
        root.AddPair("Rear Window",.97f,1.36f,-.66f);
        Check(Layout().Slots.Length==4 && Layout().Basis=="doors+glass","matched side doors and row windows establish two rows");
        root=FourSeats();
        root.parts[2].position=new(float.NaN,0,0);
        Check(Layout().Slots.Length==2,"unmeasurable rear anchor cannot extend the roster");
        root=FourSeats();
        for(int i=0;i<770;i++) root.parts.Add(new CabNode());
        Check(Layout().Slots.Length==2 && !Layout().Complete,"an incomplete active hierarchy stays conservative");

        // A stock hierarchy had 2,830 transforms but only 307 active.
        // Simulate the unused trim catalogue first, ahead of the real seats.
        var unmounted=new CabNode {enabled=false};
        for(int i=0;i<2522;i++) unmounted.parts.Add(new CabNode());
        root=FourSeats();
        root.parts.Insert(0,unmounted);
        for(int i=0;i<300;i++) root.parts.Add(new CabNode());
        var visible=Layout();
        Check(visible.Complete && visible.Slots.Length==4 && unmounted.visits==0,
            "parked trim subtrees do not consume the active hierarchy or seat budget");
        root.enabled=false;
        var unavailable=Layout();
        Check(!unavailable.Complete && unavailable.Slots.Length==2 && unavailable.Evidence.Length==0,
            "an inactive root contributes no measured layout");
        root=new CabNode();
        root.AddPair("Driver chair",.44f,.84f,.25f);
        var hidden=new CabNode { enabled=false };
        hidden.AddPair("Rear chair",.42f,.84f,-.66f);
        root.parts.Add(hidden);
        Check(Layout().Slots.Length==2 && hidden.visits==0,"inactive parents suppress otherwise plausible rear anchors");
        hidden.enabled=true;
        Check(Layout().Slots.Length==4,"paired cabin chairs are seat anchors");
        hidden.parts[1].name="Cargo rear chair";
        Check(Layout().Slots.Length==2,"cargo upgrades cannot complete the rear row");
        root=new CabNode();
        root.AddPair("front door",.98f,.71f,.28f);
        root.AddPair("rear door",.98f,.71f,-.62f);
        root.AddPair("door_glass",.94f,1.26f,.27f);
        root.AddPair("side-glass",.94f,1.26f,-.62f);
        Check(Layout().Slots.Length==4,"side glass and separate matched door panels establish each row");
        root.parts[7].position=root.parts[7].position with { z=root.parts[7].position.z+.16f };
        root.parts[3].position=root.parts[3].position with { z=root.parts[3].position.z-.16f };
        Check(Layout().Slots.Length==2,"both right and left windows must match the corresponding door panels");
        root=new CabNode();
        root.AddPair("door_glass",1.1f,1.26f,.28f);
        root.AddPair("door_glass",1.1f,1.26f,-.62f);
        Check(Layout().Basis=="front","glass alone is not a complete pair of doors");
        root=FourSeats();
        for(int i=0;i<4096;i++) root.parts.Add(new CabNode {enabled=false});
        Check(Layout().Slots.Length==2 && !Layout().Complete,"bound even a pathological list of inactive siblings");

        var third=new Truck(103,1);
        var fourth=new Truck(104,1);
        using var bus=new CrewBus(new Frame(1,2,false,0,.02f));
        using var seats=new SeatModule();
        var port=new FakePort {Home=T2};
        bus.Register<ISeatPort>(port);
        var measured=FourSeats();
        measured.parts.Insert(0,unmounted);
        bus.Track(T1,new {transform=measured});
        seats.Bind(bus);
        var slots=new List<CabinSeat>();
        var poses=new List<SeatPose>();
        var outbound=new List<Intent>();
        bus.On<CabinSeat>(slots.Add);
        bus.On<SeatPose>(poses.Add);
        bus.On<Intent>(outbound.Add);
        bus.Emit(Truck1); bus.Emit(Truck1); bus.Emit(Truck2);
        Check(measured.visits==measured.parts.Count && unmounted.visits==0,
            "subsequent truck observations reuse the original scan for this generation");
        bus.Emit(new TruckView(third,3,new(7,0,0),0));
        bus.Emit(new TruckView(fourth,4,new(9,0,0),0));
        bus.Emit(Driver);
        bus.Emit(Walk with {Position=new(-1.3f,0,-.61f)});
        bus.Emit(new CrewState(3,Mode.Riding,third,T1,1,default));
        bus.Emit(new CrewState(4,Mode.Riding,fourth,T1,3,default));
        Check(slots.Count(s=>s.Truck==T1)==4 && seats.Capacity(T2)==2,
            "one roster per vehicle generation independent of a nearby small truck");
        var choices=new List<Intent>();
        seats.CollectDoors(choices);
        var left=choices.Single();
        Check(left.Seat==2 && left.Truck==T1 && left.Target.World.X<0,
            "last remaining rear-left slot alone offers boarding");
        seats.DoorClearance=(_,_,_)=>false;
        choices.Clear();
        seats.CollectDoors(choices);
        Check(choices.Count==0 && !seats.UseDoor(left),"a blocked rear door hides the prompt and rejects an old offer");
        bus.Emit(new Input(ActionKind.Board,true));
        Check(outbound.Count==0,"a legacy shortcut cannot bypass rear door clearance");
        seats.DoorClearance=null;
        var fourthRider=new CrewState(4,Mode.Riding,fourth,T1,2,default);
        bus.Emit(fourthRider);
        Check(!seats.UseDoor(left) && outbound.Count==0,"a rival occupying the proposed slot cannot redirect E");
        bus.Emit(fourthRider with {Seat=3});
        Check(seats.UseDoor(left) && outbound.Single()==new Intent(ActionKind.Board,T1,2),
            "a free measured rear seat produces the exact boarding request");
        bus.Emit(Ride with {Seat=2});
        bus.Advance(bus.Current with {NowMs=20});
        Check(poses.Where(x=>x.Truck==T1).Select(x=>x.Seat).OrderBy(x=>x).SequenceEqual(new[]{0,1,2,3}) &&
            poses.Select(x=>x.World).Distinct().Count()==4 && seats.SuppressDriving,
            "each logical occupant gets its own pose and a passenger parks its home truck");
        Check(seats.Occupancy(T1)?.ToString()=="Driver P1   /   Front P3   /   Rear left P2   /   Rear right P4",
            "four seat labels agree with the occupied positions");
        bus.Emit(new ExitCheck(T1,2,false,default));
        bus.Emit(new ExitCheck(T1,3,true,new Vec(1,0,-.6f)));
        Check(seats.CanExit==false,"clear right rear door does not authorize a blocked left rear exit");
        bus.Emit(Driver with {Mode=Mode.Walking,Seat=-1});
        bus.Emit(new MemberLeft(3,third));
        Check(seats.Occupancy(T1)?.ToString()=="Driver P1 away   /   Front empty   /   Rear left P2   /   Rear right P4",
            "driver exit and one disconnect preserve the other passengers");
        bus.Emit(new ExitCheck(T1,2,true,new Vec(-1,0,-.6f)));
        Check(seats.CanExit==true,"driver stepping away cannot strand a passenger");
        var newer=T1 with {Generation=2};
        bus.Track(newer,new {transform=new CabNode()});
        bus.Emit(Truck1 with {Truck=newer});
        Check(seats.Capacity(T1)==0 && seats.Capacity(newer)==2 &&
            outbound.Count(i=>i.Kind==ActionKind.ReturnHome)==1,"replacement remeasures capacity and recovers a lost rear seat once");
    }

    private static void EarlyPassengerSnapshot()
    {
        for(int trial=0;trial<5;trial++)
        {
            using var bus=new CrewBus(new Frame(1,9,false,0,.02f));
            using var seats=new SeatModule();
            bus.Register<ISeatPort>(new FakePort {Home=T2});
            seats.Bind(bus);
            var poses=new List<SeatPose>();
            bus.On<SeatPose>(poses.Add);
            var rider=Ride with {Seat=trial==0 ? 1 : 2};
            bus.Emit(rider);
            if(trial==2) bus.Emit(Walk);
            if(trial==3) bus.Emit(new MemberLeft(rider.Player,rider.Home));
            if(trial==4) seats.ForgetTruck(T1);
            bus.Emit(Truck1);
            bus.Advance(bus.Current with {NowMs=20});
            Check(poses.Count==(trial==0 ? 1 : 0),"early seat waits for its own available row");
            poses.Clear();
            bus.Track(T1,new {transform=FourSeats()});
            bus.Emit(Truck1);
            bus.Advance(bus.Current with {NowMs=40});
            Check(trial<2 ? poses.Count==1 && poses[0].Seat==rider.Seat : poses.Count==0,
                "late cabin geometry admits only a still-current passenger snapshot");
        }
    }

    private struct TestButtons
    {
        public int Mask;
        public readonly bool IsSet(int bit) => (Mask&(1<<bit))!=0;
        public void Set(int bit,bool down) => Mask=down ? Mask|(1<<bit) : Mask&~(1<<bit);
    }
    private struct Outgoing
    {
        public enum VehicleButtons { ParkingBrake=7 }
        public TestButtons Buttons;
        public float Brake,Throttle;
    }

    private static void PassengerBrakeSources()
    {
        var third=new Truck(103,1);
        var fourth=new Truck(104,1);
        using var bus=new CrewBus(new Frame(2,1,true,10,.02f));
        using var seats=new SeatModule();
        var port=new FakePort {Home=T1};
        bus.Register<ISeatPort>(port);
        bus.Track(T1,new {transform=FourSeats()});
        seats.Bind(bus);
        bus.Emit(Truck1); bus.Emit(Truck2);
        bus.Emit(new TruckView(third,3,default,0));
        bus.Emit(new TruckView(fourth,4,default,0));
        bus.Emit(Driver);
        bus.Emit(Ride);
        bus.Emit(Ride with {Player=3,Home=third,Seat=2});
        bus.Emit(Ride with {Player=4,Home=fourth,Seat=3});
        void Hold(int id,int seat,uint sequence,bool held) =>
            bus.Emit(new BrakeState(id,new BrakeHold(T1,seat,sequence,held)));
        bool Merge(int before,int after,long clock)
        {
            object sample=new Outgoing {Buttons=new TestButtons {Mask=before},Brake=.2f,Throttle=.6f};
            bool applied=seats.MergePassengerBrake(T1,sample,clock);
            Check(sample is Outgoing data && data.Buttons.Mask==after && data.Brake==.2f && data.Throttle==.6f,
                "parking OR preserves all native axes and unrelated buttons");
            return applied;
        }
        Hold(3,1,1,true); Hold(1,0,1,true); Hold(2,1,0,true);
        Check(!Merge(10,10,10),"wrong seat, driver and zero sequence requests cannot add the passenger bit");
        Hold(2,1,1,true); Hold(3,2,1,true); Hold(4,3,1,true);
        Check(Merge(10,138,10) && Merge(138,138,10) && seats.BrakeSources.Contains("P2 + P3 + P4"),
            "three cabin sources stack on the native owner without toggling an active driver brake");
        Hold(2,1,2,false); Hold(2,1,1,true);
        Check(Merge(2,130,11) && !seats.BrakeSources.Contains("P2"),"old holds cannot undo a newer release");
        bus.Emit(new MemberLeft(3,third));
        Check(Merge(2,130,11) && seats.BrakeSources=="Handbrake   P4",
            "a disconnection does not cancel the remaining operator");
        bus.Advance(bus.Current with {NowMs=210});
        Hold(4,3,2,true);
        bus.Advance(bus.Current with {NowMs=559});
        Check(Merge(34,162,559),"renewal holds until the last valid millisecond");
        bus.Advance(bus.Current with {NowMs=560});
        Check(!Merge(34,34,560) && !Merge(162,162,560) && seats.BrakeSources=="",
            "lost key-up expires on the next sample and preserves any driver's own parking bit");
        Hold(4,3,3,true);
        bus.Emit(Ride with {Player=4,Home=fourth,Seat=2});
        bus.Emit(Ride with {Player=4,Home=fourth,Seat=3});
        Check(!Merge(2,2,561),"a returning passenger needs a new hold");
        Hold(4,3,4,true);
        bus.Emit(Driver with {Mode=Mode.Walking,Seat=-1});
        Check(!Merge(130,130,562) && port.Brake==ParkingBrake.ExternallyEngaged,
            "stepping out retains native parking regardless of a passenger's brake");
        bus.Emit(Driver);
        bus.Forget(T1);
        Check(!Merge(2,2,563) && seats.BrakeSources=="","truck loss erases all contributions");
    }
}
