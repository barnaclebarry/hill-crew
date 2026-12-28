using System;
using System.Reflection;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

internal static class SwimTrial
{
    // At most 480 sectors, ten per active snapshot. A hit is a possible
    // destination, never proof of a connected bank, entry or return.
    private static readonly int[] radii={4,8,12,16,22,28,38,50,64,80,96,120,150,185,225};
    private static int index,hits;
    private static bool bound;
    private static Vector3 origin,heading,deep,turn;
    private static readonly List<Vector3> turns=new();
    private static readonly List<object> blocked=new();
    private static bool aisle;
    private static int lane,detour;
    private static float corner;
    private static int checkedPaths;
    private static object firstBlocked;
    private static int beyond;
    private static object course,bank,nearShore;
    private static BankPath map;
    private static Vector3 mapStart,mapAhead;
    private static float mapLevel;
    private static int noFloor,noClear,noBank;
    internal static bool FarEnabled {get;set;}
    private static FarBankSurvey far;
    private static int PathLimit=>map==null ? 48 : 10;
    internal static void Reset()
    {
        index=hits=beyond=0;
        map=null;
        far=null;
        noFloor=noClear=noBank=0;
        bank=course=nearShore=firstBlocked=null;
        aisle=false;
        lane=detour=0;
        turns.Clear();
        blocked.Clear();
        checkedPaths=0;
        origin=default;
        var type=Live.TypeOf("Il2Cpp.WaterBodyRegistry");
        bound=type!=null && Array.Exists(type.GetMethods(BindingFlags.Public|BindingFlags.Static),
            m=>m.Name=="TryGetWaterSurface" && m.GetParameters().Length==2);
    }

    private static bool LocalComplete => !bound || (course==null ? index>=radii.Length*32 : bank!=null || beyond>=48);
    private static bool Complete => LocalComplete && (!FarEnabled || course==null || far?.Done==true);

    // A dry turn in front of both bumpers prevents the diagonal toward the
    // lake from cutting through the walker's own truck. Reject blocked aisles.
    private static void Aisle(RoofTrial.Rider r)
    {
        if (r.Bus.FindTruck(r.Home) is not VehicleBase vehicle || vehicle.cachedRigidbody==null) return;
        var body=vehicle.cachedRigidbody;
        var ahead=body.rotation*Vector3.forward;
        ahead.y=0;
        ahead=ahead.normalized;
        // The first aisle opens 3.7 m ahead but the direct turn crossed
        // an obstruction. Continue along the same verified ground, looking
        // for an alternate turn. Never skip over a blocked head or step.
        float start=Vector3.Dot(origin-body.position,ahead);
        if (!(start is >=-3 and <=3.4f)) return;
        var last=origin;
        float distance=0;
        foreach (float reach in new[]{3.7f,5.3f,7.2f,9.5f,12f,15f})
        {
            float end=reach-start;
            while (distance<end)
            {
                distance=MathF.Min(end,distance+.32f);
                var p=origin+ahead*distance;
                p.y=last.y;
                if (!r.Trail.TryFloor(RoofTrial.World(p),out var floor) || !ExitSolver.Walkable(floor) ||
                    floor.WaterDepth>0 || MathF.Abs(floor.Height-last.y)>.32f) return;
                last=new Vector3(p.x,floor.Height,p.z);
                if (!r.Trail.CanStand(RoofTrial.World(last),ExitSolver.Radius,ExitSolver.Height)) return;
            }
            turns.Add(last);
        }
    }

    // The normal floor ray can see a bed 1.46 m below the toes. At the
    // measured 1.71 m-deep near shore that gap is only .36 m. Continue into
    // the lake until a moving swimmer can traverse a clear no-floor interval.
    private static bool Open(RoofTrial.Rider r,Vector3 point,Vector3 approach,float surface,int mask)
    {
        for (int step=0;step<4;step++)
        {
            var q=point+(approach-point).normalized*(step*.60f);
            var floating=new Vec(q.x,surface-1.35f,q.z);
            if (!r.Walker.TryWaterSurface(floating,out var level) || MathF.Abs(level-surface)>.08f ||
                r.Trail.TryFloor(floating,out _) ||
                Physics.Raycast(new Vector3(q.x,surface+.5f,q.z),Vector3.down,3.50f,mask,QueryTriggerInteraction.Ignore) ||
                !r.Trail.CanStand(floating,ExitSolver.Radius,ExitSolver.Height)) return false;
        }
        return true;
    }

    // No movement or simulated capsule here. Screen the actual approach for
    // a continuous walk, shallow wade and entry. The live player still has
    // to reach the far point, tread and walk back using both real controllers.
    private static bool Approach(RoofTrial.Rider r,Vector3 from,Vector3 end,int mask,bool dry,out float height)
    {
        height=from.y;
        int steps=Mathf.CeilToInt(Vector3.Distance(from,end)/.40f);
        if (steps is <1 or >175) return false;
        float prior=from.y;
        bool waded=false,swam=false;
        for (int i=1;i<=steps;i++)
        {
            var p=Vector3.Lerp(from,end,(float)i/steps);
            var hit=Physics.Raycast(new Vector3(p.x,prior+1.6f,p.z),Vector3.down,out var floor,5f,mask,QueryTriggerInteraction.Ignore);
            var wet=r.Walker.TryWaterSurface(new Vec(p.x,prior,p.z),out float water);
            bool Reject(string reason)
            {
                if (!dry && detour==0 && i>=32 && !swam) corner=MathF.Min(20,.78f*Vector3.Distance(turn,p));
                var stop=new {reason,step=i,at=At(p),via=At(from),detour,prior,hit,wet,
                    ground=hit ? (float?)floor.point.y : null,up=hit ? (float?)floor.normal.y : null};
                firstBlocked??=stop;
                if (blocked.Count<6) blocked.Add(stop);
                return false;
            }
            if (hit && floor.rigidbody!=null || !hit && !wet) return Reject("Support");
            float depth=wet ? (hit ? water-floor.point.y : 5) : 0;
            if (dry && depth>0) return Reject("WetTurn");
            if (depth>=1.40f) { if (!waded) return Reject("Entry"); swam=true; }
            else if (swam || !hit || floor.normal.y<.74f) return Reject("Bank");
            else if (depth>.42f) waded=true;
            float y=swam ? water-1.35f : floor.point.y;
            if (MathF.Abs(y-prior)>.42f ||
                !r.Trail.CanStand(new Vec(p.x,y,p.z),ExitSolver.Radius,ExitSolver.Height)) return Reject("Clearance");
            prior=y;
        }
        height=prior;
        return dry || swam;
    }

    private static void ContinueBank(RoofTrial.Rider r,int mask)
    {
        Vector3 side=new(mapAhead.z,0,-mapAhead.x);
        BankPath.Tile Probe(float along,float across)
        {
            var p=mapStart+mapAhead*along+side*across;
            var from=p;
            from.y=MathF.Max(mapStart.y,mapLevel)+6;
            bool hit=Physics.Raycast(from,Vector3.down,out var f,28,mask,QueryTriggerInteraction.Ignore);
            if (hit && f.rigidbody!=null) { noFloor++;return default; }
            p.y=hit ? MathF.Max(f.point.y,mapLevel-1.35f) : mapLevel-1.35f;
            var wet=r.Walker.TryWaterSurface(RoofTrial.World(p),out float level) && MathF.Abs(level-mapLevel)<.08f;
            if (!hit && !wet) { noFloor++;return default; }
            float depth=wet ? (hit ? level-f.point.y : 5) : 0;
            if (depth<1.4f && (!hit || f.normal.y<.74f)) { noBank++;return default; }
            p.y=depth>=1.4f ? level-1.35f : f.point.y;
            if (!r.Trail.CanStand(RoofTrial.World(p),ExitSolver.Radius,ExitSolver.Height))
            { noClear++;return default; }
            return new(p.y,depth,true);
        }
        for(int i=0;i<3 && !map.Done;i++) map.Step(Probe);
        if (map.Path is not { Count: >0 and <=20 }) return;
        var path=new List<Point>();
        foreach (var p in map.Path)
        {
            deep=mapStart+mapAhead*(p.Row*BankPath.Cell)+side*(p.Col*BankPath.Cell);
            deep.y=p.Height;
            path.Add(At(deep));
        }
        path.RemoveAt(path.Count-1);
        if (r.Trail.TryFloor(RoofTrial.World(deep),out _)) return;
        var d=deep-origin;
        d.y=0;
        heading=d.normalized;
        course=new {point=At(deep),surface=mapLevel,radius=d.magnitude,
            via=At(mapStart),path,bearing=MathF.Atan2(d.x,d.z)*180/MathF.PI};
        deep.y=mapLevel;
        if (FarEnabled) far=new FarBankSurvey(r,mask,mapStart,path,deep);
    }

    private static void Search(RoofTrial.Rider r)
    {
        if (Complete || !r.Local || !r.Walker.Grounded) return;
        if (index==0 && lane==0 && detour==0)
        {
            origin=r.Feet;
            Aisle(r);
            aisle=turns.Count!=0;
        }
        int layer=LayerMask.NameToLayer("Water");
        int mask=~((1<<2)|(layer<0 ? 0 : 1<<layer));
        if (map!=null && !map.Done) {ContinueBank(r,mask);return;}
        if (LocalComplete && FarEnabled && far!=null) {far.Advance(r,mask);return;}
        for (int n=0;n<10 && !LocalComplete;n++)
        {
            if (course!=null)
            {
                var next=deep+heading*++beyond;
                if (beyond<2 || !Physics.Raycast(next+Vector3.up*2,Vector3.down,out var dry,3,mask,QueryTriggerInteraction.Ignore) ||
                    dry.rigidbody!=null || dry.normal.y<.76f || dry.point.y<deep.y-.08f) continue;
                var groundAt=RoofTrial.World(dry.point);
                if (r.Trail.TryFloor(groundAt,out var f) && ExitSolver.Walkable(f) && f.WaterDepth==0 &&
                    r.Trail.CanStand(groundAt,ExitSolver.Radius,ExitSolver.Height))
                    bank=new { point=At(dry.point), beyond };
                continue;
            }
            int probe=index++, current=lane, bend=detour, priorPaths=checkedPaths;
            lane=detour=0;
            float theta=(probe%32)*MathF.PI/16;
            heading=new Vector3(MathF.Sin(theta),0,MathF.Cos(theta));
            var near=origin+heading*radii[probe/32];
            bool ground=Physics.Raycast(near+Vector3.up*18,Vector3.down,out var bed,86,mask,QueryTriggerInteraction.Ignore);
            if (!r.Walker.TryWaterSurface(RoofTrial.World(near),out var level) &&
                (!ground || !r.Walker.TryWaterSurface(RoofTrial.World(bed.point),out level))) continue;
            if (current==0 && bend==0) hits++;
            if (MathF.Abs(level-origin.y)>45 || ground && (level-bed.point.y<1.52f || bed.rigidbody!=null)) continue;
            var at=new Vec(near.x,level-1.35f,near.z);
            if (!r.Walker.TryWaterSurface(at,out float again) || MathF.Abs(again-level)>.08f ||
                !r.Trail.CanStand(at,ExitSolver.Radius,ExitSolver.Height)) continue;
            nearShore??=new {point=RoofTrial.P(at),surface=level,radius=radii[probe/32],
                bed=ground ? (float?)bed.point.y : null,bearing=theta*180/MathF.PI};
            if (!aisle || checkedPaths>=PathLimit || radii[probe/32]>64) continue;
            turn=turns[current];
            detour=bend;
            if (bend==0) corner=0;
            for (int extension=0;extension<=16;extension+=2)
            {
                var candidate=near+heading*extension;
                candidate.y=level;
                var approach=turn;
                // Two dry aisles reached 19-21 m before a blocked bank.
                // Move the line a few metres either side of that obstruction.
                // Require the intermediate bend to be reached on foot on dry
                // land, and the final line to pass all original water gates.
                if (bend!=0)
                {
                    var d=candidate-turn;
                    d.y=0;
                    d=d.normalized;
                    float offset=(bend%2==0 ? 1 : -1)*((bend+1)/2)*1.8f;
                    approach+=d*corner+new Vector3(d.z,0,-d.x)*offset;
                }
                if (!Open(r,candidate,approach,level,mask)) continue;
                checkedPaths++;
                if (bend!=0)
                {
                    if (!Approach(r,turn,approach,mask,true,out float y)) break;
                    approach.y=y;
                }
                if (!Approach(r,approach,candidate,mask,false,out _))
                {
                    // The first two aisle turns were blocked almost at once.
                    // Start a bounded connected survey from the verified dry
                    // third turn, without extending the field timeout.
                    if (map==null && bend==0 && current==Math.Min(2,turns.Count-1))
                    {
                        mapStart=turn;
                        mapAhead=candidate-turn;
                        mapAhead.y=0;
                        mapLevel=level;
                        map=new BankPath(turn.y,mapAhead.magnitude);
                        mapAhead=mapAhead.normalized;
                    }
                    break;
                }
                deep=candidate;
                if (FarEnabled) far=new FarBankSurvey(r,mask,approach,new List<Point>(),deep);
                var target=deep-Vector3.up*1.35f;
                course=new {point=At(target),surface=level,radius=radii[probe/32]+extension,
                    via=At(turn),bend=bend==0 ? (Point?)null : At(approach),bearing=theta*180/MathF.PI};
                break;
            }
            // Bound full clearance sweeps per snapshot. Resume this
            // destination from the next measured turn on the next read.
            detour=0;
            if (checkedPaths==priorPaths)
            {
                if (bend==0) continue;
                // Even a detour with no new clear endpoint spends a slot.
                checkedPaths++;
            }
            if (course==null && checkedPaths<PathLimit)
            {
                if (corner>0 && bend<8) { lane=current;detour=bend+1;index--; }
                else if (current+1<turns.Count) { lane=current+1;index--; }
            }
            break;
        }
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        if (RoofTrial.ModeName is not ("Swim" or "Survey")) return null;
        try
        {
            if (!RoofTrial.Observe(active,player,out var r)) return null;
            Search(r);
            var pose=r.Pose;
            var at=RoofTrial.World(r.Feet);
            bool measured=r.Walker.TryWaterSurface(at,out float level);
            bool bottom=r.Trail.TryFloor(at,out var f);
            var eye=Camera.main;
            return new
            {
                frame=Time.frameCount, rider=pose.Player, local=r.Local, home=r.Home.NetworkId,
                driver=r.Driver, truck=r.Carrier.NetworkId, generation=r.Carrier.Generation,
                root=At(r.Feet), hip=At(r.Hip), state=pose.Water.ToString(), speed=pose.SpeedMps,
                crouched=pose.Crouched, carrying=pose.Carrying, attached=pose.Support!=default,
                stroke=pose.Stroke, direction=RoofTrial.P(pose.SwimDirection),
                measured, water=measured ? (float?)level : null, claimed=pose.SurfaceY,
                bottom, bed=bottom ? (float?)f.Height : null, ground=r.Local && r.Walker.Grounded,
                clear=r.Trail.CanStand(at,ExitSolver.Radius,ExitSolver.BodyHeight(pose.Crouched)),
                roll=eye==null ? (float?)null : Mathf.DeltaAngle(0,eye.transform.eulerAngles.z),
                lens=r.Local && eye!=null ? (float?)eye.transform.position.y : null,
                bound, survey=r.Local ? new {done=Complete, probes=index, hits, aisle, turns=turns.Count, checkedPaths,
                    firstBlocked, blocked, nearShore, course, bank,far=far?.Snapshot(),
                    map=map==null ? null : new {map.Row,map.Furthest,map.Stage,map.Clear,map.Water,map.Deep,
                        map.Frontier,map.Reached,map.Exits,map.BlockedStep,map.BlockedEntry,
                        corners=map.Path?.Count,noFloor,noClear,noBank,origin=At(mapStart),along=At(mapAhead)}} : null
            };
        }
        catch (Exception error) { return new {issue=error.GetBaseException().GetType().Name}; }
    }
}
