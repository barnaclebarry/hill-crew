#nullable enable
using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

// Read-only access to the same conditions and wheel contacts used by the
// vehicle. Never call an emitter, assign a material to the truck or start
// a weather transition to see if it is supported.
internal sealed partial class WeatherPort : IWeatherPort
{
    private readonly ICrew crew;
    private readonly Type? physics=Live.TypeOf("UnityEngine.Physics");
    private readonly object? ignore=UnityFootPort.EnumValue("QueryTriggerInteraction","Ignore");
    private readonly int mask;
    private readonly ParticleReadback drops=new();
    private ISurfaceProbe? ground;
    private bool warned;

    internal WeatherPort(ICrew crew)
    {
        this.crew=crew;
        int water=Live.Call(Live.TypeOf("UnityEngine.LayerMask"),"NameToLayer","Water") is int index ? index : -1;
        mask=~((1<<2) | (water>=0 ? 1<<water : 0));
    }

    public Sky ReadSky()
    {
        var scene=Live.Get(Live.TypeOf("Il2Cpp.SceneReferences"),"Instance");
        if (!Live.Alive(scene)) return default;
        var detector=Live.Get(scene,"WeatherDetector");
        return Live.Alive(detector) ? new(Live.Get(detector,"IsRaining") is true,
            Live.Get(detector,"IsSnowing") is true,Live.Get(detector,"IsSandy") is true,
            Live.Get(detector,"IsDusty") is true) : default;
    }

    public bool Clear(Vec from,Vec to)
    {
        var line=V(to)-V(from);
        float length=line.Length();
        if (physics==null || ignore==null || !float.IsFinite(length)) return false;
        if (length<=.03f) return true;
        // Exclude the walker controller (layer 2), water and triggers.
        return Live.Invoke(physics,"Raycast",out var result,Live.Vector(from),Live.Vector(Game(line/length)),
            null,length-.015f,mask,ignore) && result is false;
    }

    public void ReadTires(TruckView owner,Action<TireContact> touch,Action<WheelSpray> throwSpray)
    {
        var truck=crew.FindTruck(owner.Truck);
        if (!Live.Alive(truck)) return;
        ground??=(crew as IServiceProvider)?.GetService(typeof(ISurfaceProbe)) as ISurfaceProbe;
        Array.Clear(contacts);
        int index=-1;
        bool active=false;
        foreach (var wheel in Live.Elements(Live.Get(truck,"wheelState"),8))
        {
            ++index;
            if (Live.Get(wheel,"enabled") is not true || Live.Get(wheel,"grounded") is not true ||
                Live.Get(wheel,"angularVelocity") is not float spin || !float.IsFinite(spin)) continue;
            var contact=Live.Get(wheel,"wheelContact");
            if (Live.Get(contact,"effectiveRadius") is not float radius || radius is not (>0 and <3) ||
                MathF.Abs(radius*spin)<.65f || !Live.TryPosition(Live.Get(contact,"point"),out var groundPoint) ||
                !Live.TryPosition(Live.Get(contact,"normal"),out var normal) ||
                V(normal).LengthSquared() is not (> .9f and < 1.1f) ||
                FootMath.DistanceSquared(owner.Position,groundPoint)>64) continue;
            var material=Live.Get(wheel,"groundMaterial");
            var label=Live.Get(Live.Get(material,"Config"),"Label")?.ToString() ?? "";
            var kind=label=="Water" ? GroundKind.ShallowWater : SurfaceProbe.Classify(label);
            if (ground!=null && ground.TrySurface(groundPoint,out var support) &&
                (support.Depth>0 || kind==GroundKind.Unknown)) kind=support.Kind;
            if (kind is not (GroundKind.Snow or GroundKind.Mud or GroundKind.Sand or GroundKind.Gravel or
                GroundKind.Dirt or GroundKind.ShallowWater)) continue;
            var at=Game(V(groundPoint)+V(normal)*.035f);
            float rim=MathF.Abs(spin*radius);
            var tire=new TireContact(owner.Truck,index,kind,at,Math.Clamp(rim/14,.08f,1));
            if (kind!=GroundKind.Gravel) touch(tire);
            contacts[index]=new(tire,rim,material);
            active=true;
        }
        if (!active || owner.Driver!=crew.Current.Me || warned) return;
        try { Observe(owner.Truck,truck,throwSpray); }
        catch (Exception e)
        {
            warned=true;
            crew.Report("Weather","Tyre particle observation unavailable. "+e.GetBaseException().Message);
        }
    }

    private static object? Splash(object truck)
    {
        var type=Live.TypeOf("Il2Cpp.WaterParticlesManager");
        if (type==null) return null;
        var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type) ?? type;
        var manager=Live.Component(truck,type) ??
            Live.Project(Live.Call(truck,"GetComponentInChildren",native,true),type);
        return Live.Alive(manager) && Live.Same(truck,Live.Get(manager,"vehicle")) &&
            Live.Get(manager,"isActiveAndEnabled") is true ? Live.Get(manager,"waterSplashingParticleSystem") : null;
    }

    public void Forget(Truck truck)
    {
        emitters.Remove(truck);
        for (int i=0;i<LastEmissions.Length;i++)
            if (LastEmissions[i].Value.Truck==truck) LastEmissions[i]=default;
        Array.Clear(contacts);
    }

    public void Reset()
    {
        emitters.Clear();
        Array.Clear(contacts);
        Array.Clear(LastEmissions);
        drops.Reset();
        ground=null;
        warned=false;
    }
}
