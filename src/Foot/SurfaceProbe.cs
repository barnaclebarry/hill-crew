using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class UnityFootPort
{
    private readonly SurfaceProbe surfaces;

    // Sample only when a boot plants. The motor deliberately ignores rigidbodies
    // as permanent terrain, but a step can land on a moving solid support.
    public bool TrySurface(Vec boot,out BootSurface surface)
    {
        surface=default;
        if (!FootMath.Valid(boot)) return false;
        try
        {
            return Masks() && Ray(boot with { Y=boot.Y+.15f },.42f,floorMask,ignore,out var hit) &&
                Live.TryPosition(Live.Get(hit,"point"),out var point) &&
                Live.TryPosition(Live.Get(hit,"normal"),out var normal) &&
                normal.Y>=.60f && point.Y<=boot.Y+.10f && WaterDepth(point,out float depth) &&
                surfaces.Read(hit,point,depth,out surface);
        }
        catch (Exception)
        {
            // An unloaded collider or missing optional projection must never stop walking.
            return false;
        }
    }
}

internal sealed class SurfaceProbe : IDisposable
{
    private readonly ICrew bus;
    private readonly Dictionary<Truck,int> trucks=new();
    private readonly IDisposable[] subscriptions;

    internal SurfaceProbe(ICrew bus)
    {
        this.bus=bus;
        subscriptions=new[]
        {
            bus.On<TruckView>(s => trucks[s.Truck]=s.Driver),
            bus.On<TruckLost>(s => trucks.Remove(s.Truck)),
            bus.On<MemberLeft>(s => trucks.Remove(s.Home)),
            bus.On<Reset>(_ => trucks.Clear())
        };
    }

    public void Dispose()
    {
        foreach (var s in subscriptions) s.Dispose();
        trucks.Clear();
    }

    internal bool Read(object hit,Vec point,float depth,out BootSurface surface)
    {
        surface=default;
        if (!float.IsFinite(depth) || depth<0 || depth>ExitSolver.MaxWaterDepth) return false;
        var body=Live.Get(hit,"rigidbody");
        Vec velocity=default;
        if (body!=null && (!Live.Alive(body) ||
            !Live.TryPosition(Live.Call(body,"GetPointVelocity",Live.Vector(point)),out velocity))) return false;

        Truck support=default;
        object local=null;
        foreach (var (key,driver) in trucks)
        {
            if (driver!=bus.Current.Me && body==null) continue;
            var vehicle=bus.FindTruck(key);
            if (!Live.Alive(vehicle)) continue;
            if (driver==bus.Current.Me) local=vehicle;
            if (body!=null && Live.Same(Live.Get(vehicle,"cachedRigidbody"),body)) support=key;
        }
        var kind=depth>0 ? GroundKind.ShallowWater : Material(local,Live.Get(hit,"collider"),point);
        if (kind==GroundKind.Unknown && support!=default) kind=GroundKind.Metal;
        surface=new BootSurface(kind,velocity,depth,support);
        return true;
    }

    // The manager can return a fallback even if the collider has no material.
    // Require the actual terrain layer or shared material in the returned config.
    // The wheel cache and the last-contacted wheel material are never consulted.
    private static GroundKind Material(object vehicle,object collider,Vec point)
    {
        if (!Live.Alive(collider)) return GroundKind.Unknown;
        var manager=Live.Get(vehicle,"groundMaterialManager");
        var hitType=Live.TypeOf("Il2CppVehiclePhysics.GroundMaterialHit");
        if (!Live.Alive(manager) || hitType==null) return GroundKind.Unknown;
        var physical=Live.Get(collider,"sharedMaterial");
        var hit=Activator.CreateInstance(hitType);
        if (!Live.Set(hit,"collider",collider) || !Live.Set(hit,"physicMaterial",physical) ||
            !Live.Set(hit,"hitPoint",Live.Vector(point))) return GroundKind.Unknown;
        var terrain=Live.Component(collider,Live.TypeOf("UnityEngine.Terrain"));
        var table=Live.Project(manager,Live.TypeOf("Il2CppVehiclePhysics.VPGroundMaterialManagerFunselektor")) ?? manager;
        bool onTerrain=Live.Alive(terrain);
        var key=onTerrain ? Live.Call(table,"GetTerrainLayerFromHit",hit,terrain) : physical;
        if (!Live.Alive(key)) return GroundKind.Unknown;
        var config=Live.Get(Live.Call(table,"GetGroundMaterial",vehicle,hit),"Config");
        var entries=Live.Get(config,onTerrain ? "TerrainLayer" : "PhysicMaterial");
        foreach (var item in Live.Elements(entries,128))
            if (Live.Same(item,key)) return Classify(Live.Get(config,"Label")?.ToString());
        return GroundKind.Unknown;
    }

    internal static GroundKind Classify(string label) => label switch
    {
        "Grass" => GroundKind.Grass,
        "Gravel" => GroundKind.Gravel,
        "Mud" or "DeepMud" => GroundKind.Mud,
        "Dirt" => GroundKind.Dirt,
        "Rock" or "LooseRock" => GroundKind.Rock,
        "WoodPlank" or "WoodTrunk" => GroundKind.Wood,
        "Snow" or "DeepSnow" or "ShallowSnow" => GroundKind.Snow,
        "Sand" or "DeepSand" or "QuickSand" => GroundKind.Sand,
        _ => GroundKind.Unknown
    };
}
