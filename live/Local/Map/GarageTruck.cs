using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Single read of the actual spawned home truck. No requests to the crew,
// no movement or placement, no paths or native hierarchy names in output.
internal static class GarageTruck
{
    private static Vec V(Vector3 point)=>new(point.x,point.y,point.z);

    private static object Layout(object cabin)
    {
        if (cabin==null || Live.Get(cabin,"Slots") is not CabinSeat[] seats) return null;
        var points=new List<object>();
        if (Live.Get(cabin,"Evidence") is Array evidence)
            foreach (var p in evidence)
                if (Live.Get(p,"Local") is Vec local)
                    points.Add(new {kind=Live.Get(p,"Kind")?.ToString(),local});
        return new {complete=Live.Get(cabin,"Complete") is true,basis=Live.Get(cabin,"Basis"),
            count=seats.Length,points};
    }

    private static object Cabin(SeatModule seats,Truck key,VehicleBase car,bool matched)
    {
        var root=car.transform;
        var type=Live.TypeOf("HillCrew.Seats.CabinLayout");
        var cached=Layout(Live.Call(seats,"Cabin",key));
        var refreshed=Layout(Live.Call(type,"Read",key,car,seats.Layout));
        var meshes=matched ? new GarageMeshes(car,root) : null;
        int nodes=0,active=0,examined=0,depth=0,disabled=0;
        var suppressed=new Dictionary<string,int>();
        string limit=null;
        var points=new List<object>();
        // Count the whole hierarchy once, including unused trim. Only
        // children of active nodes are examined by the production scan.
        void Inspect(Transform t,int level,bool parentActive)
        {
            if (level>40 || nodes>=4096 || t==null) { limit??="survey cap"; return; }
            nodes++;
            depth=Math.Max(depth,level);
            if (parentActive) examined++;
            bool mounted=t.gameObject.activeInHierarchy;
            if (mounted)
            {
                active++;
                if (active>768) limit??="active nodes";
                if (level>18) limit??="depth";
            }
            var part=level>0 ? Live.Call(type,"Kind",t.name) : null;
            if (part!=null)
            {
                var r=t.GetComponent<Renderer>();
                if (!mounted || r!=null && !r.enabled)
                {
                    disabled++;
                    var category=part.ToString();
                    suppressed.TryGetValue(category,out int count);
                    suppressed[category]=count+1;
                }
                else if (points.Count<64)
                {
                    var center=r==null ? t.position : r.bounds.center;
                    points.Add(new {kind=part.ToString(),node=nodes,level,renderer=r!=null,
                        point=At(root.InverseTransformPoint(center))});
                }
                else limit??="points";
            }
            if (mounted) meshes?.Observe(t,part!=null);
            for (int i=0,n=t.childCount;i<n;i++)
            {
                if (nodes>=4096) { limit??="survey cap"; break; }
                Inspect(t.GetChild(i),level+1,mounted);
            }
        }
        Inspect(root,0,true);
        return new {cached,refreshed,nodes,active,examined,depth,limit,disabled,suppressed,points,
            meshes=meshes?.Summary()};
    }

    private static object Bed(WalkerModule walker,Truck key,VehicleBase car,CarInfo info)
    {
        var body=car.cachedRigidbody;
        var bounds=info.CarColliderBounds;
        var extents=bounds.extents;
        var center=bounds.center;
        var points=new List<object>();
        int candidates=0;
        if (info.hasBed && body!=null && extents.z is >=1.25f and <=5 && extents.y is >.3f and <4 &&
            extents.x is >=.55f and <=2.5f)
        {
            var rotation=body.rotation;
            var inverse=Quaternion.Inverse(rotation);
            var origin=body.position;
            foreach (float part in new[] {.12f,.24f,.36f,.48f,.60f})
            foreach (float x in new[] {0f,-.2f,.2f})
            {
                var from=center+new Vector3(x,extents.y+.3f,-part*extents.z);
                if (!Physics.Raycast(origin+rotation*from,rotation*Vector3.down,out var hit,2*extents.y+.6f,
                    ~(1<<2),QueryTriggerInteraction.Ignore) || !Live.Same(body,hit.rigidbody)) continue;
                var p=inverse*(hit.point-origin);
                var n=inverse*hit.normal;
                var contact=new RideContact(key,V(p),V(n));
                bool support=walker.ResolveSupport(contact,out _,out _,out _);
                bool bed=support && walker.IsBed(contact);
                if (bed) ++candidates;
                points.Add(new {point=At(p),normal=At(n),support,bed});
            }
        }
        return new {hasBed=info.hasBed,center=At(center),extents=At(extents),candidates,points};
    }

    internal static bool TryRead(uint expected,out object sample,out bool matched)
    {
        sample=null;
        matched=false;
        if (Live.Get(Melon<CrewMod>.Instance,"session") is not GameSession s || s.Host?.Complete!=true ||
            s.Solo || !s.Scripted || Live.Get(s,"self") is not CrewState {Mode:Mode.Driving} me ||
            me.Player!=s.Host.Bus.Current.Me || !s.Host.Bus.Current.IsHost || me.Home!=me.Current ||
            s.Host.Module<SeatModule>() is not { } seats || s.Host.Module<WalkerModule>() is not { } walker ||
            s.Host.Bus.FindTruck(me.Home) is not VehicleBase car || car==null ||
            car.CachedFusionPlayer?.Object is not { } obj || !obj.IsValid || !obj.HasStateAuthority ||
            !obj.HasInputAuthority || obj.Id.Raw!=me.Home.NetworkId || !Live.Same(s.Runner,obj.Runner) ||
            !obj.Runner.IsRunning || obj.Runner.IsResimulation) return false;
        var controller=car.GetComponent<VehicleCustomizationController>();
        bool direct=controller!=null;
        if (!direct) controller=car.GetComponentInChildren<VehicleCustomizationController>();
        if (!direct && controller!=null && !Live.Same(controller.GetComponentInParent<VehicleBase>(),car))
            controller=null;
        var info=controller?.CurrentCarInfo;
        matched=info!=null && info.ItemId==expected;
        object cabin,bed=null;
        try { cabin=Cabin(seats,me.Home,car,matched); }
        catch (Exception e) { cabin=new {error=e.GetBaseException().GetType().Name}; }
        if (info!=null)
        {
            try { bed=Bed(walker,me.Home,car,info); }
            catch (Exception e) { bed=new {hasBed=info.hasBed,error=e.GetBaseException().GetType().Name}; }
        }
        sample=new {frame=Time.frameCount,id=me.Home.NetworkId,generation=me.Home.Generation,
            direct,vehicle=info?.ItemId,matched,cabin,bed};
        return true;
    }
}
