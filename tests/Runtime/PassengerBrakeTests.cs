using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;

internal static partial class Program
{
    private sealed class CabAnchor
    {
        public string name="root";
        public Vector3 position;
        public object gameObject=>new {activeInHierarchy=true};
        public CabAnchor[] children=System.Array.Empty<CabAnchor>();
        public int childCount=>children.Length;
        public CabAnchor GetChild(int index)=>children[index];
        public Vector3 InverseTransformPoint(Vector3 point)=>point;
    }

    private static void PassengerBrakeTests()
    {
        var inherited=CrewSettings.Parse("{\"Controls\":{\"Use\":\"Z\",\"View\":\"G\",\"Menu\":\"J\"}}");
        var old=new ContextInput(inherited);
        Assert(!old.Bound(LocalButton.Grip) && !old.Bound(LocalButton.PassengerBrake) && !old.Bound(LocalButton.BedSit) &&
            old.Bound(LocalButton.Use) && old.Bound(LocalButton.View) && old.Bound(LocalButton.Menu),
            "an old custom binding wins over each added rider shortcut");
        var keys=new HashSet<string>();
        using var session=new GameSession(new CrewSettings(),new GameWorld(),_=>true,keys.Contains,_=>{},
            bus=>bus.Register<ISeatPort>(new MapSeat()));
        Live.Set(session,"world",new World(Runner,1,true,true));
        Live.Call(session,"Begin",0L,1);
        var bus=session.Host.Bus;
        var home=new Truck(10,1);
        var truck=new Truck(11,1);
        var rider=new CrewState(1,Mode.Riding,home,truck,1,default);
        var me=new CrewState(1,Mode.Driving,home,home,0,default);
        var walking=me with {Mode=Mode.Walking,Seat=-1};
        var profile=new CabAnchor
        {
            children=(from z in new[]{.21f,-.69f} from x in new[]{-.45f,.45f}
                select new CabAnchor {name="Seat",position=new(x,.8f,z)}).ToArray()
        };
        bus.Track(truck,new {transform=profile});
        bus.Track(home,Local.vehicleBase);
        bus.Emit(new TruckView(truck,2,new(1.6f,0,0),0));
        bus.Emit(new TruckView(home,1,default,0));
        bus.Emit(new CrewState(2,Mode.Driving,truck,truck,0,default));
        bus.Emit(me);
        Live.Call(session,"Resume");
        long now=0;
        void Step(params string[] held)
        {
            keys.Clear(); keys.UnionWith(held);
            Live.Set(session,"last",now+=20);
            Live.Call(session,"BeforeFrame",true);
            Live.Call(session,"AfterFrame",true);
        }
        var changes=new List<BrakeHold>();
        var grips=new List<GripHold>();
        int toggles=0;
        bus.On<BrakeHold>(changes.Add);
        bus.On<GripHold>(grips.Add);
        bus.On<BedToggle>(_=>toggles++);
        Step(); Step("gKey","jKey","zKey");
        Assert(changes.Count==0 && grips.Count==0 && toggles==0 && session.BrakePrompt=="",
            "driver ignores passenger brake, seating and grip controls");
        for(int i=1;i<=3;i++)
        {
            changes.Clear();
            bus.Emit(rider with {Seat=i});
            Step("gKey"); Step();
            Assert(changes.Count==0 && session.BrakePrompt.Contains("Hold G"),"boarding cannot inherit a held G");
            for(int k=0;k<12;k++) Step("gKey");
            Step(); Step();
            Assert(changes.Count==4 && changes.Take(3).All(h=>h.Held) && !changes[^1].Held &&
                changes.All(h=>h.Truck==truck && h.Seat==i && h.Sequence>0) &&
                changes.Zip(changes.Skip(1)).All(pair=>pair.First.Sequence<pair.Second.Sequence),
                "each confirmed rider sends an immediate press, 100 ms refreshes and one release");
        }
        changes.Clear();
        Step("gKey"); Step(); Step();
        Assert(changes.Count==2 && changes[0].Held && !changes[1].Held,"one-tick brake taps are not debounced away");
        changes.Clear();
        Step("leftCtrlKey","gKey"); Step("gKey"); Step();
        Assert(changes.Count==0,"Ctrl+G cannot brake on modifier release");
        Step("gKey"); Step("qKey","gKey"); Step("gKey"); Step("gKey");
        Assert(changes.Count==2 && !changes[^1].Held && !session.Picker.Open,"Q releases G once and consumes its held edge");
        Step(); Step("gKey");
        Live.Call(session,"Pause",false);
        Live.Call(session,"Resume");
        Step("gKey"); Step("gKey");
        Assert(changes.Count==4 && !changes[^1].Held,"focus loss ends a hold before the next packet");
        Step(); Step("gKey");
        bus.Emit(walking);
        Step("gKey");
        Assert(changes.Count==6 && !changes[^1].Held && changes[^1].Seat==3 && session.BrakePrompt=="",
            "exiting releases the old seat and cannot operate a pedestrian brake");
        var handle=new GripContact(truck,GripPart.RollBar,new(1,1,0),new(1,0,0));
        var available=handle;
        session.GripTarget=()=>available;
        session.CanSitOnBed=()=>true;
        void StationaryHud(string activity,string control)
        {
            var lines=session.Lines();
            Assert(lines.Any(l=>l.Contains(" /   "+activity+" ") && l.Contains("F9 help")) &&
                lines.Any(l=>l.Contains(control)) && lines.Any(l=>l.Contains("person")) &&
                !lines.Any(l=>l.Contains("WASD walk") || l.Contains("nearby door or hook")),
                activity+" shows the current action, camera and help without idle walking instructions");
        }
        Step(); Step("zKey"); Step("zKey");
        Assert(grips.Count==2 && grips.All(g=>g.Held) && session.GripPrompt.Contains("roll bar"),
            "Z asks for the measured grip each frame with no E shortcut");
        Assert(session.Lines().Any(l=>l.Contains("WASD walk")),"a pending grip keeps walking hints");
        bus.Emit(new LocalPose(new Pose(1,default,0,0,false){Grip=handle}));
        available=default;
        Step("zKey");
        Assert(grips[^1].Held && session.GripPrompt.Contains("Release Z") && session.BedPrompt=="",
            "existing grip enables release even after the approach offer disappears");
        StationaryHud("Holding on","Release Z");
        var roof=handle with {Part=GripPart.RoofEdge};
        bus.Emit(new LocalPose(new Pose(1,default,0,0,false){Grip=roof,Hanging=true}));
        StationaryHud("Hanging","Release Z");
        Live.Set(session,"displayed",new Intent(ActionKind.Board,truck,1));
        Assert(session.Lines().Contains("E   ride with P2"),"an actual boarding offer survives the grip heading");
        Live.Set(session,"displayed",null);
        bus.Emit(new GripReleased(1,roof,default));
        Assert(session.Lines().Any(l=>l.Contains("WASD walk")) &&
            session.Lines().Any(l=>l.Contains("nearby door or hook")),"letting go restores idle prompts");
        available=handle;
        Step("zKey"); Step("zKey");
        Assert(grips.Count==4 && !grips[^1].Held,"a lost grip cannot reattach from a stale key");
        Step(); Step("zKey"); Step();
        Assert(grips.Count==6 && !grips[^1].Held,"fresh grab and let-go are independent of cabin boarding");
        Step("leftCtrlKey","jKey"); Step("jKey"); Step();
        Assert(toggles==0 && session.BedPrompt.Contains("sit"),"Ctrl+J stays a boarding shortcut");
        Step("jKey"); Step("jKey"); Step();
        Assert(toggles==1,"J requests one seated transition per press");
        bus.Emit(new LocalPose(new Pose(1,default,0,0,false){BedSeated=true}));
        session.CanSitOnBed=()=>false;
        Assert(session.BedPrompt.Contains("stand"),"a seated rider still has stand after moving off the original point");
        StationaryHud("Seated in truck bed","J   stand up");
        Step("jKey"); Step(); Step("jKey"); Step();
        Assert(toggles==3,"only fresh stand requests are sent");
        bus.Emit(me);
        Assert(session.BedPrompt=="" && session.GripPrompt=="","driving has no rider hints");

        var seats=session.Host.Module<SeatModule>();
        bus.Emit(new CrewState(2,Mode.Riding,truck,home,1,default));
        bus.Emit(new BrakeState(2,new BrakeHold(home,1,1,true)));
        object input=NetworkInputData.Standard;
        Assert(seats.MergePassengerBrake(home,input,5) && input is NetworkInputData sample &&
            sample.Buttons.Mask==3 && sample.Throttle==.4f && sample.Steering==.73f,
            "the owner adds stock ParkingBrake without clearing native lights, throttle or steering");
        bus.Emit(new BrakeState(2,new BrakeHold(home,1,2,false)));
        Assert(!seats.MergePassengerBrake(home,input,6) && ((NetworkInputData)input).Buttons.Mask==3,
            "releasing never clears an independently active brake");
        object fresh=NetworkInputData.Standard;
        Assert(!seats.MergePassengerBrake(home,fresh,7) && ((NetworkInputData)fresh).Buttons.Mask==2,
            "the next fresh native sample stays clear");
    }
}
