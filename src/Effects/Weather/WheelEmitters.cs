#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

internal enum PlumeSource : byte { None, Terrain, Composed, Material, Water }
internal readonly record struct WheelEmission(WheelSpray Value, PlumeSource Source, Vec Contact,
    float RimSpeed, float Age, uint Seed);

internal sealed partial class WeatherPort
{
    private readonly record struct Contact(TireContact Tire,float RimSpeed,object? Material);
    private readonly Contact[] contacts=new Contact[8];
    private readonly Dictionary<Truck,Emitters> emitters=new();
    // CrewBus drains this frame's queued messages after all wheels have
    // been read. Retain the originating observation for each wheel.
    internal WheelEmission[] LastEmissions { get; }=new WheelEmission[8];

    private sealed class Emitters
    {
        internal readonly object Vehicle;
        internal readonly object?[] Wheel=new object?[8];
        internal long Refresh;
        // Up to eight wheels per observation. Retain two windows across
        // refreshes so two nearby wheels cannot report one particle twice.
        private readonly (object? System,uint Seed)[] recent=new (object?,uint)[16];
        private int next;

        internal Emitters(object vehicle) => Vehicle=vehicle;

        internal bool NewParticle(object system,uint seed)
        {
            foreach (var item in recent)
                if (item.Seed==seed && Live.Same(item.System,system)) return false;
            recent[next]=(system,seed);
            next=(next+1)%recent.Length;
            return true;
        }

        internal void Survey(long now)
        {
            if (now<Refresh) return;
            Refresh=now+3000;
            Array.Clear(Wheel);
            var type=Live.TypeOf("Il2Cpp.TerrainParticlesManager");
            if (type==null) return;
            var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type) ?? type;
            foreach (var item in Live.Elements(Live.Call(Vehicle,"GetComponentsInChildren",native,true),16))
            {
                var manager=Live.Project(item,type);
                if (!Live.Alive(manager) || Live.Get(manager,"isActiveAndEnabled") is not true ||
                    Live.Get(manager,"wheelIndex") is not int index || index is <0 or >=8 ||
                    !Owns(manager!)) continue;
                Wheel[index]=manager;
            }
        }

        internal bool Owns(object manager) =>
            Live.Same(Vehicle,Live.Get(Live.Get(manager,"vehicleStatus"),"vehicle"));
    }

    private void Observe(Truck id,object vehicle,Action<WheelSpray> send)
    {
        if (!emitters.TryGetValue(id,out var group) || !Live.Same(group.Vehicle,vehicle))
            emitters[id]=group=new(vehicle);
        group.Survey(crew.Current.NowMs);
        object? splash=null;
        bool waterChecked=false;
        foreach (var contact in contacts)
        {
            var tire=contact.Tire;
            if (tire.Strength<=0) continue;
            if (tire.Kind==GroundKind.ShallowWater)
            {
                if (!waterChecked) { splash=Splash(vehicle); waterChecked=true; }
                TryRead(splash,group,contact,PlumeSource.Water,send);
                continue;
            }
            if (Terrain(group,contact,send)) continue;
            var shared=Live.Get(Live.Get(contact.Material,"particleEmitter"),"particleSystem");
            TryRead(shared,group,contact,PlumeSource.Material,send);
        }
    }

    private bool Terrain(Emitters group,Contact contact,Action<WheelSpray> send)
    {
        var tire=contact.Tire;
        var manager=group.Wheel[tire.Wheel];
        if (!Live.Alive(manager) || Live.Get(manager,"isActiveAndEnabled") is not true ||
            Live.Get(manager,"wheelIndex") is not int index || index!=tire.Wheel || !group.Owns(manager!) ||
            SurfaceProbe.Classify(Live.Get(manager,"currentMaterialLabel")?.ToString() ?? "")!=tire.Kind) return false;
        var primary=Live.Get(manager,"currentParticleSystem");
        if (TryRead(primary,group,contact,PlumeSource.Terrain,send)) return true;
        var bundle=Live.Get(manager,"currentComposedParticleSystemManager");
        if (!Live.Alive(bundle) || Live.Get(bundle,"isActiveAndEnabled") is false) return false;
        foreach (var item in Live.Elements(Live.Get(bundle,"particleSystems"),4))
            if (!Live.Same(item,primary) && TryRead(item,group,contact,PlumeSource.Composed,send)) return true;
        return false;
    }

    private bool TryRead(object? system,Emitters group,Contact contact,PlumeSource kind,Action<WheelSpray> send)
    {
        var tire=contact.Tire;
        if (!Live.Alive(system) || Live.Get(system,"isPaused") is true ||
            Live.Get(Live.Get(system,"gameObject"),"activeInHierarchy") is false ||
            !drops.Fresh(system!,tire.Origin,0,out var point,out var speed,out uint seed)) return false;
        if (kind is PlumeSource.Material or PlumeSource.Water)
        {
            var birth=V(point)-V(speed)*drops.Age;
            float d=Vector3.Distance(birth,V(tire.Origin));
            foreach (var other in contacts)
                if (other.Tire.Strength>0 && other.Tire.Wheel!=tire.Wheel &&
                    Vector3.Distance(birth,V(other.Tire.Origin))<=d+.01f) return false;
        }
        if (!group.NewParticle(system!,seed)) return false;
        var spray=new WheelSpray(tire.Truck,tire.Wheel,tire.Kind,point,speed,tire.Strength);
        LastEmissions[tire.Wheel]=new(spray,kind,tire.Origin,contact.RimSpeed,drops.Age,seed);
        send(spray);
        return true;
    }
}
