using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class UnityFootPort : IBedSurvey
{
    private object Info(Truck key)
    {
        var vehicle=bus.FindTruck(key);
        var customization=Live.Component(vehicle,Live.TypeOf("Il2Cpp.VehicleCustomizationController"));
        return Live.Get(customization,"CurrentCarInfo") ??
            Live.Get(Live.Component(vehicle,Live.TypeOf("Il2Cpp.Car")),"CarInfo");
    }

    // The vehicle flag distinguishes a pickup from a superficially similar
    // roof. All floor, side, tail and clearance measurements are still local
    // physics queries against this exact truck and its current load.
    bool IBedSurvey.Measure(RideContact anchor,out BedPatch patch)
    {
        patch=default;
        var local=anchor.LocalPoint;
        if (!DeckPoint.Plausible(anchor) || anchor.LocalNormal.Y<.94f ||
            !ReadBody(anchor.Truck,null,out var frame) || !Masks()) return false;
        var info=Info(anchor.Truck);
        if (Live.Get(info,"hasBed") is not true) return false;
        var bounds=Live.Get(info,"CarColliderBounds");
        if (!Live.TryPosition(Live.Get(bounds,"center"),out var center) ||
            !Live.TryPosition(Live.Get(bounds,"extents"),out var size) ||
            size.X is <.55f or >2.5f || size.Z is <1.25f or >5 || !(size.Y>.3f) ||
            MathF.Abs(local.X-center.X)>size.X-ExitSolver.Radius || local.Z>center.Z ||
            local.Z-.74f<center.Z-size.Z || MathF.Abs(local.Y-center.Y)>size.Y) return false;

        bool Pad(float x,float z)
        {
            var top=frame.World(new Vec(local.X+x,local.Y+.22f,local.Z+z));
            if (!Ray(top,frame.Direction(new Vec(0,-1,0)),.32f,floorMask,ignore,out var hit) ||
                !Live.Same(frame.Body,Live.Get(hit,"rigidbody")) ||
                !Live.TryPosition(Live.Get(hit,"point"),out var p) ||
                !Live.TryPosition(Live.Get(hit,"normal"),out var n) ||
                !ExitSolver.Walkable(new Floor(p.Y,n.Y))) return false;
            var q=frame.Local(p,n);
            return q.LocalNormal.Y>.94f && MathF.Abs(q.LocalPoint.Y-local.Y)<=.07f;
        }
        if (!Pad(0,0) || !Pad(-.17f,0) || !Pad(.17f,0) ||
            !Pad(0,-.32f) || !Pad(-.14f,-.65f) || !Pad(.14f,-.65f)) return false;

        var waist=frame.World(local with {Y=local.Y+.21f});
        float Limit(int x,int z)
        {
            var ray=frame.Direction(new Vec(x,0,z));
            if (!Ray(waist,ray,2.5f,floorMask,ignore,out var hit)) return z<0 ? 2.5f : 0;
            if (x!=0 && !Live.Same(frame.Body,Live.Get(hit,"rigidbody"))) return 0;
            return Live.TryPosition(Live.Get(hit,"point"),out var p) ?
                MathF.Sqrt(FootMath.DistanceSquared(waist,p)) : 0;
        }
        patch=new BedPatch(frame.World(local),frame.World(local with {Z=local.Z-.60f}),
            Limit(-1,0),Limit(1,0),Limit(0,-1));
        return true;
    }
}
