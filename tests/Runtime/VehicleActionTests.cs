using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.VehicleActions;

// Synthetic controls and receipts. Native button binding, charge timing and
// vehicle reactions still need two-role observation in the loaded game.
internal static partial class VehicleActionTests
{
    private static int checks;
    private static void Check(bool pass,string reason)
    {
        if (!pass) throw new InvalidOperationException(reason);
        checks++;
    }

    private sealed class Port : IRepairPort, IDisposable
    {
        internal readonly CrewBus Bus;
        internal readonly Repairs Repair;
        internal readonly List<ToolUse> Requests = new();
        internal readonly List<ToolOutcome> Outcomes = new();
        internal readonly List<string> Notices = new();
        internal RepairChoice Current;
        internal Stock State = new(2,2,50);
        internal bool Readable=true, Eligible=true, Throws, Blocked;
        internal int Presses;
        internal readonly int Me;
        internal Port(int me=1)
        {
            Me=me;
            Bus=new CrewBus(new Frame(1,me,me==1,0,.016f),(_,text)=>Notices.Add(text));
            var kit=new ToolUse(new Truck((uint)(me*10),1),new Truck((uint)((3-me)*10),2),
                81,new Vec(1,1.06f,0),new Vec(1,1,1));
            Current=new RepairChoice(kit,3-me,State,new object(),new object());
            Repair=new Repairs(Bus,this);
            Bus.On<ToolUse>(Requests.Add);
            Bus.On<ToolGrant>(Repair.Grant);
            Bus.On<ToolOutcome>(Outcomes.Add);
            Bus.On<Frame>(Repair.Tick);
        }
        internal ToolGrant Grant => new(Me,21,Requests[^1]);
        internal void Advance(long ms) => Bus.Advance(Bus.Current with { NowMs=Bus.Current.NowMs+ms });
        public bool Choose(out RepairChoice choice)
        {
            choice=Current with { Before=State };
            return Eligible;
        }
        public bool Read(ToolUse use,out Stock stock)
        {
            stock=State;
            return Readable;
        }
        public bool Press(RepairChoice choice)
        {
            if (Blocked) return false;
            Presses++;
            Check(!Repair.Begin(),"no nested submission in stock callback");
            if (Throws) throw new InvalidOperationException();
            return true;
        }
        public void Dispose() => Bus.Dispose();
    }

    private static void Roles(int me)
    {
        using var p=new Port(me);
        var r=p.Repair;
        Check(r.Ready && r.Prompt.Contains($"P{3-me}") && r.Prompt.Contains("2 kits"),"show actor stock and chosen truck");
        Check(r.Begin() && !r.Begin() && p.Requests.Count==1 && p.Requests[0].Inventory.NetworkId==me*10 &&
            p.Requests[0].Target.NetworkId==(3-me)*10 && p.Requests[0].Attempt==1 && p.Presses==0,
            "separate owner, target, kit and attempt");
        var old=p.Grant;
        r.Cancel();
        Check(p.Outcomes[^1].Status==ToolStatus.Cancelled && r.Begin() && p.Grant.Value.Attempt==2,
            "cancel and try again with a fresh identifier");
        p.Bus.Emit(old);
        p.Bus.Emit(p.Grant with { Player=3-me });
        p.Bus.Emit(p.Grant with { Sequence=0 });
        p.Bus.Emit(p.Grant with { Value=p.Grant.Value with { Item=90 } });
        Check(p.Presses==0,"late, wrong-player and unrelated grants ignored");
        p.Bus.Emit(p.Grant);
        p.Bus.Emit(p.Grant);
        r.Cancel();
        Check(p.Presses==1 && !r.Ready && p.Outcomes[^1].Status==ToolStatus.Pending,"stock button pressed once");
        p.State=me==1 ? p.State with { Available=1 } : p.State with { Damage=15 };
        p.Advance(200);
        Check(!r.Ready && p.Outcomes[^1].Status==ToolStatus.Pending,"one partial readback never suffices");
        p.State=new Stock(2,1,15);
        p.Advance(250);
        Check(p.Outcomes[^1]==new ToolOutcome(me,21,p.Requests[^1],ToolStatus.Applied,1,15),
            "one matching charge and lower target damage in either order");
        p.Bus.Emit(p.Grant);
        Check(p.Presses==1 && r.Ready,"old response after reconciliation has no effect");
    }

    private static void Changes()
    {
        using var p=new Port();
        foreach (var invalid in new[] { new Stock(0,0,2),new Stock(1,2,34),new Stock(1,1,0),
            new Stock(1,1,float.NaN),new Stock(1,1,-1),new Stock(1,0,55) })
        {
            p.State=invalid;
            Check(!p.Repair.Begin() && p.Requests.Count==0,"healthy, empty or malformed stock");
        }
        p.State=new Stock(2,2,50);
        var original=p.Current;
        foreach (Action change in new Action[] {
            ()=>p.Eligible=false, ()=>p.State=new Stock(2,1,50), ()=>p.State=new Stock(2,2,35),
            ()=>p.Current=original with { Button=new object() }, ()=>p.Current=original with { Screen=new object() },
            ()=>p.Current=original with { Use=original.Use with { Target=new Truck(20,3) } },
            ()=>p.Current=original with { Use=original.Use with { Origin=new Vec(1,1.55f,0) } },
            ()=>p.Current=original with { Use=original.Use with { Contact=new Vec(1,1,2) } } })
        {
            Check(p.Repair.Begin(),"valid selection");
            change();
            p.Bus.Emit(p.Grant);
            Check(p.Presses==0 && p.Outcomes[^1].Status==ToolStatus.Rejected,"granted after context changed");
            p.Eligible=true;
            p.State=new Stock(2,2,50);
            p.Current=original;
        }
        p.Repair.Begin();
        p.Repair.Lost(p.Current.Use.Target);
        p.Bus.Emit(p.Grant);
        Check(p.Presses==0 && p.Outcomes[^1].Status==ToolStatus.Cancelled,"despawn before grant");
        p.Repair.Begin();
        p.Advance(2500);
        p.Bus.Emit(p.Grant);
        Check(p.Presses==0 && p.Notices[^1].Contains("timed out"),"dropped response expires visibly");
        p.Blocked=true;
        p.Repair.Begin();
        p.Bus.Emit(p.Grant);
        Check(p.Presses==0 && p.Outcomes[^1].Status==ToolStatus.Rejected,"simultaneous native input wins");
        p.Blocked=false;
        p.Throws=true;
        p.Repair.Begin();
        p.Bus.Emit(p.Grant);
        p.Advance(5000);
        Check(!p.Repair.Begin() && p.Presses==1 && p.Outcomes[^1].Status==ToolStatus.Uncertain,
            "exception after submission keeps original attempt locked");
        p.State=new Stock(2,0,0);
        p.Advance(500);
        Check(p.Outcomes[^1].Status==ToolStatus.Uncertain,"two charges never count as a pass");
        p.State=new Stock(2,1,0);
        p.Advance(500);
        Check(p.Presses==1 && p.Outcomes[^1].Status==ToolStatus.Applied,"reconcile without re-submitting");

        using var delayed=new Port(2);
        delayed.Repair.Begin();
        delayed.Bus.Emit(delayed.Grant);
        delayed.Readable=false;
        delayed.Advance(4000);
        delayed.Advance(30000);
        Check(!delayed.Repair.Begin() && delayed.Presses==1 && delayed.Outcomes.Count==2 &&
            delayed.Outcomes[^1].Status==ToolStatus.Uncertain,"lost outcome stays locked and reports once");
    }

    private static void Simultaneous()
    {
        using var a=new Port();
        using var b=new Port(2);
        a.Repair.Begin();
        b.Repair.Begin();
        a.Bus.Emit(b.Grant);
        b.Bus.Emit(a.Grant);
        Check(a.Presses+b.Presses==0,"same host sequence cannot spend a different actor's kit");
        a.Bus.Emit(a.Grant);
        b.Bus.Emit(b.Grant);
        a.State=new Stock(2,1,1);
        b.State=new Stock(2,1,15);
        a.Advance(30);
        b.Advance(100);
        Check(a.Presses==1 && b.Presses==1 && a.Outcomes[^1].Status==ToolStatus.Applied &&
            b.Outcomes[^1].Status==ToolStatus.Applied,"simultaneous distinct inventories and targets");
    }

    private sealed class Button
    {
        public bool isActiveAndEnabled=true;
        public bool Allowed=true;
        public bool IsInteractable()=>Allowed;
    }

    private static void Buttons()
    {
        var owner=new object();
        var car=new object();
        var other=new object();
        var button=new Button();
        object Row(object root,object tracked) => new { Button=button,
            WorldTrackingRectTransform=new { trackedObjectRoot=root,transformToTrack=tracked } };
        object Select(params object[] rows) => NativeRepair.EnabledButton(
            new { contextUICarRepair=new { CarRepairButtons=rows } },car,owner);
        Check(Select(Row(other,other),Row(owner,car))==button,"target may be the second UI button");
        Check(Select(Row(other,car))==null && Select(Row(owner,other))==null,"mismatched roots excluded");
        Check(Select(Row(owner,car),Row(owner,car))==null,"ambiguous controls excluded");
        button.Allowed=false;
        Check(Select(Row(owner,car))==null,"respect stock disabled repair state");
        button.Allowed=true;
        button.isActiveAndEnabled=false;
        Check(Select(Row(owner,car))==null,"no inactive repair buttons");
        var crouch=new Pose(1,new Vec(1,0,0),0,0,false) { Crouched=true };
        Check(Panel.Origin(crouch).Y==1.06f && Panel.Origin(crouch with { Crouched=false }).Y==1.55f,
            "stance controls the line of sight and reach");
    }

    internal static int Run()
    {
        checks=0;
        Roles(1);
        Roles(2);
        Changes();
        Simultaneous();
        Buttons();
        Pressure();
        Cooperation();
        OwnerPhysics();
        return checks;
    }
}

internal static partial class VehicleActionTests
{
    private static readonly Truck Target=new(11,7);
    private static ShoveApplied Contribution(int player,uint seq=1,float x=0,float dir=1) =>
        new(player,seq,new Shove(Target,new Vec(x,1,0),new Vec(0,0,dir),true));

    private static void Pressure()
    {
        using var bus=new CrewBus(new Frame(1,1,true,0,.016f));
        var pulses=new List<Shove>();
        bus.On<Shove>(pulses.Add);
        var control=new ShoveHold(bus);
        var first=Contribution(1).Value;
        control.Sample(true,first,0);
        control.Sample(true,first,99);
        control.Sample(true,first,100);
        control.Sample(true,null,102);
        control.Sample(true,first,130);
        Check(pulses.Count==3 && pulses[0].Active && pulses[1].Active && !pulses[2].Active,
            "refresh at 100ms, stop on contact loss, require fresh press");
        control.Sample(false,null,140);
        control.Sample(true,first,150);
        control.Sample(true,first with { Truck=new Truck(11,8) },160);
        Check(pulses.Count==5 && pulses[^1].Truck==Target && !pulses[^1].Active,
            "a held key cannot switch vehicles");
        control.Sample(false,null,200);
        control.Sample(true,first,250);
        control.Sample(true,first,600);
        control.Sample(true,first,620);
        Check(pulses.Count==7 && !pulses[^1].Active,"stale input cannot resume a hold");

        var crouch=new Pose(1,new Vec(0,0,-.52f),0,0,false){ Crouched=true };
        var panel=new Panel(new TruckView(Target,2,new Vec(0,0,1),0),Panel.Origin(crouch),
            new Vec(0,1,0),new Vec(0,0,-1));
        Check(ShoveBody.DirectionAt(crouch,panel,out var d) && d==new Vec(0,0,1),"project crouched push into panel");
        Check(!ShoveBody.DirectionAt(crouch,panel with { Contact=new Vec(0,1.50f,0) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Normal=new Vec(0,1,0) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Normal=new Vec(0,0,1) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Contact=new Vec(0,1,3) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Contact=new Vec(0,1,-.32f) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Contact=new Vec(0,1,.50f) },out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Contact=new Vec(0,.23f,0) },out _) &&
            !ShoveBody.DirectionAt(crouch with { Carrying=true },panel,out _) &&
            !ShoveBody.DirectionAt(crouch with { SpeedMps=4 },panel,out _) &&
            !ShoveBody.DirectionAt(crouch,panel with { Vehicle=panel.Vehicle with { SpeedMps=1 } },out _),
            "no overhead, glancing, pulling, remote, carrying or moving shove");
    }

    private sealed class Body : IShovePort
    {
        internal int Count;
        internal float Forward,Torque;
        internal bool Clear=true,Throws;
        public bool Contact(ShoveApplied message,out ShoveBody body)
        {
            body=new ShoveBody(40,1,message.Value.Contact,message.Value.Direction);
            return Clear;
        }
        public bool Apply(ShoveApplied message,ShoveBody body,double step)
        {
            Count++;
            Forward+=body.Impulse*body.Direction.Z;
            Torque-=body.Contact.X*body.Impulse*body.Direction.Z;
            if (Throws) throw new InvalidOperationException();
            return true;
        }
    }

    private static void Cooperation()
    {
        var body=new Body();
        var q=new ShoveQueue(body);
        var a=Contribution(1);
        var b=Contribution(2);
        q.Observe(a,0);
        q.Observe(a,0);
        Check(body.Count==0,"callbacks never apply force");
        q.Step(10,0);
        q.Observe(a,100);
        q.Step(120,.1);
        Check(body.Count==1 && body.Forward==40,"one physical event despite repeated heartbeat");
        q.Observe(a with { Value=a.Value with { Active=false } },130);
        q.Observe(a,140);
        q.Step(140,.2);
        q.Observe(Contribution(1,2),200);
        q.Step(200,.3);
        Check(body.Count==1,"drop late press after release and respect native cooldown");
        q.Observe(Contribution(1,3),1500);
        q.Observe(b,1510);
        q.Step(1520,1.5);
        Check(body.Count==3 && body.Forward==120,"two aligned contacts double one contribution");
        q.Observe(Contribution(1,4),3000);
        q.Observe(Contribution(2,2,dir:-1),3000);
        q.Step(3020,3);
        Check(body.Count==5 && body.Forward==120 && body.Torque==0,"opposed contributions at one point cancel");
        q.Observe(Contribution(1,5,1),4500);
        q.Step(4510,4.5);
        q.Observe(Contribution(2,3,-1,-1),4690);
        q.Step(4700,4.7);
        Check(body.Count==7 && body.Forward==120 && body.Torque==-80,"staggered opposite corners create a couple");

        void Dropped(Action cancel)
        {
            q.Reset();
            q.Observe(a,0);
            cancel();
            q.Step(100,10);
            q.Observe(a,110);
            q.Step(112,11);
            Check(body.Count==7,"cancelled, expired or rejected presses do not replay");
        }
        Dropped(()=>q.Stop(1));
        Dropped(()=>q.Lost(Target));
        Dropped(()=>q.Observe(a with { Value=a.Value with { Active=false } },50));
        Dropped(()=>q.Observe(Contribution(1,1,2),55));
        Dropped(()=>q.Step(350,5));
        body.Clear=false;
        Dropped(()=>{ q.Step(30,3); body.Clear=true; });
        q.Reset();
        body.Throws=true;
        q.Observe(b,0);
        q.Step(1,1);
        q.Observe(b,2);
        q.Step(3,2);
        Check(body.Count==8,"a throwing owner callback is never retried");
    }

    // Project only the members involved in the impulse and receipt.
    private sealed class Node
    {
        public bool IsValid=true,HasStateAuthority=true;
        public object Id => new { Raw=Target.NetworkId };
        public int Tick=700;
        public object Runner => new { IsRunning=true,IsResimulation=false,Tick=new { Raw=Tick } };
    }

    private sealed class Tire
    {
        public bool grounded=true,enabled=true;
        public Tire wheelCol=>this;
        public Tire suspensionState=>this;
        public Tire wheelContact=>this;
        public UnityEngine.Vector3 normal=new(0,1,0);
        public float wheelLoad=3800,compressionRatio=.47f;
    }

    private sealed class Vehicle
    {
        public Tire[] wheelState={new(),new(),new(),new()};
        public Node Object=new();
        public Vehicle CachedFusionPlayer => this;
        public ProjectedBody cachedRigidbody=new();
        public Il2Cpp.VehicleWinchSystem Winch=new();
        public object GetComponent(Type t) => t==typeof(Il2Cpp.CarKicker)
            ? new Il2Cpp.CarKicker { Object=Object,carRigidbody=cachedRigidbody }
            : t==typeof(Il2Cpp.VehicleWinchSystem) ? Winch : null;
    }

    private sealed class ProjectedBody
    {
        public float mass=1000;
        public bool isKinematic { get; set; }
        public UnityEngine.Vector3 position => new(0,0,1);
        public UnityEngine.Vector3 linearVelocity { get; set; }
        public UnityEngine.Vector3 angularVelocity => new(0,0,0);
        public UnityEngine.Vector3 GetPointVelocity(UnityEngine.Vector3 point) => linearVelocity;
        public int Calls;
        public void AddForceAtPosition(UnityEngine.Vector3 force,UnityEngine.Vector3 p,UnityEngine.ForceMode mode)
        {
            Check(mode==UnityEngine.ForceMode.Impulse && force==new UnityEngine.Vector3(0,0,90) &&
                p==new UnityEngine.Vector3(0,1,0),"exact point and bounded impulse on the owner");
            Calls++;
        }
    }

    private static void OwnerPhysics()
    {
        Check(NativeShove.Calibration.Valid,"a manual panel nudge must not depend on a seated K event");
        var profile=NativeShove.Calibration;
        var ground=new PushSupport(1600,4,4,1,.45f,15700,0);
        Check(profile.Limit(ground)==144 && profile.Limit(ground with {Mass=500})==45 &&
            profile.Limit(ground with {Mass=2000})==144 && profile.Limit(ground with {Loaded=2})==72 &&
            profile.Limit(ground with {MeanUp=.75f})==108 && profile.Limit(ground with {Speed=.30f})<41 &&
            profile.Limit(ground with {MeanUp=float.NaN})==0 && profile.Limit(ground with {Load=0})==0 &&
            profile.Limit(ground with {Compression=float.PositiveInfinity})==0 &&
            profile.Limit(ground with {Loaded=1})==0 && profile.Limit(ground with {Mass=float.NaN})==0 &&
            profile.Limit(ground with {Speed=.35f})==0 && default(PanelProfile).Limit(ground)==0,
            "cap follows loaded tire contact, headroom and actual mass, independently of K");
        Check(!NativeShove.WithinLimit(.8f,default,new Vec(1,0,0)) &&
            !NativeShove.WithinLimit(.05f,new Vec(.10f,0,0),default) &&
            !NativeShove.WithinLimit(float.NaN,default,default),"moving, spinning or unknown speed");
        using var bus=new CrewBus(new Frame(1,1,true,0,.016f));
        var truck=new Vehicle();
        bus.Track(Target,truck);
        var panels=new Panels(bus);
        var pose=new Pose(2,new Vec(0,0,-.55f),0,0,false);
        var panel=new Panel(new TruckView(Target,1,new Vec(0,0,1),0),Panel.Origin(pose),
            new Vec(0,1,0),new Vec(0,0,-1));
        panels.Trucks[Target]=panel.Vehicle;
        var port=new NativeShove(bus,panels,_=>pose,profile);
        var supported=pose with { Support=new RideContact(Target,new Vec(0,0,-1.55f),new Vec(0,1,0)) };
        Check(!port.Resolve(panel,supported,true,out _) && !port.Resolve(panel,supported,false,out _),
            "a rider cannot push the same rigidbody through their own boots");
        Check(!port.Resolve(panel,pose with { Water=WaterMotion.Swimming },true,out _),
            "a swimmer has no standing brace");
        Check(port.Resolve(panel,supported with { Support=supported.Support with {Truck=new Truck(12,1)} },false,out _) &&
            port.Resolve(panel,pose with { Water=WaterMotion.Wading },true,out _),
            "another platform or shallow footing still permits panel contact");
        truck.Object.HasStateAuthority=false;
        Check(!port.Resolve(panel,pose,true,out _),"remote input owner cannot apply physics");
        truck.Object.HasStateAuthority=true;
        truck.cachedRigidbody.isKinematic=true;
        Check(!port.Resolve(panel,pose,true,out _),"no kinematic force");
        truck.cachedRigidbody.isKinematic=false;
        truck.Winch.WinchIsAttached=true;
        Check(!port.Resolve(panel,pose,true,out _),"unverified cable load blocks the shove");
        truck.Winch.WinchIsAttached=false;
        truck.wheelState[0].grounded=truck.wheelState[1].grounded=false;
        truck.wheelState[2].wheelLoad=0;
        Check(!port.Resolve(panel,pose,true,out _),"one supported tire is not enough");
        truck.wheelState[2].wheelLoad=3800;
        Check(port.Resolve(panel,pose,true,out var reduced) && reduced.Impulse==45,
            "two loaded tires halve the cap");
        truck.wheelState[0].grounded=truck.wheelState[1].grounded=true;
        Check(port.Resolve(panel,pose,false,out var preview) && preview.Impulse==0 &&
            !port.Apply(Contribution(2),preview,1),"an offer cannot substitute for owner-side contact");
        Check(port.Resolve(panel,pose,true,out var contact) &&
            port.Apply(Contribution(2),contact,1) && truck.cachedRigidbody.Calls==1,
            "one accepted impulse using the projected rigidbody");
        // On a parked 1600 kg truck the next Unity update still reflected
        // the exact pre-shove body. Fusion then integrated the contact.
        port.After(1.02);
        Check(!port.Samples[0].After.HasValue,"duplicate Unity sample cannot count as a Fusion response");
        truck.Object.Tick++;
        port.After(1.04);
        Check(!port.Samples[0].After.HasValue,"leave the input tick before measuring the result");
        truck.Object.Tick++;
        truck.cachedRigidbody.linearVelocity=new UnityEngine.Vector3(0,0,.09f);
        port.After(1.06);
        Check(port.Samples.Count==1 && port.Samples[0] is { Tick:700,Player:2,Sequence:1 } seen &&
            seen.Truck==Target && seen.Contact==panel.Contact && seen.Before.Linear.Z==0 && seen.After?.Linear.Z==.09f,
            "first integrated tick reports observed motion and player identity");
        Check(port.Samples[0].NextStep==1.06 && port.Samples[0].NextTick==702 && port.Samples[0].Support is {Loaded:4,Wheels:4,Mass:1000} &&
            port.Samples[0].WindowNs==90,"live support and window travel with the receipt");
        truck.cachedRigidbody.linearVelocity=default;
        bool Nudge(int actor,double time)
        {
            return port.Resolve(panel,pose with {Player=actor},true,out var hit) &&
                port.Apply(Contribution(actor,2),hit,time);
        }
        Check(!Nudge(2,1.02) && Nudge(1,1.02) && port.Samples[^1].WindowNs==180,
            "a second helper can add one contribution independently");
        Check(!Nudge(3,1.03) && !Nudge(4,1.749) && truck.cachedRigidbody.Calls==2,
            "simultaneous or staggered extra inputs cannot exceed the rolling pair budget");
        Check(Nudge(3,1.75) && port.Samples[^1].WindowNs==180 && !Nudge(4,1.76),
            "exact window expiration frees just the older contribution");
    }
}

namespace UnityEngine { public enum ForceMode { Impulse } }
namespace Il2Cpp
{
    public sealed class CarKicker
    {
        public object Object,carRigidbody;
        public float kickStrength=1,KickMultiplier=1,kickCooldown=1,kickMaxSpeed=1;
    }
}