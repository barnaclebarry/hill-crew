using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

// Record the first completed response after the input tick. Two simultaneous impulses
// share the same resulting body velocity and are distinguished by their events.
public readonly record struct BodyMotion(Vec Position,Vec Linear,Vec Angular);
public readonly record struct PushReceipt(int Player,uint Sequence,Truck Truck,int Tick,double Step,
    Vec Contact,Vec Direction,float ImpulseNs,BodyMotion Before,BodyMotion? After)
{
    public PushSupport Support { get;init; } = default;
    public float WindowNs { get;init; } = 0;
    public double NextStep { get;init; } = 0;
    public int NextTick { get;init; } = 0;
}

internal sealed class NativeShove : IShovePort
{
    // Approved Hill Crew limits. One 80 kg helper at 1.8 m/s gives
    // 144 N s, or 0.09 m/s on the observed 1600 kg parked truck.
    // Always apply the smaller bound, reduced for actual support.
    internal static readonly PanelProfile Calibration=new(144,.09f,.75f);

    private readonly PanelProfile profile;
    private readonly ICrew bus;
    private readonly Panels panels;
    private readonly Func<int,Pose?> actor;
    private readonly List<PushReceipt> samples=new();
    private readonly object impulse;
    private (object Motor,Truck Truck,int Actor,ShoveBody Push) approved;
    private readonly List<(Truck Truck,int Actor,double Time,float Amount)> spent=new();

    internal NativeShove(ICrew bus,Panels panels,Func<int,Pose?> actor,PanelProfile profile)
    {
        this.profile=profile;
        this.bus=bus;
        this.panels=panels;
        this.actor=actor;
        var type=Live.TypeOf("UnityEngine.ForceMode");
        if (type?.IsEnum==true && Enum.TryParse(type,"Impulse",out var value)) impulse=value;
    }

    internal IReadOnlyList<PushReceipt> Samples => samples;
    internal void Reset() { samples.Clear(); spent.Clear(); approved=default; }

    private bool Unloaded(Truck truck,object body)
    {
        foreach (var tag in panels.Trucks.Keys)
        {
            var winch=Live.VehicleWinch(bus.FindTruck(tag));
            if (!Live.Alive(winch) || Live.Get(winch,"WinchIsAttached") is not bool attached) return false;
            if (!attached) continue;
            if (tag!=truck)
            {
                if (Live.Get(winch,"IsStaticAnchor") is true) continue;
                var other=Live.Get(Live.Get(winch,"WinchedMovableObjectRigidbody"),"Rigidbody");
                if (!Live.Alive(other)) return false;
                if (!Live.Same(other,body)) continue;
            }
            var taut=Live.Get(winch,"IsTaut");
            if (taut==null || (taut is bool value ? value :
                Live.Call(taut.GetType(),"op_Implicit",taut) is not false)) return false;
        }
        return true;
    }

    private static bool Motion(object body, out BodyMotion motion)
    {
        motion=default;
        if (!Live.TryPosition(Live.Get(body,"position"),out var p) ||
            !Live.TryPosition(Live.Get(body,"linearVelocity"),out var v) ||
            !Live.TryPosition(Live.Get(body,"angularVelocity"),out var w)) return false;
        motion=new BodyMotion(p,v,w);
        return true;
    }

    internal static bool WithinLimit(float speedLimit,Vec velocity,Vec pointVelocity)
    {
        float cap=MathF.Min(PanelProfile.SpeedLimit,speedLimit);
        return cap>0 && float.IsFinite(speedLimit) && InteractionTarget.Distance(velocity,default)<=cap &&
            InteractionTarget.Distance(pointVelocity,default)<=cap;
    }

    // Only the simulating peer has authoritative tire contact and suspension.
    // A remote is allowed to offer a brace but cannot provide a force.
    private static PushSupport Ground(object vehicle,float mass,float speed)
    {
        int wheels=0,loaded=0;
        float up=0,compression=0,load=0;
        foreach (var wheel in Live.Elements(Live.Get(vehicle,"wheelState"),25))
        {
            if (++wheels>24) return default;
            if (!Live.Alive(Live.Get(wheel,"wheelCol")) || Live.Get(wheel,"enabled") is not true ||
                Live.Get(wheel,"grounded") is not true) continue;
            var suspension=Live.Get(wheel,"suspensionState");
            if (!Live.TryPosition(Live.Get(Live.Get(wheel,"wheelContact"),"normal"),out var n) ||
                !(n.Y is >=.5f and <=1.001f) ||
                Live.Get(suspension,"compressionRatio") is not float travel || !(travel>=0) ||
                Live.Get(suspension,"wheelLoad") is not float force || !(force>0)) continue;
            loaded++;
            up+=MathF.Min(1,n.Y);
            compression+=travel;
            load+=force;
        }
        return loaded==0 ? default : new PushSupport(mass,wheels,loaded,up/loaded,compression/loaded,load,speed);
    }

    internal bool Resolve(Panel panel,Pose pose,bool owner,out ShoveBody push)
    {
        push=default;
        approved=default;
        if (!profile.Valid || impulse==null || !ShoveBody.DirectionAt(pose,panel,out var direction)) return false;
        var truck=panel.Vehicle.Truck;
        var vehicle=bus.FindTruck(truck);
        var obj=Live.Get(Live.Get(vehicle,"CachedFusionPlayer"),"Object");
        var runner=Live.Get(obj,"Runner");
        if (!Live.Alive(obj) || Live.Get(obj,"IsValid") is not true ||
            Live.Get(Live.Get(obj,"Id"),"Raw") is not uint id || id!=truck.NetworkId ||
            Live.Get(runner,"IsRunning") is not true || Live.Get(runner,"IsResimulation") is not false ||
            owner && Live.Get(obj,"HasStateAuthority") is not true) return false;
        var body=Live.Get(vehicle,"cachedRigidbody");
        if (!Live.Alive(body) || owner && Live.Get(body,"isKinematic") is not false ||
            Live.Get(body,"mass") is not float mass || !(mass>0) || !float.IsFinite(mass) ||
            !Motion(body,out var motion) ||
            !Live.TryPosition(Live.Call(body,"GetPointVelocity",Live.Vector(panel.Contact)),out var at) ||
            !WithinLimit(PanelProfile.SpeedLimit,motion.Linear,at) || !Unloaded(truck,body)) return false;
        if (!owner)
        {
            push=new ShoveBody(0,0,panel.Contact,direction);
            return true;
        }
        float speed=MathF.Max(InteractionTarget.Distance(motion.Linear,default),InteractionTarget.Distance(at,default));
        var support=Ground(vehicle,mass,speed);
        float amount=profile.Limit(support);
        if (!(amount>0)) return false;
        push=new ShoveBody(amount,profile.Cooldown,panel.Contact,direction) { Support=support };
        approved=(body,truck,pose.Player,push);
        return true;
    }

    public bool Contact(ShoveApplied message,out ShoveBody push)
    {
        push=default;
        var request=message.Value;
        return panels.Trucks.TryGetValue(request.Truck,out var vehicle) &&
            actor(message.Player) is Pose pose &&
            panels.Find(pose,new Panel(vehicle,default,request.Contact,default),out var now) &&
            Resolve(now,pose,true,out push);
    }

    public bool Apply(ShoveApplied message,ShoveBody push,double time)
    {
        var approval=approved;
        approved=default;
        var truck=message.Value.Truck;
        if (approval.Motor==null || approval.Truck!=truck || approval.Actor!=message.Player ||
            approval.Push!=push || !message.Value.Active || message.Sequence==0 || !double.IsFinite(time) ||
            !(push.Impulse>0 && push.Impulse<=profile.Limit(push.Support))) return false;
        var selected=approval.Motor;
        var vehicle=bus.FindTruck(truck);
        var obj=Live.Get(Live.Get(vehicle,"CachedFusionPlayer"),"Object");
        var runner=Live.Get(obj,"Runner");
        if (!Live.Same(selected,Live.Get(vehicle,"cachedRigidbody")) || !Motion(selected,out var before) ||
            Live.Get(obj,"HasStateAuthority") is not true || Live.Get(runner,"IsResimulation") is not false ||
            Live.Get(Live.Get(runner,"Tick"),"Raw") is not int tick) return false;
        // A rolling window, not a frame bucket. Account for simultaneous
        // calls before the solver changes velocity, including a reentrant call.
        int contributors=0;
        float used=0;
        for (int i=spent.Count-1;i>=0;i--)
        {
            var old=spent[i];
            if (time-old.Time>=profile.Cooldown) { spent.RemoveAt(i);continue; }
            if (old.Truck!=truck) continue;
            if (time<old.Time || old.Actor==message.Player || ++contributors>=2) return false;
            used+=old.Amount;
        }
        float limit=2*MathF.Min(profile.MaxImpulseNs,push.Support.Mass*profile.MaxDeltaMps);
        if (!(used+push.Impulse<=limit)) return false;
        spent.Add((truck,message.Player,time,push.Impulse));
        var d=push.Direction;
        var change=new Vec(d.X*push.Impulse,0,d.Z*push.Impulse);
        if (!Live.Invoke(selected,"AddForceAtPosition",out _,Live.Vector(change),Live.Vector(push.Contact),impulse))
            return false;
        if (samples.Count==16) samples.RemoveAt(0);
        samples.Add(new PushReceipt(message.Player,message.Sequence,message.Value.Truck,tick,time,push.Contact,
            push.Direction,push.Impulse,before,null) { Support=push.Support,WindowNs=used+push.Impulse });
        return true;
    }

    internal void After(double time)
    {
        for (int i=samples.Count-1;i>=0;--i)
        {
            var sample=samples[i];
            if (sample.After.HasValue) break;
            if (time<=sample.Step || time-sample.Step>.1) continue;
            // A Unity fixed update can precede Fusion's solver for that tick.
            // Leave the input tick and allow a full simulated tick, then take
            // the first result even if the truck did not move.
            var vehicle=bus.FindTruck(sample.Truck);
            var obj=Live.Get(Live.Get(vehicle,"CachedFusionPlayer"),"Object");
            var runner=Live.Get(obj,"Runner");
            if (Live.Get(obj,"HasStateAuthority") is not true || Live.Get(runner,"IsResimulation") is not false ||
                Live.Get(Live.Get(runner,"Tick"),"Raw") is not int tick || tick-sample.Tick<2) continue;
            var body=Live.Get(vehicle,"cachedRigidbody");
            if (Live.Alive(body) && Motion(body,out var after))
                samples[i]=sample with { After=after,NextStep=time,NextTick=tick };
        }
    }
}
