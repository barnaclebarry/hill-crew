using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Passive dry survey and steering suggestion. The route comes from loaded
// floor and the installed trigger. No transform or vehicle writes.
internal sealed class TrailCourse
{
    private readonly ChallengeTrail trail;
    private readonly Vector3 gate,next;
    private readonly Rigidbody driver;
    private readonly TrailLegs legs;
    private readonly Vector3[] points;
    private readonly WalkerModule walker;
    private readonly Action<int,TrailRoad> report;
    private readonly Action<int,TrailAtlas,byte[]> archive;
    // Same order as the relative survey. Keep the rejection type separate
    // from the original readings so a miss never becomes a surface.
    private enum Surface : byte { Clear, Missing, RigidBody, Steep, Water, Blocked }
    private readonly List<byte> surfaces=new();
    private readonly int[] counts=new int[6];
    private readonly int mask;
    private Vector3 origin,ahead,right,goal,aim;
    private TrailRoad road;
    private TrailAtlas atlas;
    private object firstSurvey;
    private string legSurvey;
    private float pathMark;
    private long lastAdvance;
    private long missing=-1;
    private float initial,remaining,best,speed,error,peak;
    private int surveys,probes,firstMissing,widened;
    private readonly bool full;
    private bool start,second,checkpoint,descent;
    private uint attempt;
    private int index;
    internal bool Done {get;private set;}
    internal uint Id {get;}
    internal string Issue {get;private set;}="";
    private static Vector3 Flat(Vector3 p)=>new(p.x,0,p.z);
    private static float Gap(Vector3 a,Vector3 b)=>Flat(a-b).magnitude;

    internal TrailCourse(WalkerModule port,Rigidbody body,uint id,bool full=false,Action<int,TrailRoad> report=null,
        Action<int,TrailAtlas,byte[]> archive=null)
    {
        walker=port;
        this.report=report;
        this.archive=archive;
        Id=id;
        int water=LayerMask.NameToLayer("Water");
        mask=~((1<<2)|(water<0 ? 0 : 1<<water));
        var all=Resources.FindObjectsOfTypeAll<ChallengeTrail>();
        for(int i=0;i<Math.Min(256,all?.Length ?? 0);i++)
        {
            var t=all[i];
            if (t==null || !t.gameObject.scene.isLoaded || !t.isActiveAndEnabled || !t.IsInitialized ||
                t.DataId!=id || t.triggerCollider==null || !t.triggerCollider.enabled ||
                !t.triggerCollider.gameObject.activeInHierarchy || !t.triggerCollider.isTrigger) continue;
            if (trail!=null || t.confirmedInside || t.waypoints==null || t.waypoints.Count is <2 or >4096 ||
                t.waypoints[0]==null || t.waypoints[1]==null) throw new InvalidOperationException("Gate");
            trail=t;
            gate=t.triggerCollider.transform.TransformPoint(t.triggerCollider.center);
            next=t.waypoints[1].position;
            if (Gap(gate,t.waypoints[0].position)>.5f || Gap(next,gate) is not (>=12 and <=90))
                throw new InvalidOperationException("Waypoint");
        }
        if (trail==null || ChallengeTrail.ActiveTrail!=null || walker==null ||
            body.linearVelocity.magnitude>.12f) throw new InvalidOperationException("Initial");
        this.full=full;
        driver=body;
        var c=trail.triggerCollider;
        var scale=c.transform.lossyScale;
        if(c.direction!=1) throw new InvalidOperationException("VerticalGate");
        float radius=c.radius*MathF.Max(MathF.Abs(scale.x),MathF.Abs(scale.z));
        legs=new(trail.waypoints.Count,radius,Environment.TickCount64,!full);
        points=new Vector3[full ? legs.Count : 2];
        points[0]=gate;
        for(int i=1;i<points.Length;i++)
        {
            if(trail.waypoints[i]==null) throw new InvalidOperationException("UnloadedWaypoint");
            var p=points[i]=trail.waypoints[i].position;
            if(!float.IsFinite(p.y) || Gap(p,points[i-1]) is not (>=12 and <=150))
                throw new InvalidOperationException("WaypointSpacing");
        }
        initial=Gap(body.position,gate);
        Begin(body,gate);
    }

    private void Begin(Rigidbody body,Vector3 target)
    {
        if (++surveys>10+2*legs.Leg) {Issue="SurveyLimit";return;}
        goal=target;
        origin=body.position;
        ahead=Flat(goal-origin).normalized;
        right=new(ahead.z,0,-ahead.x);
        Vector3 car=Flat(body.rotation*Vector3.forward).normalized;
        float forward=Vector3.Dot(car,ahead);
        if (!(forward>.58f)) {Issue="NoForwardApproach";return;}
        best=remaining=Gap(origin,goal);
        if (remaining<10) {Issue="ShortApproach";return;}
        int exit=0;
        if(full && legs.Leg+1<points.Length)
        {
            var future=Flat(points[legs.Leg+1]-goal).normalized;
            float bend=Vector3.Dot(future,right);
            if(MathF.Abs(bend)>.34f) exit=Math.Sign(bend);
        }
        road=new(remaining,origin.y,Vector3.Dot(car,right)/forward,exit,record:report!=null);
        atlas=null;
        legSurvey=null;
        pathMark=0;
        ResetSamples();
        if(surveys==1 && remaining>=90)
        {
            var info=body.GetComponent<VehicleCustomizationController>()?.CurrentCarInfo;
            if(info!=null)
            {
                var size=info.CarColliderBounds;
                float side=MathF.Max(1.15f,size.size.x*.5f+MathF.Abs(size.center.x)+.25f);
                var future=Flat(next-gate).normalized;
                float bend=MathF.Atan2(Vector3.Dot(future,right),Vector3.Dot(future,ahead));
                if(size.size.x is >=1.5f and <=3 && side<=TrailRoad.Spacing && MathF.Abs(bend)<=1.5f)
                    atlas=new(remaining,MathF.Atan2(Vector3.Dot(car,right),forward),bend,side,archive!=null);
            }
        }
        descent=false;
        lastAdvance=Environment.TickCount64;
    }

    // After a blocked strip, make a last search using real measurements at
    // right angles to the actual curves. Keep the native waypoint centre.
    private bool TryBend(Rigidbody body,bool contour=false)
    {
        if(!full || legs.Leg==0 || !road.Refined || remaining is <24 or >150 ||
            Gap(body.position,origin)>.45f || speed>.5f) return false;
        var heading=Flat(body.rotation*Vector3.forward).normalized;
        var future=legs.Leg+1<points.Length ? Flat(points[legs.Leg+1]-goal).normalized : ahead;
        float entry=MathF.Atan2(Vector3.Dot(heading,right),Vector3.Dot(heading,ahead));
        float exit=MathF.Atan2(Vector3.Dot(future,right),Vector3.Dot(future,ahead));
        if(!(MathF.Abs(entry)<=.96f && MathF.Abs(exit)<=1.5f)) return false;
        atlas=new(remaining,entry,exit,road.Grid,archive!=null,contour);
        ResetSamples();
        return true;
    }

    private void ResetSamples()
    {
        surfaces.Clear();
        Array.Clear(counts,0,counts.Length);
    }

    // At most 65 cells per update. Dynamic objects and steep or water-covered
    // ground remain blocked. The first column can see the driver's own bumper.
    private TrailRoad.Tile Probe(float along,float across)
    {
        var tile=Probe(along,across,out var surface);
        counts[(int)surface]++;
        return tile;
    }

    private TrailRoad.Tile Probe(float along,float across,out Surface surface)
    {
        probes++;
        Vector3 p=origin+ahead*along+right*across;
        p.y=MathF.Max(origin.y,goal.y)+55;
        surface=Surface.Missing;
        if (!Physics.Raycast(p,Vector3.down,out var hit,MathF.Abs(goal.y-origin.y)+110,mask,
            QueryTriggerInteraction.Ignore)) return default;
        if (hit.rigidbody!=null) {surface=Surface.RigidBody;return default;}
        if (hit.collider==null) return default;
        var q=hit.point;
        if (hit.normal.y<.805f) {surface=Surface.Steep;return new(q.y,hit.normal.y);}
        if (walker.TryWaterSurface(new Vec(q.x,q.y,q.z),out float y) && y-q.y>.08f)
        {surface=Surface.Water;return default;}
        if (Physics.CheckSphere(q+Vector3.up*1.38f,.94f,mask,QueryTriggerInteraction.Ignore))
        {surface=Surface.Blocked;return default;}
        surface=Surface.Clear;
        return new(q.y,hit.normal.y);
    }

    private TrailRoad.Tile RelativeProbe(float along,float across)
    {
        var tile=Probe(along,across,out var surface);
        counts[(int)surface]++;
        if(archive!=null) surfaces.Add((byte)surface);
        return tile.Up==0 ? default : new(tile.Y-origin.y,tile.Up);
    }

    internal object Witness(ChallengeTrail source,string action,int tick)
    {
        if(!Live.Same(source,trail) || driver==null || Issue.Length>0) return null;
        var position=driver.position;
        legs.Witness(action,Vector3.Distance(position,gate),Vector3.Distance(position,next));
        int leg=legs.Leg;
        if(action is not ("activate" or "reached") || leg<=0 || !Live.Same(ChallengeTrail.ActiveTrail,trail) ||
            !source.IsInitialized || !source.confirmedInside || source.overlapCount<=0 ||
            source.DataId!=Id || source.waypoints?.Count!=legs.Count ||
            source.waypoints[leg]==null || Vector3.Distance(source.waypoints[leg].position,points[leg])>.5f)
            return null;
        float gap=Vector3.Distance(position,points[leg]),previous=Vector3.Distance(position,points[leg-1]);
        if(!legs.Trigger(action,tick,source.currentActiveWaypointIx,gap,previous)) return null;
        return new { leg,attempt,gap,previous,radius=legs.Radius };
    }

    // Only the mod's original local observer can promote the drive. Reaching
    // the trigger's coordinates never starts a run or passes a checkpoint.
    internal void Heard(TrailSignal value)
    {
        if(value.Trail!=Id) {Issue="OtherTrail";return;}
        var position=driver.position;
        legs.Observe(value.Step.ToString(),value.Attempt,value.Count,value.Index,value.ElapsedMs,
            Vector3.Distance(position,points[legs.Leg]),Vector3.Distance(position,points[Math.Max(0,legs.Leg-1)]));
        if(legs.Issue.Length>0) { Issue=legs.Issue;return; }
        if(value.Step==TrailStep.Start) {start=true;attempt=value.Attempt;index=value.Index;}
        checkpoint=legs.Confirmed>0;
    }

    internal int Read(Rigidbody body)
    {
        if (Issue.Length>0 || Done) return 0;
        if (!legs.Finished && (trail==null || !trail.isActiveAndEnabled || trail.DataId!=Id))
        {Issue="Unloaded";return 0;}
        var now=Environment.TickCount64;
        Vector3 position=body.position,velocity=body.linearVelocity;
        speed=Flat(velocity).magnitude;
        peak=MathF.Max(peak,speed);
        var facing=Flat(body.rotation*Vector3.forward).normalized;
        if (speed is not (>=0 and <=14) || (body.rotation*Vector3.up).y<.61f)
        {Issue="UnsafePose";return 0;}
        // Use S only while already moving forward. Never request reverse.
        int Halt()=>Vector3.Dot(facing,velocity)>1.1f ? 8 : 0;
        if (!Live.Same(driver,body)) {Issue="ChangedBody";return 0;}
        if (!legs.Finished)
        {
            if (trail.waypoints?.Count!=legs.Count || trail.waypoints[legs.Leg]==null ||
                Gap(trail.waypoints[legs.Leg].position,points[legs.Leg])>.5f)
            {Issue="ChangedGate";return 0;}
            if (start && !Live.Same(ChallengeTrail.ActiveTrail,trail))
            {
                // ActiveTrail can clear just before the delayed stock
                // completion callback. Hold the car and wait briefly.
                if(missing<0) missing=now;
                if(now-missing>3000 || ChallengeTrail.ActiveTrail!=null) Issue="Inactive";
                return Halt();
            }
            missing=-1;
        }
        switch (legs.Next(now,Gap(position,goal),speed))
        {
            case TrailLegs.Command.Stop:
                if (legs.Issue.Length>0) Issue=legs.Issue;
                else if ((legs.Finished || !full && checkpoint) && speed<1.1f) Done=true;
                return Halt();
            case TrailLegs.Command.Hold: return Halt();
            case TrailLegs.Command.Advance:
                second=true;
                Begin(body,points[legs.Leg]);
                return Halt();
        }
        if(atlas is {Done:false})
        {
            if(Gap(position,origin)>.45f || speed>.5f) {Issue="SurveyDrift";return 0;}
            if(now-lastAdvance>25000) atlas.StopSurvey();
            else atlas.Sample(RelativeProbe);
            if(atlas.Done)
            {
                archive?.Invoke(surveys,atlas,surfaces.ToArray());
                if(legs.Leg==0) firstSurvey=new {reason=atlas.Reason,plans=atlas.Plans,frames=atlas.Frames,
                    probes=atlas.Probes,expanded=atlas.Expanded,failed=atlas.FailedEdges,
                    flank=atlas.Flank,metres=atlas.Length,points=atlas.Points,turnsBack=atlas.TurnsBack,
                    absent=counts[(int)Surface.Missing],body=counts[(int)Surface.RigidBody],
                    steep=counts[(int)Surface.Steep],wet=counts[(int)Surface.Water],
                    blocked=counts[(int)Surface.Blocked],clear=counts[(int)Surface.Clear]};
                else legSurvey=(atlas.Contour ? "Contour/" : "Bend/")+atlas.Reason;
                // A late-loading map or a blocked search falls back to the
                // original rolling scans at the parked truck. No steering
                // from incomplete geometry or extra time for the attempt.
                if(!atlas.Reached)
                {
                    if(legs.Leg==0) {atlas=null;ResetSamples();}
                    else if(!atlas.Contour && atlas.Reason=="Disconnected" && TryBend(body,true))
                        return Halt(); // Both local passes share the same 25 s stationary limit.
                    else Issue="NoDryApproach";
                }
                lastAdvance=now;
            }
            return Halt();
        }
        if (atlas==null && !road.Finished)
        {
            road.Sample(Probe);
            if (road.Finished)
            {
                report?.Invoke(surveys,road);
                if (!road.Reached)
                {
                    firstMissing=road.Row+1;
                    if (road.Wider() is TrailRoad wide)
                    {
                        road=wide;
                        widened++;
                        ResetSamples();
                        return Halt();
                    }
                    if (road.Row*road.Step<60)
                    {
                        var info=body.GetComponent<VehicleCustomizationController>()?.CurrentCarInfo;
                        if (info!=null && road.Fit(info.CarColliderBounds.size.x,info.CarColliderBounds.center.x)
                            is TrailRoad fit)
                        {
                            road=fit;
                            ResetSamples();
                            return Halt();
                        }
                        if(full && legs.Leg>0 && road.Refine() is TrailRoad dense)
                        {
                            road=dense;
                            ResetSamples();
                            return Halt();
                        }
                        if(!TryBend(body)) Issue="NoDryApproach";
                    }
                }
                lastAdvance=now;
            }
            return Halt();
        }
        remaining=Gap(position,goal);
        float along=Vector3.Dot(position-origin,ahead);
        float across=Vector3.Dot(position-origin,right);
        if(atlas!=null)
        {
            if(!atlas.Guide(new(along,across),speed,out var point,out descent)) {Issue="OffLane";return 0;}
            aim=origin+ahead*point.X+right*point.Y;
            if(atlas.Progress>pathMark+.45f) {lastAdvance=now;pathMark=atlas.Progress;}
            best=MathF.Min(best,remaining);
            if (now-lastAdvance>7500) {Issue="NoProgress";return 0;}
        }
        else
        {
            if (remaining<best-.45f) {lastAdvance=now;best=remaining;}
            if (now-lastAdvance>7500) {Issue="NoProgress";return 0;}
            if (MathF.Abs(across-road.Across(along))>5 || along< -3 || along>road.Step*road.Row+2.5f)
            {Issue="OffLane";return 0;}
            if (!road.Reached && road.Step*road.Row-along<road.ResurveyLead)
            {
                if (speed<1.2f) Begin(body,goal);
                return Halt();
            }
            float look=road.Fitted ? Math.Clamp(3.6f+.55f*speed,4,6) : Math.Clamp(4.5f+.68f*speed,5,9);
            float mark=Math.Clamp(along+look,0,road.Row*road.Step);
            aim=origin+ahead*mark+right*road.Across(mark);
            descent=road.Descending(along);
        }
        var target=Flat(aim-position).normalized;
        error=MathF.Atan2(target.x*facing.z-target.z*facing.x,Vector3.Dot(facing,target));
        if (!(MathF.Abs(error)<1.45f)) {Issue="Heading";return 0;}
        float limit=remaining<10 || descent ? 2.25f : MathF.Abs(error)>.27f || velocity.y< -1.7f ? 3.7f : 5.75f;
        if(road.Fitted) limit=MathF.Min(limit,3.5f);
        int keys=TrailRoad.Controls(error,body.angularVelocity.y,speed,limit,false);
        return (keys&8)!=0 && Halt()==0 ? keys&~8 : keys;
    }

    internal object Sample()=>new
    {
        id=Id, initial, gate=At(gate), target=At(goal), aim=At(aim), next=At(next),
        stage=Done ? "Stopped" : (legs.Finished || !full && checkpoint) ? "Braking" :
            atlas is {Done:false} || atlas==null && road?.Finished!=true ? "Survey" :
            second ? "Checkpoint" : "Gate",
        firstSurvey,pathMark,
        full,leg=legs.Leg,confirmed=legs.Confirmed,terminal=legs.Finished,latest=legs.Index,
        reached=legs.Reached,started=legs.Started,firstMarker=legs.FirstMarker,firstIndex=legs.FirstIndex,
        remaining, best, speed, peak, error, start, second, attempt, index, checkpoint, surveys, probes,
        row=road?.Row, rows=road?.Rows, firstMissing, mapped=road?.Reached, widened,
        halfWidth=road?.Width*road?.Pitch,spacing=road?.Pitch,fitted=road?.Fitted,
        legSurvey,flank=road?.Grid,wet=counts[(int)Surface.Water],blocked=counts[(int)Surface.Blocked],
        absent=counts[(int)Surface.Missing],dynamicHits=counts[(int)Surface.RigidBody],
        clearLanes=road?.ClearAtEnd,lead=road?.ResurveyLead,
        missing=road?.Missing, steep=road?.Steep, banked=road?.Banked, descent, issue=Issue
    };
}
