using System;
using System.IO;
using HillCrew.Host;
using HillCrew.Foot;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace HillCrew.Local;

// A separate disposable two-player route. Check the input owner's current
// driving frame against wheel contact and bumper clearance before pressing W.
internal static class SprayTrial
{
    private static SprayPulse pulse;
    private static string dir;
    private static VehicleBase driver;
    private static Vector3 origin,forward,station;
    private static Bounds hull;
    private static float handGap,bootGap;
    private static Vector3 laneRight;
    private static int rear,strip;
    private static bool safe;
    private static long observed;
    internal static bool Selected { get; private set; }

    internal static void Configure(string request,bool controls)
    {
        dir=Path.GetDirectoryName(request);
        Selected=controls && File.Exists(Path.Combine(dir,"spray"));
        driver=null;
        pulse=Selected && Path.GetFileName(request)=="Host.request" ? new() : null;
        SprayLane.Configure(dir,pulse!=null);
        safe=false; strip=0; rear=-1;
    }

    private static bool Armed()
    {
        bool Is(string name,string text)=>File.ReadAllText(Path.Combine(dir,name))==text;
        bool Has(string name)=>File.Exists(Path.Combine(dir,name));
        return FieldSaves.Selected && Is("mode.txt","Controls") && Is("terrain","Roof") &&
            Is("spray","Host") && Is("exposure","observe") && !Has("impact") && !Has("load") &&
            !Has("bank-load") && !Has("bank-stop") && Has("live") && !Has("stop") &&
            Has("spray-before.json") && Has("Host.track") && Has("Guest.track") &&
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is >=0 and <=6;
    }

    private static bool Seen(Vector3 hip)
    {
        var camera=Camera.main;
        if (camera==null) return false;
        var p=camera.WorldToViewportPoint(hip);
        var ray=hip-camera.transform.position;
        return p.z>camera.nearClipPlane && p.z<camera.farClipPlane &&
            p.x is >.02f and <.98f && p.y is >.02f and <.98f && ray.magnitude>.5f &&
            !Physics.Raycast(camera.transform.position,ray.normalized,ray.magnitude-.05f,~(1<<2),QueryTriggerInteraction.Ignore);
    }

    // Project all eight corners onto the fixed outside of the surveyed
    // lane. Roll, yaw and pitch can all move the widest point.
    private static float Outer(Rigidbody body)
    {
        var t=body.transform;
        float Project(Vector3 local)=>Vector3.Dot(t.TransformVector(local),laneRight);
        var h=hull.extents;
        return Project(hull.center)+MathF.Abs(Project(Vector3.right*h.x))+
            MathF.Abs(Project(Vector3.up*h.y))+MathF.Abs(Project(Vector3.forward*h.z));
    }

    private static bool Clearance(Rigidbody body,float margin) => SprayPulse.Beside(margin,
        handGap,bootGap,Vector3.Dot(body.linearVelocity,laneRight));

    internal static object Read(RoofTrial.Rider r,VehicleBase car)
    {
        if (pulse==null || r.Local) return null;
        safe=false;
        var body=car.cachedRigidbody;
        var player=car.CachedFusionPlayer;
        var obj=player?.Object;
        if (obj==null || !obj.IsValid || !obj.HasStateAuthority || !obj.HasInputAuthority ||
            obj.InputAuthority.RawEncoded!=r.Driver || r.Bus.Current.Me!=r.Driver || body.isKinematic) return null;
        if (driver==null && !pulse.Started && body.linearVelocity.magnitude<.12f)
        {
            if (!SprayLane.Body(car,out hull)) return null;
            driver=car;
            origin=body.position;
            forward=Vector3.ProjectOnPlane(body.rotation*Vector3.forward,Vector3.up).normalized;
            laneRight=Vector3.Cross(Vector3.up,forward);
        }
        if (driver==null || !Live.Same(driver,car)) return null;
        var right=laneRight;
        string material=null;
        int index=-1,grounded=0;
        Vector3 contact=default;
        float rim=0,loadN=0;
        foreach (var wheel in Live.Elements(Live.Get(car,"wheelState"),8))
        {
            index++;
            var c=Live.Get(wheel,"wheelContact");
            if (Live.Get(wheel,"enabled") is not true || Live.Get(wheel,"grounded") is not true ||
                Live.Get(Live.Get(wheel,"suspensionState"),"wheelLoad") is not float load || !(load>0 && float.IsFinite(load)) ||
                !Live.TryPosition(Live.Get(c,"point"),out var world) ||
                Live.Get(c,"effectiveRadius") is not float radius || radius is not (>0 and <3) ||
                Live.Get(wheel,"angularVelocity") is not float spin || !float.IsFinite(spin)) continue;
            grounded++;
            var at=RoofTrial.V(world);
            var relative=at-body.position;
            if (Vector3.Dot(relative,right) is not (>.42f and <1.3f) ||
                Vector3.Dot(relative,forward) is not (> -2.3f and < -.65f)) continue;
            if (rear==-1) rear=index;
            if (index!=rear) continue;
            material=Live.Get(Live.Get(Live.Get(wheel,"groundMaterial"),"Config"),"Label")?.ToString();
            rim=MathF.Abs(spin*radius);
            loadN=load;
            contact=at;
        }
        if (!r.Walker.TryGetHuman(r.Pose.Player,out var human) || human.Seated ||
            Live.Get(human,"LeftPalm") is not RigContact lp || Live.Get(human,"RightPalm") is not RigContact rp) return null;
        var edge=body.transform.TransformPoint(hull.center+Vector3.right*hull.extents.x);
        float Gap(Vec point)=>Vector3.Dot(RoofTrial.V(point)-edge,body.transform.right);
        handGap=MathF.Min(Gap(lp.World),Gap(rp.World));
        bootGap=MathF.Min(Gap(human.LeftBoot.World),Gap(human.RightBoot.World));
        float outer=Outer(body);
        float margin=Vector3.Dot(r.Feet-body.position,right)-outer-.30f;
        // Gravel rises close to the wheel. Watch beside its expected
        // crossing rather than several metres behind a receding truck.
        var target=body.position+right*(outer+.59f)+forward*(Vector3.Dot(contact-body.position,forward)+1.25f);
        var delta=target-r.Feet;
        if (!pulse.Started) station=r.Feet;
        bool aligned=Vector3.ProjectOnPlane(delta,Vector3.up).magnitude<.43f && MathF.Abs(delta.y)<.66f;
        var input=player.CurrentFrameInput;
        bool gas=GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed();
        bool reverse=!GameInput.IsReady || GameInput.PlayerInputActions.m_Driving_Brake.IsPressed();
        bool key=GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_ParkingBrake.IsPressed();
        bool latch=input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake);
        float handbrake=VPVehicleToolkit.GetHandbrake(car);
        safe=!reverse && grounded==4 && material is ("Dirt" or "Gravel" or "Sand" or "DeepSand" or "Mud" or "DeepMud" or "Snow" or "ShallowSnow") &&
            r.Pose.SpeedMps<.12f && r.Pose.Water==WaterMotion.Dry && !r.Pose.Carrying &&
            Vector3.Distance(r.Feet,station)<.16f && r.Pose.Crouched && Clearance(body,margin) &&
            (pulse.Started || aligned);
        observed=Environment.TickCount64;
        return new {safe,grounded,material,wheel=rear,contact=FieldSurvey.At(contact),rim,loadN,
            station=FieldSurvey.At(target),heading=FieldSurvey.At(forward),clear=Seen(r.Hip),
            throttle=input.Throttle,steering=input.Steering,brake=input.Brake,strip,
            gas,reverse,key,latch,handbrake,outer,margin,handGap,bootGap,closing=Vector3.Dot(body.linearVelocity,right),
            pulse.ParkRequested,
            pulse.Started,pulse.Released,pulse.Cut};
    }

    internal static bool Parking(long now,bool press)
    {
        if (pulse==null || !Armed() || !GameInput.IsReady || !safe || now-observed is <0 or >225 ||
            StockExercise.Top<StateGame>()==null || !GameInput.IsMapActive(GameInput.Map.Driving)) return false;
        var player=driver?.CachedFusionPlayer;
        var body=driver?.cachedRigidbody;
        var owner=player?.Object;
        if (owner==null || !owner.IsValid || !owner.HasInputAuthority || !owner.HasStateAuthority ||
            body==null || body.isKinematic || !Clearance(body,Vector3.Dot(station-body.position,laneRight)-Outer(body)-.30f)) return false;
        var a=GameInput.PlayerInputActions;
        var f=player.CurrentFrameInput;
        bool neutral=f.Throttle==0 && f.Brake==0 && Math.Abs(f.Steering)<.05f &&
            !a.m_Driving_Throttle.IsPressed() && !a.m_Driving_Brake.IsPressed() && !a.m_Driving_ParkingBrake.IsPressed();
        bool latch=f.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake) ||
            !(VPVehicleToolkit.GetHandbrake(driver)<.05f);
        return pulse.Park(now,press,strip==100,neutral,latch,Vector3.Dot(body.linearVelocity,forward),
            body.linearVelocity.magnitude);
    }

    internal static bool Allowed(long now,bool press)
    {
        try
        {
            var obj=driver?.CachedFusionPlayer?.Object;
            var body=driver?.cachedRigidbody;
            if (pulse==null || !Armed() || obj==null || !obj.IsValid || !obj.HasStateAuthority ||
                !obj.HasInputAuthority || body==null || body.isKinematic || StockExercise.Top<StateGame>()==null ||
                !GameInput.IsMapActive(GameInput.Map.Driving)) return false;
            if (press) strip=ImpactApproach.Survey(origin,forward);
            var input=driver.CachedFusionPlayer.CurrentFrameInput;
            var delta=body.position-origin;
            bool clear=Clearance(body,Vector3.Dot(station-body.position,laneRight)-Outer(body)-.30f);
            return pulse.Allow(now,press,clear && safe && now-observed is >=0 and <=225 && strip==100 &&
                !input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake),
                input.Steering,input.Brake,input.Throttle,Vector3.Dot(body.rotation*Vector3.forward,forward),
                Vector3.Dot(delta,Vector3.Cross(Vector3.up,forward)),Vector3.Dot(delta,forward),
                Vector3.Dot(body.linearVelocity,forward),body.linearVelocity.magnitude);
        }
        catch (Exception) { return false; }
    }
}
