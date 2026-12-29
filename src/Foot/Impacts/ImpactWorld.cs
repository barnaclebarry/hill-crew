using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class WalkerModule
{
    public IFallWorld FallWorld => ground as IFallWorld;
    public HumanRig ImpactRig(int player) => actors.TryGetValue(player,out var actor) ? actor.Rig : null;

    internal void SetImpactLens(Vec? position)
    {
        if (port is not UnityFootPort unity || !actors.TryGetValue(crew.Current.Me,out var actor) ||
            !actor.Visible || !(actor.Fall?.Local==true || bodyOwner==actor.State.Player)) return;
        try { unity.SetImpactLens(actor.Rig,position); }
        catch (Exception error) { Report(error); Hide(actor); }
    }

    // The authority supplies the last confirmed support or grip in truck space.
    // Unlike a new floor query this stays valid while that same truck overturns.
    public bool ResolveFallContact(Truck truck,Vec local,out Vec world,out Vec velocity,out Vec angular)
    {
        world=velocity=angular=default;
        if (!trucks.TryGetValue(truck,out var car) || ground is not IImpactProbe probe ||
            !(FootMath.DistanceSquared(default,local)<=36)) return false;
        try
        {
            if (!probe.ReadPoint(truck,local,out var p,out var speed,out var spin) ||
                !(FootMath.DistanceSquared(p,car.Position)<=100) ||
                !(FootMath.DistanceSquared(default,speed)<=10000) ||
                !(FootMath.DistanceSquared(default,spin)<=1600)) return false;
            world=p;
            velocity=speed;
            angular=spin;
            return true;
        }
        catch (Exception error) { Report(error); return false; }
    }
}

public sealed partial class UnityFootPort : IFallWorld,IImpactProbe
{
    internal void SetImpactLens(HumanRig rig,Vec? position) => view.SetImpactLens(rig,position);

    private bool SamplePoint(Truck truck,Vec local,out FrameOfBody body,out Vec world,out Vec velocity,out Vec angular)
    {
        world=velocity=angular=default;
        body=default;
        if (!(FootMath.DistanceSquared(default,local)<=36) ||
            !ReadBody(truck,null,out body,requireUpright:false)) return false;
        world=body.World(local);
        return FootMath.Valid(world) &&
            Live.TryPosition(Live.Call(body.Body,"GetPointVelocity",Live.Vector(world)),out velocity) &&
            Live.TryPosition(Live.Get(body.Body,"angularVelocity"),out angular);
    }

    bool IImpactProbe.ReadPoint(Truck truck,Vec local,out Vec world,out Vec velocity,out Vec angular) =>
        SamplePoint(truck,local,out _,out world,out velocity,out angular);

    bool IImpactProbe.ReadImpact(Truck truck,Vec local,out ChassisReading reading)
    {
        reading=default;
        if (!SamplePoint(truck,local,out var frame,out var world,out var speed,out var spin)) return false;
        var car=bus.FindTruck(truck);
        float impact=0,travel=0,compression=0;
        // Only the enabled wheel with the most compressed travel contributes.
        // Missing wheel data disables the bump trigger.
        foreach (var wheel in Live.Elements(Live.Get(car,"wheelState"),24))
        {
            if (Live.Get(wheel,"enabled") is not true) continue;
            var suspension=Live.Get(wheel,"suspensionState");
            if (Live.Get(suspension,"suspensionTravel") is not float t || !(t>0 && t<=3) ||
                Live.Get(suspension,"compressionRatio") is not float c || !float.IsFinite(c)) continue;
            c=Math.Clamp(c,0,1);
            if (t*c>=travel*compression) { travel=t; compression=c; }
        }
        // Read the confirmed driver input directly, independent of whether
        // a winch accessory happens to be present on this truck.
        var player=Live.Get(car,"CachedFusionPlayer");
        float brake=Live.Get(Live.Get(player,"lastConfirmedInput"),"Brake") is float pedal ? Math.Clamp(pedal,0,1) : 0;
        bool hard=Live.Get(car,"isHardImpact") is true;
        if (hard && Live.TryPosition(Live.Get(car,"localImpactVelocity"),out var raw))
            impact=MathF.Sqrt(FootMath.DistanceSquared(default,raw));
        reading=new(truck,local,world,speed,spin,frame.Direction(new(0,1,0)),frame.Direction(new(0,0,1)),
            brake,travel,compression,
            Live.Get(car,"m_lastImpactTime") is float stamp && float.IsFinite(stamp) ? stamp : 0,impact,hard);
        return ImpactWindow.Valid(reading);
    }

    Vec IFallWorld.Gravity => Live.TryPosition(Live.Get(physics,"gravity"),out var g) && FootMath.Valid(g)
        ? g : throw new MissingMemberException("Unity Physics.gravity");

    bool IFallWorld.Sweep(Vec point,Vec motion,float radius,out Vec allowed,out Vec normal,out Vec velocity)
    {
        allowed=point;
        normal=velocity=default;
        if (!FootMath.Valid(point) || !FootMath.Valid(motion) || !(radius>0 && radius<=.5f) ||
            physics==null || hitType==null || ignore==null || !Masks()) return false;
        float distance=MathF.Sqrt(FootMath.DistanceSquared(default,motion));
        if (distance<.000001f) return true;
        if (!(distance<=10)) return false;
        var axis=new Vec(motion.X/distance,motion.Y/distance,motion.Z/distance);
        object[] args={Live.Vector(point),radius,Live.Vector(axis),null,distance,floorMask,ignore};
        if (!Live.Invoke(physics,"SphereCast",out var result,args) || result is not bool hit) return false;
        if (!hit)
        {
            allowed=DeckPoint.Add(point,motion);
            return FootMath.Valid(allowed);
        }
        if (Live.Get(args[3],"distance") is not float d || !(d>=0 && d<=distance+.001f) ||
            !Live.TryPosition(Live.Get(args[3],"normal"),out normal) || !ImpactWindow.Unit(normal)) return false;
        var body=Live.Get(args[3],"rigidbody");
        if (body!=null && (!Live.Alive(body) ||
            !Live.TryPosition(Live.Call(body,"GetPointVelocity",Live.Get(args[3],"point")),out velocity) ||
            !(FootMath.DistanceSquared(velocity,default)<=10000))) return false;
        float travel=MathF.Max(0,d-.002f);
        allowed=new(point.X+axis.X*travel,point.Y+axis.Y*travel,point.Z+axis.Z*travel);
        return true;
    }
}
