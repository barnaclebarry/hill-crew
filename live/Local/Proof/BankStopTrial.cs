using System;
using System.IO;
using UnityEngine;
using Il2Cpp;
using Il2CppVehiclePhysics;

namespace HillCrew.Local;

// Opt-in only. The normal drive/brake route and the shipped mod never touch
// this survey. An invalid read cuts the stock reverse key, never resumes it.
internal static class BankStopTrial
{
    private static BankStopCourse pilot;
    private static bool surveyed;
    private static string dir;
    private static VehicleBase driver;
    private static int floor;
    private static float face;
    internal static bool Selected { get; private set; }

    internal static void Configure(string request,bool controls)
    {
        dir=Path.GetDirectoryName(request);
        driver=null;
        pilot=null;
        Selected=controls && File.Exists(Path.Combine(dir,"bank-stop"));
        if (!Selected) return;
        bool Match(string name,string value)=>File.ReadAllText(Path.Combine(dir,name))==value;
        if (!Match("mode.txt","Controls") || !Match("bank-stop","south") || !Match("terrain","Roof") ||
            !Match("impact","brake") || !Match("load","observe")) throw new InvalidDataException("Unknown bank stop.");
        if (Path.GetFileName(request)!="Host.request") return;
        pilot=new();
        surveyed=false;
        floor=0;
        face=0;
    }

    internal static bool Allowed(long now,bool press) =>
        floor==57 && face>0 && pilot?.Allow(now,press)==true;

    private static bool Neutral(VehicleBase car,out bool key,out bool latch,out float lever)
    {
        key=latch=false;
        lever=0;
        if (!GameInput.IsReady || car==null || car.cachedRigidbody==null || car.cachedRigidbody.isKinematic ||
            car.CachedFusionPlayer?.Object is not { IsValid:true,HasInputAuthority:true,HasStateAuthority:true } ||
            StockExercise.Top<StateGame>()==null || !GameInput.IsMapActive(GameInput.Map.Driving)) return false;
        var a=GameInput.PlayerInputActions;
        var input=car.CachedFusionPlayer.CurrentFrameInput;
        key=a.m_Driving_ParkingBrake.IsPressed();
        latch=input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake);
        lever=VPVehicleToolkit.GetHandbrake(car);
        return input.Throttle==0 && input.Brake==0 && Math.Abs(input.Steering)<.05f &&
            !a.m_Driving_Throttle.IsPressed() && !a.m_Driving_Brake.IsPressed();
    }

    internal static bool Parking(long now,bool press)
    {
        bool Has(string name)=>File.Exists(Path.Combine(dir,name));
        bool Is(string name,string value)=>File.ReadAllText(Path.Combine(dir,name))==value;
        if (pilot==null || driver==null || floor!=57 || face is <23.6f or >27.1f ||
            !FieldSaves.Selected || !Is("mode.txt","Controls") || !Is("bank-stop","south") ||
            !Is("terrain","Roof") || !Is("load","observe") || !Is("impact","brake") ||
            !Has("live") || Has("stop") || Has("bank-load") || !Has("impact-before.json") ||
            !Has("Guest.track") || !Has("Host.track") ||
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is <0 or >6 ||
            !Neutral(driver,out var key,out var latch,out var lever)) return false;
        var body=driver.cachedRigidbody;
        float south=BankStopCourse.StartZ-body.position.z;
        return pilot.Park(now,press,!key && !latch && lever is >=0 and <.05f,south,
            body.position.x-BankStopCourse.StartX-.02f*south,body.linearVelocity.magnitude);
    }

    internal static object Read(VehicleBase car,bool supported,bool released)
    {
        if (!Selected || pilot==null) return null;
        var body=car.cachedRigidbody;
        var p=body.position;
        var f=body.rotation*Vector3.forward;
        var velocity=body.linearVelocity;
        long now=Environment.TickCount64;
        bool ready=pilot.Sample(now,supported && !body.isKinematic,
            p.x,p.y,p.z,f.x,f.z,velocity.magnitude,-velocity.z);
        if (ready && !surveyed)
        {
            surveyed=true;
            Survey();
        }
        float south=BankStopCourse.StartZ-p.z;
        float offset=p.x-BankStopCourse.StartX-.02f*south;
        bool neutral=Neutral(car,out bool key,out bool latch,out float lever);
        pilot.Observe(now,released,neutral,key,latch,lever,south,offset,velocity.magnitude);
        bool mayPark=pilot.Park(now,false,true,south,offset,velocity.magnitude);
        driver=mayPark ? car : null;
        return new {ready=ready && floor==57 && face>0, floor,face,south,offset,
            peak=pilot.Peak,pulses=pilot.Pulses,cut=pilot.Cut,
            hold=new {mayPark,neutral,key,latch,lever,pilot.ParkRequested,pilot.KeySeen,pilot.Latched,pilot.Failed,pilot.HeldMs}};
    }

    private static void Survey()
    {
        int water=LayerMask.NameToLayer("Water");
        int mask=~((1<<2)|(water<0 ? 0 : 1<<water));
        Vector3 At(float s,float dx,float dy)=>new(BankStopCourse.StartX+.02f*s+dx,
            BankStopCourse.StartY+BankStopCourse.Rise(s)+dy,BankStopCourse.StartZ-s);

        // Three tyre/body strips, excluding the footprint of the truck.
        for (int lane=-1;lane<=1;lane++)
        {
            float offset=.70f*lane;
            for (int s=4;s<=22;s++)
            {
                var a=At(s-1,offset,.65f);
                var segment=At(s,offset,.65f)-a;
                if (!Physics.Raycast(a,segment.normalized,segment.magnitude,mask,QueryTriggerInteraction.Ignore) &&
                    Physics.Raycast(At(s,offset,1.2f),Vector3.down,out var hit,2.6f,mask,QueryTriggerInteraction.Ignore) &&
                    hit.collider!=null && hit.rigidbody==null && hit.normal.y>=.74f &&
                    hit.distance is >=.72f and <=2.3f) floor++;
            }
            // Confirm a real fixed stop past the clear strip. Neither a ray
            // nor endpoint proximity can substitute for the actual impact.
            for (int level=0;level<=4;level++)
            {
                var from=At(22.5f,offset,.1f+level*.35f);
                if (Physics.Raycast(from,Vector3.back,out var hit,4.6f,mask,QueryTriggerInteraction.Ignore) &&
                    hit.collider!=null && hit.rigidbody==null && hit.normal.z>.40f && hit.distance>=1.1f)
                {
                    float station=22.5f+hit.distance;
                    if (face==0 || station<face) face=station;
                }
            }
        }
    }
}
