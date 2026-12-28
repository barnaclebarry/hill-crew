using System;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Private supervised controls only. No forces, teleports, wheel writes,
// fabricated contacts or direct position commands. Only one stock S pulse.
internal static class BankLoadTrial
{
    internal static bool Enabled => pilot!=null;
    private static BankLoadPilot pilot;
    private static string test;
    private static int strip;

    internal static void Configure(string dir,bool load)
    {
        pilot=null;
        strip=-1;
        if (!load || !File.Exists(Path.Combine(dir,"bank-load"))) return;
        test=File.ReadAllText(Path.Combine(dir,"bank-load"));
        if (test is not ("Empty" or "Center" or "Uphill" or "Downhill") ||
            File.ReadAllText(Path.Combine(dir,"terrain"))!="Roof" || BankStopTrial.Selected ||
            File.Exists(Path.Combine(dir,"impact")) || File.Exists(Path.Combine(dir,"exposure")))
            throw new InvalidDataException("Incompatible rider load trial.");
        pilot=new();
    }

    internal static bool Allowed(long now,bool press) => pilot?.Allow(now,press)==true;

    // Stock cabin route, three lanes through the previously driven strip.
    private static int CheckLane(int mask)
    {
        int hits=0;
        for (int lane=-1;lane<=1;lane++)
        {
            Vector3 At(int s,float h)=>new(BankStopCourse.StartX+.02f*s+.70f*lane,
                BankStopCourse.StartY+BankStopCourse.Rise(s)+h,BankStopCourse.StartZ-s);
            for (int s=4;s<=9;s++)
            {
                var a=At(s-1,.65f);
                var segment=At(s,.65f)-a;
                if (!Physics.Raycast(a,segment.normalized,segment.magnitude,mask,QueryTriggerInteraction.Ignore) &&
                    Physics.Raycast(At(s,1.2f),Vector3.down,out var hit,2.6f,mask,QueryTriggerInteraction.Ignore) &&
                    hit.collider!=null && hit.rigidbody==null && hit.normal.y>=.74f &&
                    hit.distance is >=.72f and <=2.3f) hits++;
            }
        }
        return hits;
    }

    private static object Step(RoofTrial.Rider rider,Rigidbody body,Vector3 front,int mask)
    {
        var local=rider.Pose.Support.LocalPoint;
        float target=test switch { "Uphill"=>.58f, "Downhill"=>-.64f, _=>-.15f };
        var along=new Vector3(front.x,0,front.z).normalized;
        var right=new Vector3(along.z,0,-along.x);
        float dx=target-local.X;
        bool reached=Mathf.Abs(dx)<=.078f;
        // A normal 190 ms crouched step is about 24 cm. For a small final
        // correction angle the step along the roof and recheck every pad.
        float x=Mathf.Clamp(dx/.24f,-1,1);
        var direction=x*right+(local.Z<0 ? 1 : -1)*Mathf.Sqrt(1-x*x)*along;
        bool safe=Mathf.Abs(local.Z)<.46f && local.Y>1.7f;
        for (int i=1;!reached && safe && i<=3;i++)
        {
            var position=rider.Feet+.10f*i*direction;
            safe=Physics.Raycast(position+.22f*Vector3.up,Vector3.down,out var hit,.44f,mask,QueryTriggerInteraction.Ignore) &&
                hit.collider!=null && Live.Same(hit.rigidbody,body) && hit.normal.y>=.744f &&
                rider.Trail.CanStand(RoofTrial.World(hit.point),ExitSolver.Radius,ExitSolver.Height);
        }
        return new { target,reached,safe,along=At(along),direction=At(direction) };
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        if (!Enabled) return null;
        try
        {
            if (!RoofTrial.Observe(active,player,out var r) || r.Bus.FindTruck(r.Carrier) is not VehicleBase car ||
                car==null || car.cachedRigidbody==null || car.CachedFusionPlayer?.Object==null)
            {
                pilot.Sample(Environment.TickCount64,false,0,0,0,0,0,0,0);
                return null;
            }
            var body=car.cachedRigidbody;
            var p=body.position;
            var f=body.rotation*Vector3.forward;
            var v=body.linearVelocity;
            int water=LayerMask.NameToLayer("Water"), mask=~((1<<2)|(water<0 ? 0 : 1<<water));
            bool riding=r.Pose.Support.Truck==r.Carrier && !r.Pose.Hanging && r.Pose.Grip==default;
            object guide=null;
            if (r.Local)
            {
                if (test!="Empty" && riding && v.magnitude<.10f && r.Walker.Grounded)
                    guide=Step(r,body,f,mask);
            }
            else if (!pilot.Cut)
            {
                if (strip<0) strip=CheckLane(mask);
                bool state=test=="Empty" ? r.Pose.Support==default && Mathf.Abs(r.Feet.x-p.x)>2.9f :
                    riding && !r.Pose.Crouched && r.Pose.Support.LocalPoint.Y>1.7f;
                bool safe=strip==18 && !body.isKinematic && car.CachedFusionPlayer.Object.HasStateAuthority && state;
                pilot.Sample(Environment.TickCount64,safe,BankStopCourse.StartZ-p.z,p.x-BankStopCourse.StartX,
                    p.y-BankStopCourse.StartY,f.x,f.z,v.magnitude,-v.z);
            }
            return new {test,guide,strip,ready=pilot.Ready && !pilot.Cut,pressed=pilot.Pressed,cut=pilot.Cut,peak=pilot.Peak};
        }
        catch (Exception error)
        {
            pilot.Sample(Environment.TickCount64,false,0,0,0,0,0,0,0);
            return new { issue=error.GetBaseException().GetType().Name };
        }
    }
}
