using System;
using HillCrew.V1;
using UnityEngine;

namespace Il2CppVehiclePhysics
{
    // Projection-only stubs for the public 27598189 hit properties.
    public sealed class GroundMaterialHit
    {
        public object collider { get; set; }
        public object physicMaterial { get; set; }
        public Vector3 hitPoint { get; set; }
    }
}

namespace UnityEngine
{
    public sealed class Terrain { }
}

namespace HillCrew.Foot.Tests
{
    using Il2CppVehiclePhysics;

    public static partial class Program
    {
        private sealed class Patch
        {
            public object sharedMaterial=new();
            public Terrain terrain;
            public object GetComponent(Type t) => t==typeof(Terrain) ? terrain : null;
        }

        private sealed class Table
        {
            internal readonly object[] layers={ new(),new() };
            internal bool fallback;
            internal int calls;
            public object GetTerrainLayerFromHit(GroundMaterialHit hit,Terrain terrain)
                => hit.hitPoint.x<0 ? layers[0] : layers[1];
            public object GetGroundMaterial(object car,GroundMaterialHit hit)
            {
                ++calls;
                var patch=(Patch)hit.collider;
                int index=hit.hitPoint.x<0 ? 0 : 1;
                object key=fallback ? new object() : layers[index];
                var config=new
                {
                    Label=patch.terrain==null ? "WoodPlank" : index==0 ? "Grass" : "Snow",
                    TerrainLayer=new[] { key },
                    PhysicMaterial=new[] { fallback ? new object() : hit.physicMaterial }
                };
                return new { Config=config };
            }
        }

        private sealed class Platform
        {
            // Angular speed around Y plus linear velocity in +Z.
            public Vector3 GetPointVelocity(Vector3 p) => new(p.z,0,3-p.x);
        }

        private static void SurfaceProbeTests()
        {
            var bus=new Bus();
            var road=new Table();
            var deck=new Platform();
            var home=new { groundMaterialManager=road };
            var away=new { cachedRigidbody=deck };
            bus.Lookup=t => t==T2 ? home : t==T1 ? away : null;
            using var surfaces=new SurfaceProbe(bus);
            bus.Emit(View);
            bus.Emit(View with { Truck=T2, Driver=2 });
            var patch=new Patch { terrain=new Terrain() };
            var hit=new { collider=patch };
            var left=new Vec(-.1f,0,0);
            var right=new Vec(.1f,0,0);
            Test(surfaces.Read(hit,left,0,out var a) && a.Kind==GroundKind.Grass &&
                surfaces.Read(hit,right,0,out var b) && b.Kind==GroundKind.Snow && road.calls==2,
                "independent left and right contacts across a terrain boundary");
            road.fallback=true;
            Test(surfaces.Read(hit,left,0,out a) && a.Kind==GroundKind.Unknown,"unmatched layer ignores fallback");
            patch.terrain=null;
            Test(surfaces.Read(hit,right,0,out a) && a.Kind==GroundKind.Unknown,"unmatched material ignores fallback");
            road.fallback=false;
            Test(surfaces.Read(hit,right,0,out a) && a.Kind==GroundKind.Wood,"matched solid plank");
            Test(surfaces.Read(hit,right,.01f,out a) && a.Kind==GroundKind.ShallowWater && a.Depth==.01f &&
                surfaces.Read(hit,left,ExitSolver.MaxWaterDepth,out a) && a.Kind==GroundKind.ShallowWater &&
                !surfaces.Read(hit,left,ExitSolver.MaxWaterDepth+.001f,out _) &&
                !surfaces.Read(hit,left,float.NaN,out _) && !surfaces.Read(hit,left,-.01f,out _),
                "water only at measured walking depths");
            var point=new Vec(1,0,2);
            var truck=new { rigidbody=deck };
            Test(surfaces.Read(truck,point,0,out a) && a.Kind==GroundKind.Metal && a.Support==T1 &&
                FootMath.DistanceSquared(new Vec(2,0,2),a.Velocity)==0,
                "a rider with the same point velocity has no relative motion even on a turning truck");
            Test(surfaces.Read(new { rigidbody=deck, collider=patch },point,0,out a) &&
                a.Kind==GroundKind.Wood && a.Support==T1,"material on a truck overrides metal");
            bus.Emit(new TruckLost(T1));
            Test(surfaces.Read(truck,point,0,out a) && a.Support==default && a.Kind==GroundKind.Unknown,
                "discard stale support identity");
            Test(!surfaces.Read(new { rigidbody=new object() },point,0,out _),"missing point velocity fails closed");
            bus.Emit(new Reset(1,"end"));
            Test(surfaces.Read(hit,right,0,out a) && a.Kind==GroundKind.Unknown,"no stale material table on reset");
            foreach (var (name,kind) in new[]
            {
                ("Dirt",GroundKind.Dirt), ("Gravel",GroundKind.Gravel), ("DeepMud",GroundKind.Mud),
                ("QuickSand",GroundKind.Sand), ("Sand",GroundKind.Sand), ("LooseRock",GroundKind.Rock),
                ("ShallowSnow",GroundKind.Snow), ("WoodTrunk",GroundKind.Wood), ("Ice",GroundKind.Unknown),
                ("Woodland",GroundKind.Unknown), ("Water",GroundKind.Unknown), (null,GroundKind.Unknown)
            }) Test(SurfaceProbe.Classify(name)==kind,"stock material "+name);

            using var port=new UnityFootPort(bus);
            Physics.Depth=0;
            Test(port.TrySurface(new Vec(0,.09f,0),out a) && a.Kind==GroundKind.Unknown &&
                !port.TrySurface(new Vec(0,.3f,0),out _) &&
                !port.TrySurface(new Vec(0,-.12f,0),out _) &&
                !port.TrySurface(new Vec(float.NaN,0,0),out _),"only boot-height support");
            Physics.Depth=.2f;
            Test(port.TrySurface(new Vec(0,.09f,0),out a) && a.Depth==.2f &&
                a.Kind==GroundKind.ShallowWater,"actual water query feeds boot response");
            Physics.Depth=0;
        }
    }
}
