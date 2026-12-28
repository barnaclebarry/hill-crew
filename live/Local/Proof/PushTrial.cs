using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2CppVehiclePhysics;

namespace HillCrew.Local;

// Observe real accepted presses separately from the state authority's rigidbody
// receipts. No key, force or brace is supplied by this observer.
internal sealed class PushTrial
{
    private ShoveApplied first;
    private int presses, releases, samples;
    private float peak;
    private bool conflicting;

    internal void Watch(ICrew crew, ICollection<IDisposable> records)
    {
        records.Add(crew.On<ShoveApplied>(s =>
        {
            if (first.Sequence == 0) first = s;
            if (first.Sequence!=s.Sequence || first.Player!=s.Player ||
                first.Value.Truck!=s.Value.Truck || s.Value.Active && releases>0)
                conflicting=true;
            if (s.Value.Active) presses++;
            else releases++;
        }));
        records.Add(crew.On<Reset>(_=>conflicting=true));
    }

    // Read independently from the actual vehicle. Before H a seated driver
    // reports the baseline. After H both clients inspect the same target.
    private object Surface(GameSession session)
    {
        try
        {
            if (Live.Get(session,"self") is not CrewState self) return null;
            var target=first.Sequence>0 ? first.Value.Truck : self.Current;
            if (first.Sequence==0 && self.Mode!=Mode.Driving ||
                session.Host.Bus.FindTruck(target) is not VehicleBase vehicle ||
                vehicle.CachedFusionPlayer?.Object is not { } obj || !obj.IsValid ||
                obj.Id.Raw!=target.NetworkId || vehicle.cachedRigidbody==null || vehicle.wheelState==null) return null;
            var body=vehicle.cachedRigidbody;
            int wheels=0,grounded=0,loaded=0;
            float up=0,compression=0,load=0;
            foreach (var tire in vehicle.wheelState)
            {
                if (++wheels>24) return null;
                if (tire.wheelCol==null || !tire.grounded || !tire.enabled) continue;
                grounded++;
                var contact=tire.wheelContact.normal.y;
                var suspension=tire.suspensionState;
                float travel=suspension.compressionRatio,force=suspension.wheelLoad;
                if (!float.IsFinite(travel+force+contact)) return null;
                if (!(contact is >=.5f and <=1.001f) || travel<0 || force<=0) continue;
                loaded++;
                up+=MathF.Min(1,contact);
                compression+=travel;
                load+=force;
            }
            return new { truck=target.NetworkId,generation=target.Generation,authority=obj.HasStateAuthority,
                dynamicBody=!body.isKinematic,mass=body.mass,speed=body.linearVelocity.magnitude,wheels,grounded,loaded,
                meanUp=loaded>0 ? up/loaded : 0,compression=loaded>0 ? compression/loaded : 0,load };
        }
        catch (Exception e) { return new { fault=e.GetBaseException().GetType().Name }; }
    }

    internal object Sample(GameSession session)
    {
        float? weight=null;
        if (first.Sequence != 0 && session.Host.Module<WalkerModule>() is { } walkers &&
            walkers.TryGetHuman(first.Player,out var rig) && Live.Get(rig,"PushWeight") is float w &&
            float.IsFinite(w) && w>=0 && w<=1)
        {
            weight=w;
            if(w>.05f) samples++;
            peak=Math.Max(peak,w);
        }
        return new { player=first.Player, sequence=first.Sequence, truck=first.Value.Truck.NetworkId,
            generation=first.Value.Truck.Generation, presses, releases, samples, weight, peak, conflicting,
            surface=Surface(session) };
    }
}
