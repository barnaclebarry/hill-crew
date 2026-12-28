using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace HillCrew.Local;

// Controls-only telemetry. A ray through the roof is a moving reference,
// never evidence that a person stood there. The separate sole ray starts
// at the actual live controller. No seat, input, brake or body calls write.
internal static class ExitTrial
{
    internal static object Sample(GameSession active,FusionPlayer player)
    {
        try
        {
            var actor=player?.Object;
            var host=active?.Host;
            if (actor==null || !actor.IsValid || !actor.HasInputAuthority || host?.Complete!=true ||
                !Live.Same(actor.Runner,active.Runner) || Live.Get(active,"self") is not CrewState state ||
                state.Player!=host.Bus.Current.Me || state.Player!=actor.InputAuthority.RawEncoded ||
                state.Home.NetworkId!=actor.Id.Raw || !Live.Same(host.Bus.FindTruck(state.Home),player.vehicleBase))
                return null;
            var seats=host.Module<SeatModule>();
            var walker=host.Module<WalkerModule>();
            var lease=Live.Get(seats,"controls") as SeatControls;
            var home=player.vehicleBase;
            var native=Live.Get(seats,"runtime");
            var input=Live.Get(native,"input") as VehicleInput ??
                (Live.VehicleWinch(home) as VehicleWinchSystem)?.vehicleInput;
            if (lease==null || walker==null || input==null || home?.cachedRigidbody==null) return null;
            var staged=Live.Get(seats,"departure");
            var target=state.Mode==Mode.Walking ? state.Home : state.Current;
            var car=host.Bus.FindTruck(target) as VehicleBase;
            var body=car?.cachedRigidbody;
            var previous=lease.HasLease ? Live.Get(lease,"savedBrake")?.ToString() : null;
            var sample=player.lastConfirmedInput;
            return new
            {
                frame=Time.frameCount, tick=actor.Runner.Tick.Raw, player=state.Player,
                home=state.Home.NetworkId, generation=state.Home.Generation, seat=state.Seat,
                mode=state.Mode.ToString(), target=target.NetworkId, targetGeneration=target.Generation,
                authority=input.Object?.HasInputAuthority, speed=home.cachedRigidbody.linearVelocity.magnitude,
                brake=input.handbrakeState.ToString(), previous, inputTick=player.lastConfirmedInputTick,
                parking=sample.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake),
                throttle=sample.Throttle, pedal=sample.Brake,
                orbit=GameInput.IsMapActive(GameInput.Map.UIWithCameraZoomAndOrbit),
                driving=GameInput.IsMapActive(GameInput.Map.Driving),
                lease=lease.HasLease, locked=seats.SuppressDriving, clear=seats.CanExit,
                stage=staged==null ? "Idle" : Live.Get(staged,"Submitted") is Intent ? "Sent" : "Parking",
                stageAgeMs=Live.Get(staged,"Start") is long since ? host.Bus.Current.NowMs-since : (long?)null,
                alternate=walker.EmergencyGround.HasValue,
                ground=Walking(state,walker,body,host.Bus),
                roof=body==null ? null : Contact(body.position,3.8f,body,walker,host.Bus)
            };
        }
        catch (Exception error)
        {
            return new { issue=error.GetBaseException().GetType().Name };
        }
    }

    private static object Walking(CrewState state,WalkerModule walker,Rigidbody body,ICrew crew)
    {
        if (state.Mode!=Mode.Walking ||
            Live.Get(Live.Get(walker,"motor"),"Pose") is not HillCrew.V1.Pose pose || pose.Player!=state.Player ||
            Live.Get(Live.Get(walker,"port"),"controller") is not CharacterController capsule ||
            capsule==null || !capsule.enabled || !capsule.gameObject.activeInHierarchy) return null;
        var at=capsule.transform.position;
        return new
        {
            position=FieldSurvey.At(at), crouched=pose.Crouched, height=capsule.height,
            center=FieldSurvey.At(capsule.center), radius=capsule.radius,
            phase=walker.Traversal.Phase.ToString(), reason=walker.Traversal.Reason,
            grounded=walker.Grounded, carrying=pose.Carrying, sole=Contact(at,.30f,body,walker,crew)
        };
    }

    private static object Contact(Vector3 at,float above,Rigidbody reference,WalkerModule walker,ICrew crew)
    {
        var top=new Vector3(at.x,at.y+above,at.z);
        if (!Physics.Raycast(top,Vector3.down,out var hit,above+.55f,~(1<<2),QueryTriggerInteraction.Ignore) ||
            hit.collider==null) return null;
        var body=hit.rigidbody;
        bool attached=body!=null;
        Truck? support=null;
        if (attached && Live.Get(walker,"trucks") is Dictionary<Truck,TruckView> roster)
            foreach (var truck in roster.Keys)
                if (crew.FindTruck(truck) is VehicleBase car && car!=null && Live.Same(car.cachedRigidbody,body))
                { support=truck; break; }
        return new
        {
            point=FieldSurvey.At(hit.point), up=hit.normal.y, gap=at.y-hit.point.y,
            attached, truck=support?.NetworkId, generation=support?.Generation,
            matches=attached && reference!=null && Live.Same(body,reference),
            local=attached ? FieldSurvey.At(body.transform.InverseTransformPoint(hit.point)) : (FieldSurvey.Point?)null,
            velocity=attached ? FieldSurvey.At(body.GetPointVelocity(hit.point)) : (FieldSurvey.Point?)null
        };
    }
}
