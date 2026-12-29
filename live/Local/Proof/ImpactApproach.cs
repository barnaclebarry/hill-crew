using System;
using System.IO;
using HillCrew.Host;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace HillCrew.Local;

// Only the supervised Host brake route. The separate southern bank course
// and ordinary road, deck and Guest controls keep their own original limits.
internal static class ImpactApproach
{
    private static string dir;
    private static ImpactPulse pilot;
    private static VehicleBase driver;
    private static Vector3 start,forward;
    private static int strip;
    private static long observed;
    private static bool supported,valid;
    internal static bool Selected => pilot!=null;
    internal static void ThrottleUp(long now) => pilot?.ThrottleUp(now);
    internal static bool AwaitingBrake(long now) => pilot?.AwaitingBrake(now)==true;

    internal static void Configure(string request,bool controls)
    {
        pilot=null;driver=null;strip=0;observed=0;
        dir=Path.GetDirectoryName(request);
        if (controls && !BankStopTrial.Selected && Path.GetFileName(request)=="Host.request" &&
            File.Exists(Path.Combine(dir,"impact"))) pilot=new();
    }

    private static bool Armed()
    {
        bool Is(string name,string text)=>File.ReadAllText(Path.Combine(dir,name))==text;
        return FieldSaves.Selected && Is("mode.txt","Controls") && Is("terrain","Roof") &&
            Is("impact","brake") && Is("load","observe") && !File.Exists(Path.Combine(dir,"bank-stop")) &&
            !File.Exists(Path.Combine(dir,"bank-load")) && File.Exists(Path.Combine(dir,"live")) &&
            !File.Exists(Path.Combine(dir,"stop")) && File.Exists(Path.Combine(dir,"impact-before.json")) &&
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is >=0 and <=6;
    }

    internal static int Survey(Vector3 start,Vector3 forward)
    {
        int n=0,water=LayerMask.NameToLayer("Water"),mask=~(1<<2);
        var right=Vector3.Cross(Vector3.up,forward);
        foreach (float side in new[]{-1.12f,-.75f,0,.75f,1.12f})
        {
            Vector3 prior=default;
            for (int i=0;i<20;i++)
            {
                var at=start+forward*(2.4f+i*.5f)+right*side;
                if (!Physics.Raycast(at+Vector3.up*2,Vector3.down,out var hit,4,mask,QueryTriggerInteraction.Ignore) ||
                    hit.collider==null || hit.rigidbody!=null || hit.collider.gameObject.layer==water ||
                    hit.normal.y<ImpactPulse.MinimumUp) return n;
                if (i>0)
                {
                    var step=hit.point-prior;
                    if (Mathf.Abs(step.y)>.24f) return n;
                    foreach (float h in new[]{.26f,.65f,1.25f})
                        if (Physics.Raycast(prior+Vector3.up*h,step.normalized,step.magnitude,
                            mask,QueryTriggerInteraction.Ignore)) return n;
                }
                prior=hit.point;
                n++;
            }
        }
        return n;
    }

    internal static object Read(VehicleBase car,bool authority,bool loaded)
    {
        if (!Selected) return null;
        var body=car.cachedRigidbody;
        var f=body.rotation*Vector3.forward;
        bool origin=Vector3.Distance(body.position,new(BankStopCourse.StartX,BankStopCourse.StartY,
            BankStopCourse.StartZ))<.18f && Mathf.Abs(f.x+.024f)<.035f && f.z>.97f;
        if (driver==null && !pilot.Started && authority && loaded && origin && body.linearVelocity.magnitude<.12f)
        {
            driver=car;
            start=body.position;
            forward=Vector3.ProjectOnPlane(f,Vector3.up).normalized;
            strip=Survey(start,forward);
        }
        observed=Environment.TickCount64;
        supported=loaded;
        valid=authority && driver!=null && Live.Same(driver,car) && strip==100 && !body.isKinematic;
        var controls=authority ? Controls(car) : null;
        return new {ready=valid && loaded && origin && !pilot.Started && !pilot.Cut && controls?.Neutral==true,strip,
            pilot.Started,pilot.Coasting,pilot.Braking,pilot.Stopped,pilot.Cut,pilot.Peak,
            pilot.Release,pilot.Distance,pilot.Held,pilot.Approach,pilot.Power,pilot.Pedal,controls};
    }

    private static ImpactDriveInput? Controls(VehicleBase car)
    {
        if (!GameInput.IsReady || !GameInput.IsMapActive(GameInput.Map.Driving)) return null;
        var actions=GameInput.PlayerInputActions;
        var frame=car.CachedFusionPlayer.CurrentFrameInput;
        return new(actions.m_Driving_Throttle.IsPressed(),actions.m_Driving_Brake.IsPressed(),
            frame.Throttle,frame.Brake,frame.Steering);
    }

    internal static bool Allowed(long now,bool press,bool stopping)
    {
        try
        {
            var obj=driver?.CachedFusionPlayer?.Object;
            var body=driver?.cachedRigidbody;
            if (!Selected || !Armed() || obj==null || !obj.IsValid || !obj.HasStateAuthority ||
                !obj.HasInputAuthority || body==null || body.isKinematic ||
                StockExercise.Top<StateGame>()==null || Controls(driver) is not ImpactDriveInput controls) return false;
            if (press && !stopping) strip=Survey(start,forward);
            var delta=body.position-start;
            var input=driver.CachedFusionPlayer.lastConfirmedInput;
            bool fresh=valid && strip==100 && now-observed is >=0 and <=225 &&
                (supported || stopping && pilot.Braking) && Mathf.Abs(input.Steering)<.05f &&
                (stopping || input.Brake is >=0 and <=.05f);
            var rotation=body.rotation;
            var f=rotation*Vector3.forward;
            // The owning Host can report lastConfirmedInput.Brake == 0
            // throughout a real stop. Keep the independent confirmed input
            // on the non-owning rider as the physical release witness.
            return pilot.Driver(now,press,stopping,fresh,Vector3.Dot(delta,forward),
                Vector3.Dot(delta,Vector3.Cross(Vector3.up,forward)),
                ImpactPulse.Heading(Vector3.Dot(f,forward),f.y,(rotation*Vector3.up).y),body.linearVelocity.magnitude,
                Vector3.Dot(body.linearVelocity,forward),controls);
        }
        catch (Exception) { return false; }
    }
}
