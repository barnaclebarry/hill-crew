using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

internal static class NativeRiderLoad
{
    // Only the peer simulating this exact truck can add force. Recover the
    // physics body from the generation key every step, including a migration.
    internal static bool Apply(ICrew bus,int player,Truck truck,MeasureRider measure,out RiderWeight load)
    {
        load=default;
        var vehicle=bus.FindTruck(truck);
        var obj=Live.Get(Live.Get(vehicle,"CachedFusionPlayer"),"Object");
        var runner=Live.Get(obj,"Runner");
        if (!Live.Alive(obj) || Live.Get(obj,"IsValid") is not true ||
            Live.Get(Live.Get(obj,"Id"),"Raw") is not uint id || id!=truck.NetworkId ||
            Live.Get(runner,"IsRunning") is not true || Live.Get(runner,"IsResimulation") is not false ||
            Live.Get(obj,"HasStateAuthority") is not true) return false;
        var body=Live.Get(vehicle,"cachedRigidbody");
        if (!Live.Alive(body) || Live.Get(body,"isKinematic") is not false ||
            Live.Get(body,"mass") is not float mass || !(mass>0 && float.IsFinite(mass)) ||
            !Live.TryPosition(Live.Get(body,"position"),out var origin) ||
            !Live.TryPosition(Live.Get(Live.TypeOf("UnityEngine.Physics"),"gravity"),out var g) ||
            g.X!=0 || g.Z!=0 || !measure(player,out var sample) ||
            sample.Player!=player || sample.Truck!=truck ||
            !(FootMath.DistanceSquared(origin,sample.Contact)<=36) || !sample.Resolve(-g.Y,out load)) return false;

        // This two-argument overload is continuous Force. Unity supplies dt.
        // Leave mass, inertia, tire, suspension and stabilization settings alone.
        return Live.Invoke(body,"AddForceAtPosition",out _,
            Live.Vector(new Vec(0,-load.Newtons,0)),Live.Vector(load.EffectivePoint));
    }
}
