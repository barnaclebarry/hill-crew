// Synthetic component surfaces for Test-FleetStage only. Deliberately no
// vertices, asset-instantiating accessors, setters or scene API.
using System;
using System.Diagnostics;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace Il2CppVehiclePhysics
{
    internal sealed record VehicleBase(IntPtr Pointer);
}

namespace Il2CppInterop.Runtime
{
    internal static class Il2CppType { internal static Type Of<T>()=>typeof(T); }
}

namespace UnityEngine
{
    internal readonly record struct Vector3(float x,float y,float z)
    {
        public static Vector3 operator +(Vector3 a,Vector3 b)=>new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    internal readonly record struct Bounds(Vector3 center,Vector3 extents);
    internal sealed record Mesh(string name,Bounds bounds);
    internal class Component
    {
        private static int next;
        public IntPtr Pointer { get; }=new(++next);
        public T TryCast<T>() where T:class=>this as T;
    }
    internal sealed class MeshFilter:Component
    {
        public Mesh sharedMesh { get; }
        public MeshFilter(Mesh mesh)=>sharedMesh=mesh;
    }
    internal sealed record Material(string name);
    internal readonly record struct Matrix(float side)
    {
        public Vector3 MultiplyPoint3x4(Vector3 p)
        {
            // Local mirror, rotation and three different scales. Then
            // rotate the whole truck by a non-right angle and translate.
            var x=side-1.6f*p.x+.3f*p.z;
            var y=.75f+1.25f*p.y;
            var z=-.7f+1.2f*p.x+.4f*p.z;
            return new(64+.8f*x+.6f*z,28+y,27-.6f*x+.8f*z);
        }
    }
    internal class Renderer:Component
    {
        public bool enabled=true,forceRenderingOff,isPartOfStaticBatch,isVisible=true;
        public int staticBatchIndex;
        public Bounds localBounds,bounds;
        public Matrix localToWorldMatrix=new(.4f);
        public Material sharedMaterial;
    }
    internal sealed class MeshRenderer:Renderer { }
    internal sealed class SkinnedMeshRenderer:Renderer
    {
        public Mesh sharedMesh;
    }
    internal sealed class Transform
    {
        public Transform gameObject=>this;
        public bool activeInHierarchy=true;
        public VehicleBase Parent=new(new IntPtr(70));
        public string name="private_node";
        public Renderer Renderer=new MeshRenderer();
        public MeshFilter Filter;
        public MeshFilter Alternate;
        public bool Fault,NoTypedFilter,NoNativeFilter,NoTypedRenderer,Outdated;
        public T GetComponentInParent<T>() where T:class => Parent as T;
        public T GetComponent<T>() where T:class
        {
            if (Fault) throw new InvalidOperationException("private_error");
            if (Outdated && typeof(T)==typeof(MeshFilter)) throw new MissingMethodException("private_method");
            return (NoTypedRenderer ? null : Renderer as T) ?? (NoTypedFilter ? null : Filter as T);
        }
        public Component GetComponent(Type t)=>t==typeof(MeshFilter)
            ? (NoNativeFilter ? null : Alternate??Filter) : t.IsInstanceOfType(Renderer) ? Renderer : null;
        public Vector3 InverseTransformPoint(Vector3 p)=>
            new(.8f*(p.x-64)-.6f*(p.z-27),p.y-28,.6f*(p.x-64)+.8f*(p.z-27));
    }
}

namespace HillCrew.Local
{
    internal static class FieldSurvey
    {
        internal readonly record struct Point(float x,float y,float z);
    }
    public static class GarageMeshesTests
    {
        public static object Sample(string test)
        {
            long tick=0;
            long Clock()=>test=="budget" ? (tick+=Stopwatch.Frequency) : 0;
            var probe=new GarageMeshes(new VehicleBase(new IntPtr(70)),new Transform(),Clock);
            var box=new Bounds(new(.1f,.2f,-.2f),new(.1f,.15f,.4f));
            Transform Part(string name,Bounds? b=null)=>new(){Filter=new(new Mesh(name,b??box))};
            Transform Batched(string name)
            {
                var part=Part(name);
                var r=part.Renderer;
                r.isPartOfStaticBatch=true;
                r.localBounds=box;
                r.bounds=new(r.localToWorldMatrix.MultiplyPoint3x4(box.center),new(.248f,.1875f,.248f));
                return part;
            }
            if (test=="normal")
            {
                probe.Observe(Part("private_Rear_Bench"),false);
                var door=Part("private_Metal");
                door.name="private_Rear_Door";
                probe.Observe(door,true);
                var pane=Part("private_surface");
                pane.Renderer.sharedMaterial=new("private_Side-Glass");
                pane.Renderer.enabled=false;
                probe.Observe(pane,false);
                probe.Observe(new Transform {Renderer=new SkinnedMeshRenderer {
                    localBounds=box,sharedMesh=new("private_backrest",default),forceRenderingOff=true}},false);
                var left=Part("private Seat");
                left.Renderer.localToWorldMatrix=new(-.4f);
                probe.Observe(left,false);
                probe.Observe(Part("private cushion"),false);
                probe.Observe(Part("private glass"),false);
            }
            else if (test=="reject")
            {
                probe.Observe(new Transform {activeInHierarchy=false,Fault=true},false);
                foreach(var parent in new VehicleBase[]{new(new IntPtr(71)),new(IntPtr.Zero),null})
                    probe.Observe(new Transform {Parent=parent,Fault=true},false);
                probe.Observe(new Transform {Fault=true},false);
                foreach(var text in new[]{"seatbelt","bench cargo","door_handle","window seal",
                        "seat-rack","chair_trigger","hinge","mirror glass","light glass","plain"})
                    probe.Observe(Part(text),false);
                var wrong=Part("Bench");
                wrong.name="private_belt";
                probe.Observe(wrong,false);
                probe.Observe(new Transform {name="Door"},false);
                probe.Observe(new Transform {name="Bench",Renderer=new SkinnedMeshRenderer()},false);
                var batched=Part("door");
                batched.Renderer.isPartOfStaticBatch=true;
                probe.Observe(batched,false);
                probe.Observe(Part("seat",default(Bounds)),false);
                foreach(float bad in new[]{-1f,1000f,float.NaN,float.PositiveInfinity})
                    probe.Observe(Part("seat",new(default,new Vector3(.2f,bad,.3f))),false);
                var malformed=Part("bench");
                malformed.Renderer.localToWorldMatrix=new(float.NaN);
                probe.Observe(malformed,false);
                probe.Observe(Part("window"),false);
            }
            else if (test=="batch")
            {
                for (int n=0;n<53;n++)
                {
                    var part=Batched(n switch {4=>"private_cockpit",5=>"private_combined_Seat",_=>"private_surface"});
                    if (n==0) {part.name="private_Bench";part.Renderer.staticBatchIndex=3;}
                    if (n==1) part.Renderer.sharedMaterial=new("private_glass");
                    if (n==2) part.Renderer.enabled=false;
                    if (n==3) part.Renderer.forceRenderingOff=true;
                    if (n==4) part.Renderer.isVisible=false;
                    if (n==6) part.Filter=new(new("private_Seat",new(default,new(9,8,7))));
                    probe.Observe(part,n==0);
                }
            }
            else if (test=="missing")
            {
                var empty=new Transform{Filter=new(null)};
                probe.Observe(empty,false);
                var detached=Part("private_Seat");
                detached.Renderer=null;
                probe.Observe(detached,false);
                probe.Observe(new Transform {name="private_Door"},true);
                var gone=Batched("private_trim");
                gone.Renderer.isPartOfStaticBatch=false;
                gone.Filter=null;
                gone.Renderer.sharedMaterial=new("private_sideglass");
                probe.Observe(gone,false);
                var shifted=Batched("private_Seat");
                shifted.Renderer.bounds=new(new(63,28,26),new(.248f,.1875f,.248f));
                probe.Observe(shifted,false);
                var scaled=Batched("private_Seat");
                scaled.Renderer.bounds=new(scaled.Renderer.bounds.center,new(.4f,.8f,.4f));
                probe.Observe(scaled,false);
                var inactive=Batched("private_Seat");
                inactive.Renderer.isVisible=false;
                inactive.name="private_bench";
                inactive.Filter=null;
                probe.Observe(inactive,false);
            }
            else if (test=="alternate")
            {
                var native=Part("private_Bench");
                native.NoTypedFilter=native.NoTypedRenderer=true;
                probe.Observe(native,false);
                var generic=Part("private_Glass");
                generic.NoNativeFilter=true;
                probe.Observe(generic,false);
                var different=Part("private_Door");
                different.Alternate=new(new("private_alternative",box));
                probe.Observe(different,false);
                var missing=Part("private_Cushion");
                missing.Outdated=true;
                probe.Observe(missing,false);
            }
            else
            {
                var item=test switch {
                    "errors"=>new Transform {Fault=true},
                    "lookup"=>new Transform {Outdated=true},
                    "nodes"=>new Transform {Renderer=null},
                    "renderers"=>Part("plain"),
                    "budget" or "boxes"=>Part("bench"),
                    _=>throw new ArgumentException()
                };
                for(int i=0;i<850;i++) probe.Observe(item,false);
            }
            return probe.Summary();
        }
    }
}
