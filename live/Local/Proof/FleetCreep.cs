using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using UnityEngine.InputSystem;
using Pose=HillCrew.V1.Pose;

namespace HillCrew.Local;

// One bounded forward key. Reuse the tested bank pulse limits with distances
// and velocity projected along the actual forward strip instead of reverse.
internal static class FleetCreep
{
    private static BankLoadPilot pilot;
    private static VehicleBase driver;
    private static WalkerModule walker;
    private static Pose one,two;
    private static Vector3 start,forward,side;
    private static long measured;
    private static int strip,pads;
    private static bool supported;
    private static float along,lateral;

    internal static void Clear()
    {
        pilot=new(); driver=null; walker=null;
        measured=strip=pads=0; supported=false;
        along=lateral=0;
    }

    private static int CheckFeet()
    {
        if (Live.Get(walker,"ground") is not IFootGround floor) return 0;
        int n=0;
        foreach (var p in new[]{one,two})
        {
            var feet=RoofTrial.V(p.Position);
            for (int i=0;i<11;i++)
            {
                var v=RoofTrial.World(feet+.18f*i*forward);
                if (!floor.TryFloor(v,out var f) || !ExitSolver.Walkable(f) || f.WaterDepth!=0 ||
                    v.Y-f.Height is <.035f or >.52f ||
                    !floor.CanStand(v with { Y=f.Height },ExitSolver.Radius,ExitSolver.Height)) return n;
                n++;
            }
        }
        return n;
    }

    private static bool Loaded(VehicleBase car,List<Pose> riders,Truck key,int count)
    {
        if (count!=2 || riders.Count!=2 || car.wheelState==null || car.cachedRigidbody.isKinematic ||
            !car.CachedFusionPlayer.Object.HasStateAuthority || !car.CachedFusionPlayer.Object.HasInputAuthority) return false;
        int wheels=0;
        foreach (var wheel in car.wheelState)
        {
            if (!wheel.enabled || wheel.wheelCol==null) continue;
            if (!wheel.grounded || !(wheel.suspensionState.wheelLoad>0)) return false;
            wheels++;
        }
        if (wheels<4) return false;
        foreach (var p in riders)
            if (p.Grip.Truck!=key || !p.Hanging || p.Grip.Part!=GripPart.RoofEdge || p.Water!=WaterMotion.Dry ||
                p.Carrying || p.Support!=default) return false;
        one=riders[0];two=riders[1];
        return one.Player!=two.Player;
    }

    private static void Sample(long now)
    {
        var body=driver.cachedRigidbody;
        var f=body.rotation*Vector3.forward;
        var v=body.linearVelocity;
        var delta=body.position-start;
        along=Vector3.Dot(delta,forward);
        lateral=Vector3.Dot(delta,side);
        var active=supported && strip==100 && pads==22 && now-measured is >=0 and <=225 &&
            !body.isKinematic && Mathf.Abs(Vector3.Dot(f,side))<.04f;
        pilot.Sample(now,active,along,lateral,delta.y,f.x,f.z,v.magnitude,Vector3.Dot(v,forward));
    }

    internal static object Read(VehicleBase car,WalkerModule motor,List<Pose> riders,Truck key,int count)
    {
        var body=car.cachedRigidbody;
        supported=Loaded(car,riders,key,count);
        if (driver==null && supported && body.linearVelocity.magnitude<.08f && body.angularVelocity.magnitude<.1f)
        {
            start=body.position;
            forward=Vector3.ProjectOnPlane(body.rotation*Vector3.forward,Vector3.up).normalized;
            side=Vector3.Cross(Vector3.up,forward);
            walker=motor;
            driver=car;
            strip=ImpactApproach.Survey(start,forward);
            pads=CheckFeet();
        }
        measured=Environment.TickCount64;
        supported=supported && driver!=null && Live.Same(driver,car);
        if (driver!=null) Sample(measured);
        var keys=Keyboard.current;
        var current=car.CachedFusionPlayer.CurrentFrameInput;
        return new { strip,pads,supported,ready=pilot.Ready && !pilot.Pressed && !pilot.Cut,
            pressed=pilot.Pressed,cut=pilot.Cut,peak=pilot.Peak,along,lateral,
            key=keys!=null && keys.added && keys.enabled && keys.wKey.isPressed,
            action=GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed(),
            throttle=current.Throttle,brake=current.Brake };
    }

    internal static bool Allowed(string command,long now,bool press)
    {
        try
        {
            var obj=driver?.CachedFusionPlayer?.Object;
            if (!FleetHangTrial.Driver(command) || obj==null || !obj.IsValid || !obj.HasStateAuthority ||
                !obj.HasInputAuthority || driver.cachedRigidbody==null || !supported || now-measured is <0 or >225 ||
                StockExercise.Top<StateGame>()==null || !GameInput.IsReady || !GameInput.IsMapActive(GameInput.Map.Driving)) return false;
            var input=driver.CachedFusionPlayer.CurrentFrameInput;
            if (!(Mathf.Abs(input.Steering)<.05f && input.Brake<.02f) || press && input.Throttle>.02f) return false;
            if (press)
            {
                strip=ImpactApproach.Survey(start,forward);
                pads=CheckFeet();
                now=Environment.TickCount64;
            }
            Sample(now);
            return pilot.Allow(now,press);
        }
        catch (Exception) {return false;}
    }
}
