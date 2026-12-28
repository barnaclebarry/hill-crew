using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Observe only streamed challenge components. Never call a mission, trigger,
// restart, interaction, completion or save method from the survey.
internal sealed class TrailSurvey
{
    private sealed class Gate
    {
        internal readonly ChallengeTrail Trail;
        internal readonly Vector3 Center;
        internal readonly float Distance;
        internal readonly bool Ready;
        internal Gate(ChallengeTrail trail,Vector3 center,float distance,bool ready)
        {
            Trail=trail; Center=center; Distance=distance; Ready=ready;
        }
    }
    private object survey;
    private Gate watched;
    private Truck home;
    private long next;
    private int samples;

    internal object Sample(CrewBus bus,CrewState actor)
    {
        if (!FieldSaves.Selected || actor.Mode is not (Mode.Driving or Mode.Riding) ||
            bus.FindTruck(actor.Current) is not VehicleBase vehicle || vehicle==null) return null;
        var body=vehicle.cachedRigidbody;
        if (body==null || !body.gameObject.activeInHierarchy) return null;
        long now=Environment.TickCount64;
        if (home!=actor.Current) {home=actor.Current; samples=0; survey=null; watched=null; next=0;}
        if (now>=next && samples<3 && body.linearVelocity.magnitude<=.12f)
        {
            next=now+1500;
            samples++;
            try { survey=Scan(body); }
            catch (Exception e) { survey=new {ready=false,issue=e.GetBaseException().GetType().Name}; }
        }
        return survey;
    }

    // Keep the original surveyed gate. While streaming, never substitute a
    // nearer one or invoke a mission to learn whether that gate was crossed.
    internal object Contact(CrewBus bus,CrewState actor)
    {
        try
        {
            if (!FieldSaves.Selected || watched==null || home!=actor.Current ||
                actor.Mode is not (Mode.Driving or Mode.Riding) ||
                bus.FindTruck(home) is not VehicleBase vehicle || vehicle==null) return null;
            var t=watched.Trail;
            var body=vehicle.cachedRigidbody;
            var owner=vehicle.CachedFusionPlayer?.Object;
            if (t==null || !t.gameObject.scene.isLoaded || body==null || !Valid(body.position) ||
                owner==null || !owner.IsValid || owner.Id.Raw!=home.NetworkId) return null;
            var c=t.triggerCollider;
            int own=0;
            var colliders=t.contactColliders;
            for(int i=0;i<Math.Min(32,colliders?.Length ?? 0);i++)
                if(colliders[i]!=null && Live.Same(colliders[i].attachedRigidbody,body)) own++;
            int raw=t.currentActiveWaypointIx;
            var list=t.waypoints;
            var mark=raw>=0 && list!=null && raw<list.Count ? list[raw] : null;
            var data=t.objectiveData;
            return new
            {
                trail=t.DataId, truck=home.NetworkId, generation=home.Generation, initialized=t.IsInitialized,
                enabled=c!=null && c.enabled && c.isTrigger && c.gameObject.activeInHierarchy,
                input=owner.HasInputAuthority, authority=owner.HasStateAuthority, inside=t.confirmedInside,
                overlap=t.overlapCount, own, active=Live.Same(t,ChallengeTrail.ActiveTrail), index0=raw,
                gateM=Vector3.Distance(body.position,watched.Center),
                markerM=mark==null || !Valid(mark.position) ? (float?)null : Vector3.Distance(body.position,mark.position),
                objectiveActive=data?.IsActive, completed=data?.Completed, interactions=data?.InteractionCount
            };
        }
        catch (Exception e) {return new {issue=e.GetBaseException().GetType().Name};}
    }

    private static bool Valid(Vector3 p)=>float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
    private static Vector3 Flat(Vector3 p)=>new(p.x,0,p.z);
    private static float Component(Vector3 v,int axis)=>MathF.Abs(axis==0 ? v.x : axis==1 ? v.y : v.z);

    private static object Describe(Gate gate,Vector3 origin,Vector3 ahead,bool detail)
    {
        var t=gate.Trail;
        var c=t.triggerCollider;
        var scale=c!=null ? c.transform.lossyScale : Vector3.one;
        int axis=c!=null ? c.direction : 1;
        float radius=c==null ? 0 : c.radius*MathF.Max(Component(scale,(axis+1)%3),Component(scale,(axis+2)%3));
        float height=c==null ? 0 : MathF.Max(c.height*Component(scale,axis),2*radius);
        var waypoints=t.waypoints;
        int count=waypoints?.Count ?? 0;
        var route=new List<Point?>();
        for(int i=0; i<Math.Min(detail ? 48 : 2,count);i++)
        {
            var point=waypoints[i];
            route.Add(point!=null && Valid(point.position) ? At(point.position) : null);
        }
        var objective=t.objectiveData;
        var delta=Flat(gate.Center-origin);
        return new
        {
            trail=t.DataId, ready=gate.Ready, initialized=t.IsInitialized, enabled=t.isActiveAndEnabled,
            trigger=c!=null && c.isTrigger, live=c!=null && c.enabled && c.gameObject.activeInHierarchy,
            inside=t.confirmedInside, radius,height,axis, gate=At(gate.Center), gap=gate.Distance,
            forward=Vector3.Dot(delta,ahead), right=Vector3.Dot(delta,new Vector3(ahead.z,0,-ahead.x)),
            count, route, index0=t.currentActiveWaypointIx,
            active=Live.Same(t,ChallengeTrail.ActiveTrail), objectiveActive=objective?.IsActive,
            completed=objective?.Completed, interactions=objective?.InteractionCount,
            abandonment=(Live.Project(t.Info,typeof(ChallengeTrailInfo)) as ChallengeTrailInfo)?.AbandonmentDistance
        };
    }

    // Read existing approach bays only. No activation, reservation, restart,
    // spawn or objective operation belongs to this observer.
    private static object RestartBays(Gate gate,out object details)
    {
        details=null;
        try
        {
            var bays=gate.Trail.restartSpawnPoints;
            if (bays==null || bays.Count>16) return null;
            var result=new List<object>();
            int free=0;
            float? nearest=null;
            for (int i=0;i<bays.Count;i++)
            {
                var bay=bays[i];
                if (bay==null || !Valid(bay.transform.position)) continue;
                var delta=Flat(gate.Center-bay.transform.position);
                var facing=Flat(bay.transform.forward).normalized;
                var front=bay.FrontTransform;
                var nose=front==null ? default : Flat(front.position-bay.transform.position);
                bool enabled=bay.isActiveAndEnabled,occupied=bay.IsOccupied,reserved=bay.IsInUseForSpawn;
                if (enabled && !occupied && !reserved)
                {
                    free++;
                    nearest=MathF.Min(nearest ?? float.MaxValue,delta.magnitude);
                }
                result.Add(new {bay=i,enabled,occupied,reserved,
                    radius=bay.colliderRadius,remaining=delta.magnitude,forward=Vector3.Dot(facing,delta),
                    right=Vector3.Dot(new Vector3(facing.z,0,-facing.x),delta),nose=nose.magnitude,
                    alignment=Vector3.Dot(facing,nose.normalized),height=bay.transform.position.y-gate.Center.y});
            }
            details=result;
            return new {total=bays.Count,free,nearest};
        }
        catch (Exception) {return null;}
    }

    // A coarse direct line to help choose a route for the real driver. These
    // centre rays cannot certify wheel clearance, collision or a drivable path.
    private static object Line(Vector3 origin,Gate gate)
    {
        int water=LayerMask.NameToLayer("Water");
        int mask=~((1<<2)|(water<0 ? 0 : 1<<water));
        int steps=Math.Min(96,Mathf.CeilToInt(gate.Distance/2.5f));
        float prior=origin.y, steepest=0;
        int traced=0;
        for (int i=1;i<=steps;i++)
        {
            float along=MathF.Min(i*2.5f,gate.Distance);
            var p=origin+Flat(gate.Center-origin).normalized*along;
            p.y=prior+3;
            if (!Physics.Raycast(p,Vector3.down,out var hit,7,mask,QueryTriggerInteraction.Ignore))
                return new {traced,steepest,issue="NoGround",along,point=At(p)};
            if (hit.rigidbody!=null || !(hit.normal.y>.01f))
                return new {traced,steepest,issue="Obstacle",along,point=At(hit.point)};
            steepest=MathF.Max(steepest,MathF.Acos(MathF.Min(hit.normal.y,1))*180/MathF.PI);
            if (hit.normal.y<.69f || MathF.Abs(hit.point.y-prior)>1.6f)
                return new {traced,steepest,issue="Slope",along,point=At(hit.point)};
            prior=hit.point.y;
            traced++;
        }
        return new {traced,steepest,issue=gate.Distance>240 ? "Partial" : "Sampled"};
    }

    private object Scan(Rigidbody body)
    {
        var origin=body.position;
        var ahead=Flat(body.rotation*Vector3.forward).normalized;
        var all=Resources.FindObjectsOfTypeAll<ChallengeTrail>();
        var gates=new List<Gate>();
        int rejected=0;
        int total=all?.Length ?? 0;
        for (int i=0;i<Math.Min(256,total);i++)
        {
            try
            {
                var t=all[i];
                if (t==null || !t.gameObject.scene.isLoaded) continue;
                var c=t.triggerCollider;
                var center=c!=null ? c.transform.TransformPoint(c.center) : t.transform.position;
                if (!Valid(center)) { rejected++; continue; }
                var ready=t.isActiveAndEnabled && t.IsInitialized && t.DataId!=0 &&
                    c!=null && c.enabled && c.gameObject.activeInHierarchy && c.isTrigger &&
                    t.waypoints!=null && t.waypoints.Count is >0 and <=4096;
                gates.Add(new(t,center,Flat(center-origin).magnitude,ready));
            }
            catch (Exception) {rejected++;}
        }
        gates.Sort((a,b)=>a.Distance.CompareTo(b.Distance));
        var entries=new List<object>();
        var goal=gates.Find(g=>g.Ready);
        watched=goal;
        foreach (var g in gates)
        {
            if (entries.Count>=8 && g!=goal) continue;
            try { entries.Add(Describe(g,origin,ahead,g==goal)); }
            catch (Exception) {rejected++;}
        }
        object departures=null,restarts=null;
        var truckSize=TruckSize(body);
        if(goal!=null)
        {
            departures=Departures(goal.Center,origin,out var sites);
            restarts=RestartBays(goal,out var bays);
            if(samples>=2)
                ChallengeTrial.Departures(new {trail=goal.Trail.DataId,truck=home.NetworkId,
                    generation=home.Generation,truckSize,departures,sites,restarts,bays});
        }
        return new {ready=goal!=null, samples, origin=At(origin), forward=At(ahead), total, loaded=gates.Count,
            capped=total>256,rejected, entries, nearest=goal?.Trail.DataId,
            departures,restarts,truckSize,
            line=goal==null ? null : Line(origin,goal)};
    }

    private static Point? TruckSize(Rigidbody body)
    {
        try
        {
            var info=body.GetComponent<VehicleCustomizationController>()?.CurrentCarInfo;
            return info!=null && Valid(info.CarColliderBounds.size) ? At(info.CarColliderBounds.size) : null;
        }
        catch (Exception) { return null; }
    }

    // Passive candidates only. A free bay and the location's stock flag
    // cannot establish final map eligibility. Never request or reserve one.
    private static object Departures(Vector3 goal,Vector3 origin,out object details)
    {
        var options=new List<object>();
        int rejected=0,sitesSeen=0,eligible=0,free=0;
        float? nearest=null;
        try
        {
            var sites=Resources.FindObjectsOfTypeAll<SpawnablePointOfInterest>();
            for (int i=0;i<Math.Min(sites?.Length ?? 0,128) && options.Count<96;i++)
            {
                try
                {
                    var site=sites[i];
                    if (site==null || !site.gameObject.scene.isLoaded || !site.isActiveAndEnabled ||
                        !site.IsInitialized || site.DataId==0) continue;
                    string kind=Live.Project(site,typeof(Cabin))!=null ? "Cabin" :
                        Live.Project(site,typeof(Merchant))!=null ? "Merchant" :
                        Live.Project(site,typeof(Portal))!=null ? "Portal" : "";
                    if (kind=="") continue;
                    var points=site.spawnPoints;
                    bool allowed=site.CanSpawnAtLocation;
                    sitesSeen++;
                    if(allowed) eligible++;
                    for (int j=0;j<Math.Min(points?.Count ?? 0,16) && options.Count<96;j++)
                    {
                        var bay=points[j];
                        if (bay==null || !bay.isActiveAndEnabled || !Valid(bay.transform.position)) continue;
                        var p=bay.transform.position;
                        var delta=Flat(goal-p);
                        var facing=Flat(bay.transform.forward).normalized;
                        bool occupied=bay.IsOccupied,reserved=bay.IsInUseForSpawn;
                        if(allowed && !occupied && !reserved)
                        {
                            free++;
                            nearest=MathF.Min(nearest ?? float.MaxValue,delta.magnitude);
                        }
                        options.Add(new {kind,allowed,site=site.DataId,bay=j,occupied,
                            reserved,from=Flat(p-origin).magnitude,remaining=delta.magnitude,
                            forward=Vector3.Dot(facing,delta)});
                    }
                }
                catch (Exception) {rejected++;}
            }
        }
        catch (Exception) {rejected++;}
        details=options;
        return new {sitesSeen,total=options.Count,eligible,free,nearest,rejected};
    }
}
