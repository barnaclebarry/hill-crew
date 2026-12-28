using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppVehiclePhysics;
using Il2CppInterop.Runtime;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Optional one-shot garage observation. These bounds describe render assets,
// never usable seats. Only aggregate counters and typed measurements escape.
internal sealed class GarageMeshes
{
    private readonly VehicleBase car;
    private readonly Transform root;
    private readonly Func<long> clock;
    private long spent;
    private int nodes,renderers,sharedMeshes,foreign,invalid,failed;
    private int solid,skinned,other,disabled,hidden,unseen,displayed;
    private int batched,indexed,noFilter,noShared,unpaired,unpairedShared;
    private int nativeRenderer,nativeFilter,typedFilter,disagreement,lookupErrors;
    private int fallback,unrendered,disjoint,badBounds,classified,sharedAgreement;
    private string limit;
    private readonly List<Box> boxes=new();
    // named means the unmodified transform-name pass also recognized this node.
    // A material is only a hint. It can cover several parts of a single mesh.
    private readonly record struct Box(string kind,string source,bool named,bool active,
        bool enabled,bool hidden,bool skinned,bool visible,string basis,Point center,Point extents);

    internal GarageMeshes(VehicleBase car,Transform root,Func<long> clock=null)
    {
        this.car=car;
        this.root=root;
        this.clock=clock ?? Stopwatch.GetTimestamp;
    }

    // Counts overlap. 'batched' is the Unity flag, 'indexed' a positive
    // batch index. 'sharedAgreement' compares only the two local boxes.
    // The visibility flag covers any camera and does not attest seat use.
    internal object Summary()=>new
    {
        nodes,renderers,sharedMeshes,foreign,invalid,failed,limit,boxes,
        components=new {solid,skinned,other,batched,indexed,noFilter,noShared,unpaired,unpairedShared},
        visibility=new {disabled,hidden,unseen,displayed},
        lookup=new {nativeRenderer,nativeFilter,typedFilter,disagreement,lookupErrors},
        bounds=new {fallback,unrendered,disjoint,badBounds,classified,sharedAgreement}
    };

    // Keep the time spent on this extra observation separate from the
    // existing hierarchy walk. A bad rendering component cannot stop it.
    internal void Observe(Transform node,bool named)
    {
        if (limit!=null) return;
        if (nodes>=768) { limit="nodes"; return; }
        long start=clock();
        try { Read(node,named); }
        catch (Exception e) when (LookupFailure(e)) { Unsupported(); }
        catch (Exception) { if (++failed>=8) limit="errors"; }
        finally
        {
            spent+=clock()-start;
            if (spent>=Stopwatch.Frequency/50) limit??="budget";
        }
    }

    private void Read(Transform node,bool named)
    {
        if (node==null) return;
        bool active=node.gameObject.activeInHierarchy;
        if (!active) return;
        ++nodes;
        var owner=node.GetComponentInParent<VehicleBase>();
        if (owner==null || owner.Pointer==IntPtr.Zero || owner.Pointer!=car.Pointer) { ++foreign; return; }
        Renderer renderer=Typed<MeshRenderer>(node);
        SkinnedMeshRenderer skin=null;
        if (renderer==null) renderer=skin=Typed<SkinnedMeshRenderer>(node);
        if (renderer==null)
        {
            // The concrete type overload takes a different generated path.
            // Restrict migration evidence to counts. Never pair a filter
            // with a renderer on another node, even under the same truck.
            var component=Native<Renderer>(node);
            if (component!=null)
            {
                renderer=component.TryCast<MeshRenderer>();
                if (renderer==null) renderer=skin=component.TryCast<SkinnedMeshRenderer>();
                if (renderer==null) ++other;
                else ++nativeRenderer;
            }
            if (renderer==null)
            {
                var loose=Typed<MeshFilter>(node);
                if (loose!=null)
                {
                    ++unpaired;
                    if (loose.sharedMesh!=null) ++unpairedShared;
                }
                return;
            }
        }
        if (renderers>=320) { limit="renderers"; return; }
        ++renderers;
        bool enabled=renderer.enabled,off=renderer.forceRenderingOff,visible=renderer.isVisible;
        if (!enabled) ++disabled;
        if (off) ++hidden;
        if (!visible) ++unseen;
        bool shown=enabled && !off && visible;
        if (shown) ++displayed;
        bool batch=renderer.isPartOfStaticBatch;
        if (batch) ++batched;
        if (renderer.staticBatchIndex>0) { ++indexed; batch=true; }

        // Shared references only. Neither .mesh nor .material is safe here.
        Mesh mesh=null;
        if (skin!=null)
        {
            ++skinned;
            mesh=skin.sharedMesh;
            if (mesh==null) ++noShared;
        }
        else
        {
            ++solid;
            var generic=Typed<MeshFilter>(node);
            var direct=Native<MeshFilter>(node);
            if (generic==null && direct!=null) ++nativeFilter;
            if (generic!=null && direct==null) ++typedFilter;
            if (generic!=null && direct!=null && generic.Pointer!=direct.Pointer)
            { ++disagreement; ++invalid; return; }
            var filter=generic!=null ? generic : direct;
            if (filter==null) ++noFilter;
            else if ((mesh=filter.sharedMesh)==null) ++noShared;
        }
        if (mesh!=null) ++sharedMeshes;
        bool alternative=batch || mesh==null;
        // The camera can be on the hood, looking away from its own cabin.
        // Culling alone doesn't invalidate an enabled component with a
        // shared mesh. A missing mesh needs an observed renderer as well.
        if (alternative && (!enabled || off || !visible && mesh==null)) { ++unrendered; ++invalid; return; }

        // A batch asset can span many parts. Ignore its label unless the
        // original local box agrees tightly with the renderer. For every
        // fallback also check the world AABB, even if the node is named.
        var bounds=alternative || skin!=null ? renderer.localBounds : mesh.bounds;
        string asset="",part=Key(node.name);
        if (!alternative) asset=Key(mesh.name);
        else if (mesh!=null)
        {
            var original=mesh.bounds;
            if (Same(original.center,bounds.center) && Same(original.extents,bounds.extents))
            {
                ++sharedAgreement;
                string label=Key(mesh.name);
                if (!label.Contains("combined") && !label.Contains("batch")) asset=label;
            }
        }
        if (Trim(asset) || Trim(part)) return;
        string kind=Kind(asset),source="mesh";
        if (kind==null) { kind=Kind(part); source="node"; }
        if (kind==null)
        {
            var shared=renderer.sharedMaterial;
            if (shared!=null)
            {
                string surface=Key(shared.name);
                if (Trim(surface)) return;
                kind=Kind(surface);
                source="material";
            }
        }
        if (kind!=null) ++classified;
        if (kind==null && !alternative) return;
        if (!Project(renderer,bounds,alternative,out var center,out var extent)) { ++invalid; return; }
        if (alternative) ++fallback;
        if (kind==null) return;
        if (boxes.Count>=40) { limit="boxes"; return; }
        boxes.Add(new Box(kind,source,named,active,enabled,off,skin!=null,visible,
            alternative || skin!=null ? "renderer" : "mesh",Round(center),Round(extent)));
    }

    private static bool LookupFailure(Exception e) =>
        e is NotSupportedException or MissingMemberException or InvalidCastException or TypeLoadException;

    private void Unsupported()
    {
        if (++lookupErrors>=8) limit??="lookup";
    }

    private T Typed<T>(Transform node) where T:Component
    {
        if (limit!=null) return null;
        try { return node.GetComponent<T>(); }
        catch (Exception e) when (LookupFailure(e)) { Unsupported(); return null; }
    }

    private T Native<T>(Transform node) where T:Component
    {
        if (limit!=null) return null;
        try
        {
            var component=node.gameObject.GetComponent(Il2CppType.Of<T>());
            return component!=null ? component.TryCast<T>() : null;
        }
        catch (Exception e) when (LookupFailure(e)) { Unsupported(); return null; }
    }

    private bool Project(Renderer renderer,Bounds bounds,bool verify,out Vector3 center,out Vector3 extent)
    {
        center=extent=default;
        var e=bounds.extents;
        if (!Finite(bounds.center) || !Finite(e) || e.x<0 || e.y<0 || e.z<0 || e.x+e.y+e.z<.001f)
        { ++badBounds; return false; }
        var matrix=renderer.localToWorldMatrix;
        var c=matrix.MultiplyPoint3x4(bounds.center);
        var x=matrix.MultiplyPoint3x4(bounds.center+new Vector3(e.x,0,0));
        var y=matrix.MultiplyPoint3x4(bounds.center+new Vector3(0,e.y,0));
        var z=matrix.MultiplyPoint3x4(bounds.center+new Vector3(0,0,e.z));
        if (verify)
        {
            var world=renderer.bounds;
            var half=world.extents;
            if (half.x<0 || half.y<0 || half.z<0 || half.x+half.y+half.z<.001f ||
                !Same(c,world.center) || !Same(Abs(x-c)+Abs(y-c)+Abs(z-c),half))
            { ++disjoint; return false; }
        }
        // Project directly into the truck frame, avoiding a second rotation
        // of the larger world-aligned box. Preserve negative and unequal scale.
        center=root.InverseTransformPoint(c);
        extent=Abs(root.InverseTransformPoint(x)-center)+Abs(root.InverseTransformPoint(y)-center)+
            Abs(root.InverseTransformPoint(z)-center);
        if (!WithinTruck(center) || !WithinTruck(extent) || extent.x+extent.y+extent.z<.001f)
        { ++badBounds; return false; }
        return true;
    }

    // Permit centimetre rounding in the two independently computed boxes.
    private static bool Same(Vector3 a,Vector3 b)=>MathF.Abs(a.x-b.x)<=.01f &&
        MathF.Abs(a.y-b.y)<=.01f && MathF.Abs(a.z-b.z)<=.01f;

    private static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
    private static bool WithinTruck(Vector3 p)=>Finite(p)&&MathF.Abs(p.x)<=16&&MathF.Abs(p.y)<=16&&MathF.Abs(p.z)<=16;
    private static Vector3 Abs(Vector3 p)=>new(MathF.Abs(p.x),MathF.Abs(p.y),MathF.Abs(p.z));
    private static Point Round(Vector3 p)=>new(MathF.Round(p.x,4),MathF.Round(p.y,4),MathF.Round(p.z,4));
    private static string Key(string text)=>text is {Length:>0 and <=192}
        ? text.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant() : "";

    private static bool Trim(string label)=>label.Contains("belt") || label.Contains("handle") ||
        label.Contains("hinge") || label.Contains("rack") || label.Contains("mirror") ||
        label.Contains("collider") || label.Contains("trigger") || label.Contains("spare") ||
        label.Contains("cargo") || label.Contains("light") || label.Contains("lamp") ||
        label.Contains("decal") || label.Contains("wiper") || label.Contains("seal");

    private static string Kind(string label)
    {
        if (label.Contains("bench")) return "Bench";
        if (label.Contains("backrest") || label.Contains("seatback")) return "Backrest";
        if (label.Contains("cushion")) return "Cushion";
        if (label.Contains("seat") || label.Contains("chair")) return "Seat";
        if (label.Contains("window") || label.Contains("sideglass") || label.Contains("doorglass")) return "Window";
        if (label.Contains("glass")) return "Glass";
        if (label.Contains("door")) return "Door";
        if (label.Contains("interior") || label.Contains("cockpit") || label.Contains("cabin")) return "Interior";
        return null;
    }
}
