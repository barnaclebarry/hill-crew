using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

internal readonly record struct DeckPoint(RideContact Contact,Vec World,Vec Normal,Vec Velocity)
{
    internal static Vec Subtract(Vec a,Vec b) => new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    internal static Vec Add(Vec a,Vec b) => new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);

    internal static bool Plausible(RideContact contact) => contact.Truck.NetworkId!=0 &&
        contact.Truck.Generation!=0 && FootMath.DistanceSquared(default,contact.LocalPoint)<=36 &&
        FootMath.DistanceSquared(default,contact.LocalNormal) is >=.98f and <=1.02f &&
        contact.LocalNormal.Y>=.5f;
}

internal interface IRideGround
{
    bool TryDeck(Vec feet,out DeckPoint point);
    bool Locate(RideContact contact,out DeckPoint point,bool verify=true);
}

// Only walking and foot placement can use moving ground. ExitSolver and
// recovery still ask the original static ground service.
internal sealed class WalkTerrain : IFootGround,IWaterSurface,IRideGround
{
    private readonly UnityFootPort port;
    internal WalkTerrain(UnityFootPort port) => this.port=port;
    public bool TryFloor(Vec near,out Floor floor) => port.WalkFloor(near,1.94f,out floor);
    public bool CanStand(Vec feet,float radius,float height) => port.CanStand(feet,radius,height);
    public bool TryWaterSurface(Vec near,out float y) => port.TryWaterSurface(near,out y);
    public bool TryDeck(Vec feet,out DeckPoint point) => port.TryDeck(feet,out point);
    public bool Locate(RideContact contact,out DeckPoint point,bool verify=true) => port.Locate(contact,out point,verify);
}

public sealed partial class UnityFootPort
{
    internal IReadOnlyDictionary<Truck,TruckView> Tracked { get; set; }

    // Rotate metre offsets about the rigidbody, independent of scaled mesh
    // children. Use physics pose and point velocity from the very same body.
    private readonly record struct FrameOfBody(Truck Truck,object Body,Vec Origin,Quaternion Rotation)
    {
        private static Vec Rotate(Vec v,Quaternion q)
        {
            var result=Vector3.Transform(new Vector3(v.X,v.Y,v.Z),q);
            return new(result.X,result.Y,result.Z);
        }

        internal Vec Direction(Vec local) => Rotate(local,Rotation);
        internal Vec World(Vec local) => DeckPoint.Add(Origin,Direction(local));

        internal RideContact Local(Vec world,Vec normal)
        {
            var inverse=Quaternion.Conjugate(Rotation);
            return new(Truck,Rotate(DeckPoint.Subtract(world,Origin),inverse),Rotate(normal,inverse));
        }

        internal bool Project(RideContact contact,out DeckPoint point)
        {
            point=default;
            var world=World(contact.LocalPoint);
            var normal=Direction(contact.LocalNormal);
            if (!FootMath.Valid(world) || !ExitSolver.Walkable(new Floor(world.Y,normal.Y)) ||
                !Live.TryPosition(Live.Call(Body,"GetPointVelocity",Live.Vector(world)),out var velocity))
                return false;
            point=new(contact,world,normal,velocity);
            return true;
        }
    }

    private bool ReadBody(Truck key,object expected,out FrameOfBody frame,bool requireUpright=true)
    {
        frame=default;
        if (Tracked==null || !Tracked.ContainsKey(key)) return false;
        var truck=bus.FindTruck(key);
        if (!Live.Alive(truck)) return false;
        var body=Live.Get(truck,"cachedRigidbody");
        if (!Live.Alive(body) || expected!=null && !Live.Same(body,expected) ||
            !Live.TryPosition(Live.Get(body,"position"),out var origin)) return false;
        var q=Live.Get(body,"rotation");
        if (!Live.TryPosition(q,out var xyz) || Live.Get(q,"w") is not float w) return false;
        var rotation=new Quaternion(xyz.X,xyz.Y,xyz.Z,w);
        if (rotation.LengthSquared() is not (>=.99f and <=1.01f)) return false;
        rotation=Quaternion.Normalize(rotation);
        // Impact sampling may follow a previously verified point through a roll.
        // Floor and force callers still need an upright truck.
        if (requireUpright && Vector3.Transform(Vector3.UnitY,rotation).Y<.5f) return false;
        frame=new(key,body,origin,rotation);
        return true;
    }

    private bool Identify(object body,Vec world,Vec normal,out DeckPoint point)
    {
        point=default;
        if (Tracked==null || !Live.Alive(body) || !ExitSolver.Walkable(new Floor(world.Y,normal.Y))) return false;
        foreach (var key in Tracked.Keys)
        {
            if (!ReadBody(key,body,out var frame)) continue;
            var contact=frame.Local(world,normal);
            return DeckPoint.Plausible(contact) && frame.Project(contact,out point);
        }
        return false;
    }

    internal bool TryDeck(Vec feet,out DeckPoint point)
    {
        point=default;
        if (Tracked==null || !FootMath.Valid(feet)) return false;
        bool near=false;
        foreach (var truck in Tracked.Values)
            if (FootMath.DistanceSquared(feet,truck.Position)<=225) { near=true; break; }
        return near && Masks() &&
            Ray(feet with {Y=feet.Y+.12f},.28f,floorMask,ignore,out var hit) &&
            Live.TryPosition(Live.Get(hit,"point"),out var world) &&
            Live.TryPosition(Live.Get(hit,"normal"),out var normal) &&
            Identify(Live.Get(hit,"rigidbody"),world,normal,out point);
    }

    internal bool Locate(RideContact contact,out DeckPoint point,bool verify)
    {
        point=default;
        if (!DeckPoint.Plausible(contact) || !ReadBody(contact.Truck,null,out var frame) ||
            !frame.Project(contact,out var projected)) return false;
        // A transmitted point cannot create a floor. Require the named
        // rigidbody, height and upward normal at the projected contact.
        if (verify && (!Masks() ||
            !Ray(projected.World with { Y=projected.World.Y+.12f },.24f,floorMask,ignore,out var hit) ||
            !Live.Same(frame.Body,Live.Get(hit,"rigidbody")) ||
            !Live.TryPosition(Live.Get(hit,"point"),out var world) ||
            FootMath.DistanceSquared(world,projected.World)>.0064f ||
            !Live.TryPosition(Live.Get(hit,"normal"),out var normal) ||
            !ExitSolver.Walkable(new Floor(world.Y,normal.Y)) ||
            FootMath.DistanceSquared(normal,projected.Normal)>.04f)) return false;
        point=projected;
        return true;
    }
}
