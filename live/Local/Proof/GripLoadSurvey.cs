using System;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// Read-only geometry near the selected door on both sides. A broad lip
// is a separate observation, never a substitute for a real grip offer.
internal static class GripLoadSurvey
{
    private const int Stations=18;
    private static Truck truck;
    private static int station,hits,clear,matched,jumps,high,lips;
    private static float highest,highestClear;
    private static object firstJump,firstHigh,firstLip;
    private static long stanceAt;

    internal static void Clear()
    {
        truck=default;
        station=hits=clear=matched=jumps=high=lips=0;
        highest=highestClear=0;
        firstJump=firstHigh=firstLip=null;
        stanceAt=0;
    }

    internal static bool Permit(string command)
    {
        var dir=Path.GetDirectoryName(command);
        return RiderLoadTrial.Enabled && ModeName==null && GripTrial.Parked && FieldSaves.Selected &&
            stanceAt>0 && Environment.TickCount64-stanceAt is >=0 and <=300 &&
            Path.GetFileName(command)=="Guest.request" && File.Exists(Path.Combine(dir,"live")) &&
            !File.Exists(Path.Combine(dir,"stop")) && File.Exists(Path.Combine(dir,"grip")) &&
            File.ReadAllText(Path.Combine(dir,"grip-move"))=="Host" &&
            File.ReadAllText(Path.Combine(dir,"load"))=="observe" &&
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is >=0 and <=6;
    }

    internal static object Read(GameSession session,GripTrial.Actor a,GripContact seen,GripContact last,
        bool resolved,Vec point)
    {
        if (!RiderLoadTrial.Enabled || ModeName!=null) return null;
        stanceAt=0;
        if (!FieldSaves.Selected || !session.Host.Complete || a.Pose.Crouched || a.Pose.Carrying ||
            a.Pose.Water!=WaterMotion.Dry || a.Pose.Hanging || a.Pose.Support!=default ||
            Live.Get(a.Walker,"ground") is not IFootGround road) return null;
        var key=seen==default ? last : seen;
        if (key.Part!=GripPart.Door || truck!=default && key.Truck!=truck ||
            session.Host.Bus.FindTruck(key.Truck) is not VehicleBase car || car==null ||
            car.cachedRigidbody==null) return null;
        var body=car.cachedRigidbody;
        if (a.Pose.SpeedMps<.05f && body.linearVelocity.magnitude<.08f && body.angularVelocity.magnitude<.1f)
        {
            truck=key.Truck;
            // A measured standoff adjustment is only for the second Z.
            var delta=V(point)-V(a.Feet);
            float height=delta.y;
            delta.y=0;
            if (a.Local && GripTrial.Parked && seen==key && resolved && a.Walker.Grounded &&
                a.Pose.Grip==default && delta.magnitude is >=.25f and <.535f && height is >.8f and <1.4f)
                stanceAt=Environment.TickCount64;
            for (int i=0;i<3 && station<Stations;i++) Probe(a,road,body,station++);
        }
        return new {done=station==Stations,truck=truck.NetworkId,generation=truck.Generation,
            station,hits,clear,highest,highestClear,matched,jumps,high,lips,firstJump,firstHigh,firstLip};
    }

    private static void Probe(GripTrial.Actor a,IFootGround road,Rigidbody body,int index)
    {
        float z=((index/2)-4)*.36f;
        float sign=(index%2==0 ? 1 : -1);
        var inv=Quaternion.Inverse(body.rotation);
        var outwards=body.rotation*Vector3.right*sign;
        outwards.y=0;
        outwards=outwards.normalized;
        var at=body.position+body.rotation*Vector3.forward*z+outwards*2.25f;
        for (int j=0;j<21;j++)
        {
            at.y=a.Feet.Y+1.60f+j*.06f;
            if (!Physics.Raycast(at,-outwards,out var hit,2.15f,~(1<<2),QueryTriggerInteraction.Ignore) ||
                !Live.Same(hit.rigidbody,body) || MathF.Abs(hit.normal.y)>=.65f) continue;
            hits++;
            var n=hit.normal;
            n.y=0;
            n=n.normalized;
            var feet=hit.point+n*.34f;
            feet.y=a.Feet.Y;
            if (!road.TryFloor(World(feet),out var f) || !ExitSolver.Walkable(f) || f.WaterDepth!=0) continue;
            feet.y=f.Height;
            float h=hit.point.y-feet.y;
            highest=MathF.Max(highest,h);
            if (h is <1.84f or >2.66f || !road.CanStand(World(feet),ExitSolver.Radius,ExitSolver.Height)) continue;
            var hang=feet+Vector3.up*(h-1.77f);
            if (!road.CanStand(World(hang),ExitSolver.Radius,ExitSolver.Height)) continue;
            clear++;
            highestClear=MathF.Max(highestClear,h);
            var local=World(inv*(hit.point-body.position));
            var normal=World(inv*hit.normal);
            object Site(string kind) => new {kind,h,local=P(local),standing=P(World(feet)),target=P(World(hang))};
            bool named=false;
            for (int id=(int)GripPart.Door;id<=(int)GripPart.RoofRack;id++)
            {
                var grip=new GripContact(truck,(GripPart)id,local,normal);
                if (!a.Walker.ResolveGrip(grip,out _,out _,out _)) continue;
                matched++;
                named=true;
                if (h is >=2.468f and <=2.641f) { jumps++; firstJump??=Site(grip.Part.ToString()); }
                if (h<=2.08f) { high++; firstHigh??=Site(grip.Part.ToString()); }
                break;
            }
            if (!named && h<=2.08f && Lip(body,hit.point,n)) { lips++; firstLip??=Site("Unclassified edge"); }
        }
    }

    private static bool Lip(Rigidbody body,Vector3 point,Vector3 n)
    {
        var side=new Vector3(n.z,0,-n.x);
        for (int i=-1;i<=1;i++)
        {
            var palm=point+side*(i*.17f);
            if (!Physics.Raycast(palm+n*.28f,-n,out var face,.36f,~(1<<2),QueryTriggerInteraction.Ignore) ||
                !Live.Same(body,face.rigidbody) || Vector3.Distance(palm,face.point)>.08f ||
                !Physics.Raycast(palm-n*.09f+Vector3.up*.18f,Vector3.down,out var cap,.24f,~(1<<2),
                    QueryTriggerInteraction.Ignore) || !Live.Same(body,cap.rigidbody) ||
                cap.normal.y<.8f || MathF.Abs(cap.point.y-palm.y)>.12f) return false;
        }
        return true;
    }
}
