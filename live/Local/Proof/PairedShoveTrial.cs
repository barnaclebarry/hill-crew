using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.VehicleActions;
using HillCrew.V1;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Read-only observation of two different accepted H presses. The original
// single-person observer intentionally rejects concurrent contributors.
internal static class PairedShoveTrial
{
    private sealed class Brace
    {
        internal ShoveApplied first;
        internal int presses,releases,samples;
        internal float peak;
        internal long pressed,released;
        internal int firstTick,lastTick;
    }
    private static readonly Dictionary<int,Brace> braces=new();
    private static string driver,role;
    private static ICrew watched;
    private static object front,rear;
    private static bool conflict,plotted;
    private static Truck truck;
    private static int both;

    internal static void Watch(ICrew bus,ICollection<IDisposable> records,string run)
    {
        // FieldProof is initialized with the session ID, while FieldMod
        // already has the verified private directory for the same session.
        if (Guid.TryParseExact(run,"N",out _))
            run=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HillCrew","Field","27598189","runs",run);
        var marker=Path.Combine(run,"pair-shove");
        if (!File.Exists(marker)) return;
        driver=File.ReadAllText(marker).Trim();
        role=Environment.GetEnvironmentVariable("HILL_FIELD_ROLE");
        if (role is not ("Host" or "Guest") || driver is not ("Host" or "Guest") ||
            Path.GetFileName(run)!=Environment.GetEnvironmentVariable("HILL_FIELD_RUN")) return;
        watched=bus;
        records.Add(bus.On<Reset>(_=>conflict=true));
        records.Add(bus.On<ShoveApplied>(s=>
        {
            if (s.Player<=0 || s.Sequence==0 || truck==default || truck!=s.Value.Truck) {conflict=true;return;}
            int tick=Il2Cpp.OverlandNetworkRunner.Instance?.NetworkRunner?.Tick.Raw ?? 0;
            if (!braces.TryGetValue(s.Player,out var b))
            {
                if (braces.Count==2 || !s.Value.Active) {conflict=true;return;}
                braces.Add(s.Player,b=new Brace{first=s,pressed=Environment.TickCount64,firstTick=tick});
            }
            if (s.Sequence!=b.first.Sequence || b.releases>0) conflict=true;
            if (s.Value.Active) b.presses++;
            else {b.releases++;b.released=Environment.TickCount64;b.lastTick=tick;}
        }));
    }

    private static Vec V(Vector3 x)=>new(x.x,x.y,x.z);
    private static Vector3 U(Vec x)=>new(x.X,x.Y,x.Z);
    private static Point P(Vec x)=>new(x.X,x.Y,x.Z);

    // Measure a separate walk and a palm-height, normal-facing patch for
    // each player. Both must be able to walk up to the same end of the car.
    private static object Plot(IFootGround road,Rigidbody body,Vector3 feet,int sign)
    {
        var origin=body.position;
        var f=body.rotation*Vector3.forward;
        f.y=0; f=f.normalized;
        var right=new Vector3(f.z,0,-f.x);
        var outward=f*sign;
        float side=Vector3.Dot(feet-origin,right);
        float lane=role=="Host" ? -.55f : .55f;
        var turn=origin+right*side+outward*3.85f;
        var corner=origin+right*lane+outward*3.85f;
        Vector3 last=feet;
        bool Walk(ref Vector3 target)
        {
            var from=last;
            int count=Mathf.CeilToInt(Vector3.Distance(from,target)/.24f);
            if (count is <1 or >48) return false;
            for(int i=1;i<=count;i++)
            {
                var p=Vector3.Lerp(from,target,(float)i/count);
                p.y=last.y;
                if (!road.TryFloor(V(p),out var floor) || !ExitSolver.Walkable(floor) ||
                    MathF.Abs(floor.Height-last.y)>.22f || floor.WaterDepth>0) return false;
                p.y=floor.Height;
                if (!road.CanStand(V(p),ExitSolver.Radius,ExitSolver.Height)) return false;
                last=p;
            }
            target=last;
            return true;
        }
        if (!Walk(ref turn) || !Walk(ref corner)) return null;
        foreach(float height in new[]{.95f,.8f,1.12f,.67f})
        {
            if (!Physics.Raycast(corner+Vector3.up*height,-outward,out var hit,3f,~(1<<2),
                QueryTriggerInteraction.Ignore) || hit.collider==null || !Live.Same(hit.rigidbody,body) ||
                Vector3.Dot(outward,hit.normal)<.65f || MathF.Abs(hit.normal.y)>.7f) continue;
            var stand=hit.point+outward*.64f;
            last=corner;
            if (!Walk(ref stand) || hit.point.y-stand.y is <.56f or >1.55f) continue;
            var eye=stand+Vector3.up*1.55f;
            var to=hit.point-eye;
            if (!Physics.Raycast(eye,to.normalized,out var visible,to.magnitude+.08f,~(1<<2),
                QueryTriggerInteraction.Ignore) || !Live.Same(visible.rigidbody,body) ||
                Vector3.Distance(visible.point,hit.point)>.14f) continue;
            return new {turn=At(turn),corner=At(corner),stand=At(stand),aim=At(hit.point),normal=At(hit.normal)};
        }
        return null;
    }

    internal static object Sample(GameSession session)
    {
        if (watched==null || session?.Host?.Bus!=watched || !FieldSaves.Selected) return null;
        try
        {
            if (session.Host.Module<WalkerModule>() is not WalkerModule walkers ||
                Live.Get(walkers,"actors") is not IDictionary actors || actors.Count!=2 ||
                Live.Get(walkers,"port") is not IFootGround road ||
                session.Host.Module<VehicleActionsModule>() is not VehicleActionsModule actions ||
                Live.Get(actions,"local") is not HillCrew.V1.Pose pose ||
                pose.Player!=watched.Current.Me || !walkers.Grounded) return null;
            Truck target=default;
            foreach(DictionaryEntry entry in actors)
            {
                if (Live.Get(entry.Value,"State") is not CrewState state || state.Mode!=Mode.Walking ||
                    state.Seat!=-1 || state.Home.Generation==0) return null;
                if ((state.Player==pose.Player)==(driver==role)) target=state.Home;
            }
            if (target.Generation==0 || watched.FindTruck(target) is not VehicleBase car ||
                car.CachedFusionPlayer?.Object is not { } obj || !obj.IsValid || obj.Id.Raw!=target.NetworkId ||
                car.cachedRigidbody is not { } body) return null;
            if (!plotted && pose.SpeedMps<.1f && body.linearVelocity.magnitude<.12f)
            {
                truck=target;
                front=Plot(road,body,U(pose.Position),1);
                rear=Plot(road,body,U(pose.Position),-1);
                plotted=true;
            }
            object offer=null;
            object[] args={null};
            if (Live.Invoke(actions,"Offer",out var found,args) && found is true && args[0] is Shove shove)
                offer=new {truck=shove.Truck.NetworkId,generation=shove.Truck.Generation,
                    point=P(shove.Contact),direction=P(shove.Direction)};
            var list=new List<object>();
            int braced=0;
            foreach (var b in braces.Values)
            {
                var a=b.first;
                float weight=walkers.TryGetHuman(a.Player,out var rig) && Live.Get(rig,"PushWeight") is float w &&
                    w is >=0 and <=1 ? w : -1;
                if (weight>.05f) {b.samples++;if (b.releases==0) braced++;}
                b.peak=Math.Max(b.peak,weight);
                list.Add(new {player=a.Player,sequence=a.Sequence,point=P(a.Value.Contact),
                    direction=P(a.Value.Direction),truck=a.Value.Truck.NetworkId,generation=a.Value.Truck.Generation,
                    b.presses,b.releases,b.samples,b.peak,weight,b.pressed,b.released,b.firstTick,b.lastTick});
            }
            if (braced==2) both++;
            return new {driver,truck=target.NetworkId,generation=target.Generation,front,rear,offer,plotted,
                conflict=conflict || target!=truck,authority=obj.HasStateAuthority,dynamicBody=!body.isKinematic,
                mass=body.mass,both,braces=list};
        }
        catch(Exception e) {return new {fault=e.GetBaseException().GetType().Name};}
    }
}
