using System;
using System.Collections;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// A bounded survey of actual exterior grips on the parked driver's truck.
// Resolve the ordinary offer and the ground-to-hand clearance at the estimate.
// The walker must still get there, aim and receive the live offer before Z.
internal static class GripHangSurvey
{
    internal static bool Enabled;
    private static Truck truck;
    private static int station,faces,dry,found,usable;
    private static int missingFoot,outOfReach,blocked,offset;
    private static long trimAt,offerAt;
    private static object site,lastTest;
    private static readonly System.Collections.Generic.List<object> walls=new();
    private static int lastWall;
    private static float minRise,maxRise;
    private static Vec stand;
    private static GripContact selected;
    private const int Count=34;

    internal static void Clear()
    {
        truck=default;
        station=faces=dry=found=usable=0;
        missingFoot=outOfReach=blocked=offset=0;
        trimAt=offerAt=0;
        site=lastTest=null;
        walls.Clear();lastWall=-1;
        minRise=maxRise=0;
        stand=default;
        selected=default;
    }

    internal static bool Permit(string command,bool trim)
    {
        long last=trim ? trimAt : offerAt;
        if (!Enabled || !RiderLoadTrial.Enabled || ModeName!=null || !FieldSaves.Selected ||
            last<=0 || Environment.TickCount64-last is <0 or >300) return false;
        if (FleetHangTrial.Enabled) return FleetHangTrial.Permit(command);
        if (Path.GetFileName(command)!="Guest.request") return false;
        var dir=Path.GetDirectoryName(command);
        return File.Exists(Path.Combine(dir,"live")) && !File.Exists(Path.Combine(dir,"stop")) &&
            File.ReadAllText(Path.Combine(dir,"grip-hang"))=="Host" &&
            File.ReadAllText(Path.Combine(dir,"load"))=="observe" &&
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is >=0 and <=6;
    }

    internal static object Read(GameSession session,GripTrial.Actor a,GripContact offer,bool resolved)
    {
        trimAt=offerAt=0;
        if (!Enabled || !RiderLoadTrial.Enabled || !FieldSaves.Selected || ModeName!=null ||
            a.Pose.Water!=WaterMotion.Dry || a.Pose.Crouched || a.Pose.Carrying || a.Pose.Support!=default ||
            Live.Get(a.Walker,"actors") is not IDictionary actors || actors.Count!=(FleetHangTrial.Enabled ? 3 : 2) ||
            FleetHangTrial.Enabled && !FleetHangTrial.SelectSide() ||
            Live.Get(a.Walker,"ground") is not UnityFootPort port) return null;
        CrewState driver=default;
        foreach (DictionaryEntry e in actors)
            if (Live.Get(e.Value,"State") is CrewState { Mode:Mode.Driving,Seat:0 } state)
            {
                if (driver.Current!=default) return null;
                driver=state;
            }
        if (driver.Current==default || driver.Current!=driver.Home || driver.Player==a.Pose.Player ||
            truck!=default && driver.Current!=truck ||
            session.Host.Bus.FindTruck(driver.Current) is not VehicleBase car || car==null ||
            car.cachedRigidbody==null) return null;
        truck=driver.Current;
        var body=car.cachedRigidbody;
        if (!a.Pose.Hanging && a.Pose.Grip==default && a.Pose.SpeedMps<.05f &&
            body.linearVelocity.magnitude<.08f && body.angularVelocity.magnitude<.1f)
        {
            for (int i=0;i<2 && station<Count && site==null;i++)
                Probe(a,port,body,station++);
            if (site!=null && a.Local && a.Walker.Grounded)
            {
                float gap=Vector3.Distance(V(stand),V(a.Feet));
                if (gap is >=.035f and <=.52f) trimAt=Environment.TickCount64;
                if (gap<=.085f && resolved && offer.Truck==truck && offer.Part==selected.Part &&
                    Vector3.Distance(V(offer.LocalPoint),V(selected.LocalPoint))<=.10f)
                    offerAt=Environment.TickCount64;
            }
        }
        if (FleetHangTrial.Enabled)
            return new { done=site!=null || station==Count, truck=truck.NetworkId,generation=truck.Generation,
                station,faces,dry,found,usable,site,trim=trimAt>0,ready=offerAt>0,loaded=FleetHangTrial.Loaded,
                missingFoot,outOfReach,blocked,offset,minRise,maxRise,lastTest,walls };
        return new { done=site!=null || station==Count, truck=truck.NetworkId,generation=truck.Generation,
            station,faces,dry,found,usable,site,trim=trimAt>0,ready=offerAt>0,
            missingFoot,outOfReach,blocked,offset,minRise,maxRise,lastTest };
    }

    // One passive cross-section at each of three blocked roof stations.
    // A set bit means a full standing capsule was clear at that height.
    // This identifies a blocked takeoff separately from a blocked hold.
    // The result never enables a prompt or permits a movement.
    private static void Clearance(IFootGround road,Vec point,Vec normal,Vec hang,int stationId)
    {
        if (!FleetHangTrial.Enabled || walls.Count>=3 || lastWall>=0 && stationId-lastWall<8 ||
            !(normal.Y>0)) return;
        lastWall=stationId;
        var axis=V(normal);axis.y=0;axis=axis.normalized;
        var columns=new System.Collections.Generic.List<object>();
        for (int i=0;i<8;i++)
        {
            float d=.58f+i*.03f;
            var foot=World(V(point)+axis*d) with {Y=hang.Y};
            if (!road.TryFloor(foot,out var surface) || !ExitSolver.Walkable(surface) || surface.WaterDepth!=0) continue;
            int mask=0;
            for (int t=0;t<=8;t++)
            {
                float h=surface.Height+(hang.Y-surface.Height)*t/8;
                if (road.CanStand(foot with {Y=h},ExitSolver.Radius,ExitSolver.Height)) mask|=1<<t;
            }
            columns.Add(new {distance=d,baseY=surface.Height,mask});
        }
        walls.Add(new {stationId,point=P(point),normal=P(normal),hang=P(hang),columns});
    }

    private static void Probe(GripTrial.Actor a,UnityFootPort port,Rigidbody body,int index)
    {
        float sign=index%2==0 ? 1 : -1;
        if (FleetHangTrial.Enabled && sign!=FleetHangTrial.Side) return;
        float z=(index/2-8)*.18f;
        if (FleetHangTrial.FromFront) z=-z;
        var n=body.rotation*Vector3.right*sign;
        n.y=0;
        n=n.normalized;
        var at=body.position+body.rotation*Vector3.forward*z+n*2.25f;
        var road=(IFootGround)port;
        // Walkers at the top of the parking area can start more than half
        // a metre above the rear row. Search from the target body there.
        float baseY=FleetHangTrial.Enabled ? body.position.y : a.Feet.Y;
        for (int j=0;j<6;j++)
        {
            at.y=baseY+1.60f+j*.12f;
            if (!Physics.Raycast(at,-n,out var hit,2.15f,~(1<<2),QueryTriggerInteraction.Ignore) ||
                !Live.Same(hit.rigidbody,body) || Vector3.Dot(hit.normal,n)<.85f) continue;
            faces++;
            var outward=new Vector3(hit.normal.x,0,hit.normal.z).normalized;
            var reach=RoofHang.At(GripPart.RoofEdge,hit.normal.y);
            var seed=World(hit.point+outward*reach.Outward) with {Y=baseY};
            if (!road.TryFloor(seed,out var f) || !ExitSolver.Walkable(f) || f.WaterDepth!=0) continue;
            dry++;
            var yaw=MathF.Atan2(-outward.x,-outward.z)*180/MathF.PI;
            var probe=a.Pose with {Position=seed with {Y=f.Height},Yaw=yaw,SpeedMps=0};
            object[] args={probe,yaw,null};
            if (Live.Call(port,"FindOverhead",args) is not true ||
                Live.Get(args[2],"Contact") is not GripContact c || c.Truck!=truck || c.Part!=GripPart.RoofEdge ||
                !a.Walker.ResolveGrip(c,out var point,out var normal,out _)) continue;
            found++;
            object[] access={args[2],null};
            bool allowed=Live.Call(a.Walker,"HighAccess",access) is true;
            if (access[1] is not Vec launch || !allowed && launch==default || Live.Get(args[2],"Hang") is not Vec hang)
            { missingFoot++; continue; }
            float rise=hang.Y-launch.Y;
            if (found-missingFoot==1) minRise=maxRise=rise;
            else { minRise=Math.Min(minRise,rise); maxRise=Math.Max(maxRise,rise); }
            lastTest=new { normal=P(normal),point=P(point),target=P(hang),standing=P(launch),
                rise,allowed,gap=Vector3.Distance(V(launch),V(probe.Position)) };
            if (!allowed)
            {
                if (!RoofHang.Reachable(c.Part,hang.Y-launch.Y)) outOfReach++;
                else
                {
                    blocked++;
                    Clearance(road,point,normal,hang,index);
                }
                continue;
            }
            if (Vector3.Distance(V(launch),V(probe.Position))>.06f) { offset++; continue; }
            usable++;
            selected=c;
            stand=launch;
            site=new {part=c.Part.ToString(),standing=P(launch),point=P(point),target=P(hang),
                local=P(c.LocalPoint),side=(int)sign};
            return;
        }
    }
}
