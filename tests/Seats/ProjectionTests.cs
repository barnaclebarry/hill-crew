#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Seats;
using Il2Cpp;
using UnityEngine;

// Projections represent the adapter's assumptions. No loader or game references are used here.
namespace UnityEngine
{
    public class Object
    {
        public static Object[] FindObjectsOfType(Type type) => VehicleCameraController.All;
        public bool Destroyed { get; private set; }
        public static implicit operator bool(Object? value) => value is { Destroyed: false };
        public static void Destroy(Object value) => value.Destroyed = true;
    }

    public readonly record struct Vector3(float x, float y, float z);

    public sealed class Transform : Object
    {
        public Vector3 position { get; set; }
        public Vector3 eulerAngles { get; set; }
        public Quaternion rotation { get; set; }
        public Transform? Parent;
        public bool IsChildOf(Transform parent) => Parent == parent;
        public Vector3 InverseTransformPoint(Vector3 p) => new(p.x - position.x, p.y - position.y, p.z - position.z);
    }

    public sealed class GameObject : Object
    {
        public Transform transform { get; } = new();
        public static GameObject? Last { get; private set; }
        public GameObject(string name) => Last = this;
    }
}

namespace Il2Cpp
{
    public sealed class VehicleInput : UnityEngine.Object
    {
        public enum Brake { Disengaged, AutoHandbrake, Engaged, ExternallyEngaged, Unknown }
        public Brake handbrakeState { get; set; } = Brake.AutoHandbrake;
        public bool Fail;
        public bool Delay;
        public bool Requested;
        public void SimulationTick()
        {
            if (Requested) handbrakeState = Brake.ExternallyEngaged;
            Requested = false;
        }
        public int Parks;
        private void EngageExternalHandbrake()
        {
            Parks++;
            if (!Fail) Requested = true;
            if (!Delay) SimulationTick();
        }
    }

    public sealed class CameraFollowUpdater : UnityEngine.Object
    {
        public static CameraFollowUpdater? ActiveCameraUpdater { get; set; }
        public Transform? parent { get; set; } = new();
        public int Overrides;
        public void Debug_OverrideVehicleToTrack(Transform value)
        {
            parent = value;
            Overrides++;
        }
    }

    public static class GameInput
    {
        public sealed class NativeToken { }
        public enum Map { Default, UIWithCameraZoomAndOrbit }
        public static HashSet<NativeToken> Maps { get; } = new();
        public static bool Active = true;
        public static bool IsMapActive(Map map) => Active && map == Map.UIWithCameraZoomAndOrbit;
        public static NativeToken PushMap(Map map, int priority = 17)
        {
            if (map != Map.UIWithCameraZoomAndOrbit || priority != 0) throw new Exception("Map or priority");
            var token = new NativeToken();
            Maps.Add(token);
            return token;
        }
        public static bool PopMap(NativeToken token) => Maps.Remove(token);
    }

    public sealed class Player
    {
        public Vehicle? vehicleBase;
        public VehicleInput vehicleInput { get; } = new();
        public CameraFollowUpdater cameraFollowUpdater { get; } = new();
    }

    public sealed partial class Vehicle : UnityEngine.Object
    {
        public Player CachedFusionPlayer { get; } = new();
        public Transform transform { get; } = new();
    }
}

internal static partial class Spec
{
    // Readback model only. The incident log established the error order and
    // count. These tick offsets deliberately vary, they are not a stock trace.
    private static void ParkingGate()
    {
        foreach (var id in new[]{1,2})
        foreach (int hz in new[]{30,60,120})
        {
            using var bus = new CrewBus(new(3,id,id==1,0,1f/hz));
            var truck = new Vehicle();
            var actor = id == 1 ? Driver : Drive;
            var home = id == 1 ? Truck1 : Truck2;
            var braking = truck.CachedFusionPlayer.vehicleInput;
            var camera = truck.CachedFusionPlayer.cameraFollowUpdater;
            CameraFollowUpdater.ActiveCameraUpdater = camera;
            var original = camera.parent;
            using var seats = new SeatModule();
            seats.Bind(bus);
            bus.Track(actor.Home,truck);
            bus.Emit(home);
            bus.Emit(actor);
            int requests=0;
            var sent = new List<Intent>();
            bus.On<Intent>(sent.Add);
            Intent? Exit() { requests++; return new Intent(ActionKind.Exit, actor.Home); }
            var step = 1000/hz;
            void Tick(int ms) => bus.Advance(bus.Current with {NowMs=bus.Current.NowMs+ms});
            bool Clean() => GameInput.Maps.Count==0 && camera.parent==original && !seats.SuppressDriving;
            braking.Delay=true;
            for(int n=1;n<=73;n++)
            {
                var initial = n%2==0 ? VehicleInput.Brake.AutoHandbrake : VehicleInput.Brake.Disengaged;
                braking.handbrakeState=initial;
                int before=braking.Parks;
                Check(seats.PrepareExit(actor,Exit) && !seats.PrepareExit(actor,Exit),
                    "Start one native request per press even under repeated input");
                for(int i=0;i<=n%7;i++) Tick(step);
                Check(requests==n-1 && sent.Count==n-1 && GameInput.Maps.Count==1 &&
                    camera.parent==original && braking.Parks==before+1 && seats.SuppressDriving,
                    $"pending brake neither commits nor drives, P{id} {hz}Hz #{n}");
                braking.SimulationTick();
                Tick(step);
                Check(requests==n && sent.Count==n && sent.Last().Kind==ActionKind.Exit,
                    "Only a positive readback unlocks a fresh exit check");
                if(n%3==0)
                    bus.Emit(new Decision(new Request(3,id,(uint)n,sent.Last()),false,"Blocked"));
                else
                {
                    bus.Emit(actor with { Mode=Mode.Walking, Seat=-1 });
                    Check(camera.parent!=original && GameInput.Maps.Count==1 && braking.Parks==before+1,
                        "Reuse preflight lease once on acceptance");
                    bus.Emit(actor);
                }
                Check(Clean() && initial==braking.handbrakeState, "Original camera, brake and input on denial or reboard");
            }
            braking.handbrakeState=VehicleInput.Brake.Disengaged;
            braking.Fail=true;
            for(int n=1;n<=73;n++)
            {
                int before=braking.Parks;
                seats.PrepareExit(actor,Exit);
                Tick(1250);
                Check(Clean() && requests==73 && sent.Count==73 && braking.Parks==before+1 &&
                    braking.handbrakeState==VehicleInput.Brake.Disengaged,
                    "Refused brake rolls back once and permits another attempt");
            }
            foreach(var secured in new[]{VehicleInput.Brake.Engaged,VehicleInput.Brake.ExternallyEngaged})
            {
                braking.handbrakeState=secured;
                int before=braking.Parks;
                seats.PrepareExit(actor,Exit);
                Check(sent.Last().Kind==ActionKind.Exit && braking.Parks==before && GameInput.Maps.Count==1,
                    "Already secured truck keeps stock brake mode");
                bus.Emit(new Decision(new Request(3,id,80,sent.Last()),false,"No safe exit"));
                Check(Clean() && braking.handbrakeState==secured, "Denied exit restores an already-secure lease");
            }
            Check(sent.Count==75 && requests==75,"Both manual and external states released a checked request");
            int baseline=sent.Count;
            braking.handbrakeState=VehicleInput.Brake.Disengaged;
            braking.Fail=false;
            seats.PrepareExit(actor,Exit);
            bus.Emit(home with {SpeedMps=-.37f});
            braking.SimulationTick();
            Tick(step);
            Check(Clean() && sent.Count==baseline && !seats.PrepareExit(actor,Exit),
                "Motion before or during readback prevents exit");
            bus.Emit(home);
            braking.Delay=false;
            seats.PrepareExit(actor,()=>null);
            Check(Clean() && sent.Count==baseline,"Door closed during preflight");
            seats.PrepareExit(actor,Exit);
            Tick(2700);
            Check(Clean() && sent.Count==baseline+1 && sent.All(i=>i.Kind==ActionKind.Exit),
                "Missing reply releases preflight without ReturnHome");
            var other = id==1 ? Truck2 : Truck1;
            var passenger = actor with { Mode=Mode.Riding, Current=other.Truck, Seat=1 };
            var target = new Vehicle();
            bus.Track(other.Truck,target);
            bus.Emit(other);
            bus.Emit(passenger);
            bus.Emit(home with {SpeedMps=4});
            int parks=braking.Parks;
            Check(seats.PrepareExit(passenger,()=>new Intent(ActionKind.Exit,other.Truck,1)) &&
                sent.Count==baseline+2 && sent.Last().Truck==other.Truck &&
                target.CachedFusionPlayer.vehicleInput.Parks==0 && braking.Parks==parks,
                "Passenger can leave a stopped truck while home truck is towed, with no brake write");
            bus.Emit(actor);
            Check(Clean(),"Passenger lease released once");

            // The brake can lose its positive readback while the host's
            // approval is in flight. Retain that exact confirmed trip only.
            bus.Emit(home);
            foreach(bool board in new[]{false,true})
            {
                var trip=board ? passenger : actor with { Mode=Mode.Walking, Seat=-1 };
                var intent=board ? new Intent(ActionKind.Board,other.Truck,1) :
                    new Intent(ActionKind.Exit,actor.Home,0,new Target(0,TargetKind.None,trip.Position));
                braking.handbrakeState=VehicleInput.Brake.Disengaged;
                int before=sent.Count;
                Check(seats.PrepareExit(actor,()=>intent) && sent.Count==before+1 &&
                    sent.Last()==intent && braking.handbrakeState==VehicleInput.Brake.ExternallyEngaged,
                    "Preflight is still required before either departure");
                var token=GameInput.Maps.Single();
                braking.handbrakeState=VehicleInput.Brake.AutoHandbrake;
                braking.Fail=true;
                int start=braking.Parks;
                bus.Emit(trip);
                bus.Emit(trip);
                Tick(250); Tick(750);
                Check(sent.Count==before+1 && seats.SuppressDriving && camera.parent!=original &&
                    GameInput.Maps.SetEquals(new[]{token}) && braking.Parks==start+2 &&
                    braking.handbrakeState==VehicleInput.Brake.AutoHandbrake &&
                    target.CachedFusionPlayer.vehicleInput.Parks==0,
                    "Refused repark maintains the confirmed lease and retries only on home, once per second");
                braking.Delay=true;
                braking.Fail=false;
                Tick(1000);
                Check(braking.Parks==start+3 && braking.Requested && seats.SuppressDriving,
                    "Repark may complete on a later simulation tick");
                braking.SimulationTick();
                Tick(1250);
                Check(sent.Count==before+1 && braking.Parks==start+3 && seats.SuppressDriving &&
                    braking.handbrakeState==VehicleInput.Brake.ExternallyEngaged &&
                    GameInput.Maps.SetEquals(new[]{token}),"Reconfirmed without a fresh lease or recall");
                braking.Delay=false;
                bus.Emit(actor);
                Check(Clean() && braking.handbrakeState==VehicleInput.Brake.Disengaged,
                    "Restore original pre-trip mode after recovery");
            }
            Check(seats.PrepareExit(actor,()=>new Intent(ActionKind.Board,other.Truck,1)),
                "Outstanding direct boarding request");
            braking.handbrakeState=VehicleInput.Brake.AutoHandbrake;
            bus.Emit(actor with { Mode=Mode.Walking, Seat=-1 });
            Check(sent.Last().Kind==ActionKind.ReturnHome && GameInput.Maps.Count==0 && camera.parent==original,
                "An unrelated assignment cannot inherit the approved trip's repark path");
            bus.Emit(actor);
            CameraFollowUpdater.ActiveCameraUpdater=null;
        }
    }

    private static void Projection()
    {
        ViewTests();
        MountTests();
        using var bus = new CrewBus(new(3, 2, false, 0, .02f));
        var target = new Vehicle();
        var home = new Vehicle();
        var original = home.CachedFusionPlayer;
        var camera = original.cameraFollowUpdater;
        CameraFollowUpdater.ActiveCameraUpdater = camera;
        var savedCamera = camera.parent;
        var brakes = original.vehicleInput;
        var baseline = new GameInput.NativeToken();
        GameInput.Maps.Add(baseline);
        using var module = new SeatModule();
        module.Bind(bus); // No explicit ISeatPort registration.
        bus.Track(T1, target);
        bus.Track(T2, home);
        bus.Emit(Truck1);
        bus.Emit(Truck2);
        bus.Emit(Drive);
        var heading = default(LocalView);
        bus.On<LocalView>(v => heading = v);
        var poses = new List<SeatPose>();
        var requests = new List<Intent>();
        bus.On<SeatPose>(poses.Add);
        bus.On<Intent>(requests.Add);
        bus.Emit(Walk);
        var anchor = GameObject.Last;
        Check(heading == new LocalView(0, true, true), "Exit publishes an eye-level movement heading");
        Check(anchor != null && camera.parent == anchor.transform &&
            GameInput.Maps.Count == 2 && brakes.handbrakeState == VehicleInput.Brake.ExternallyEngaged,
            "Late-bound exit retargets and parks the home car");
        bus.Emit(new CameraTarget(new(2, 3, 4), 70));
        Check(camera.parent!.position == new Vector3(2, 3, 4) &&
            camera.parent.eulerAngles == new Vector3(0, 0, 0) && camera.Overrides == 1,
            "Reversing changes travel yaw without turning the camera target");
        EyeTest(bus, camera);
        bus.Emit(Ride);
        target.transform.position = new Vector3(88, 4, 7);
        target.transform.eulerAngles = new Vector3(0, 90, 0);
        bus.Advance(bus.Current with { NowMs = 50 });
        var pose = poses.Single(s => s.Seat == 1);
        Check(camera.parent == target.transform && MathF.Abs(pose.World.X - 88.25f) < .001f &&
            MathF.Abs(pose.World.Z - 6.57f) < .001f, "Live projection reads rendered pose");
        Check(brakes.Parks == 1 && target.CachedFusionPlayer.vehicleInput.Parks == 0 &&
            target.CachedFusionPlayer.cameraFollowUpdater.Overrides == 0, "Never change remote input or camera");
        brakes.handbrakeState = VehicleInput.Brake.Disengaged;
        bus.Advance(bus.Current with { NowMs = 249 });
        Check(brakes.Parks == 1, "Limit native brake checks");
        GameInput.Active = false;
        bus.Advance(bus.Current with { NowMs = 250 });
        Check(brakes.Parks == 2 && brakes.handbrakeState == VehicleInput.Brake.ExternallyEngaged &&
            GameInput.Maps.Count == 2 && requests.Count == 0, "Repark only home without replacing a covered map");
        GameInput.Active = true;
        bus.Emit(Walk);
        Check(GameObject.Last == anchor && camera.parent == anchor!.transform, "Reuse walker target across a trip");
        bus.Emit(Drive);
        Check(anchor!.Destroyed && camera.parent == savedCamera && brakes.handbrakeState == VehicleInput.Brake.AutoHandbrake &&
            GameInput.Maps.SetEquals(new[] { baseline }), "Restore native target, map identity and exact brake");

        camera.parent = null;
        bus.Emit(Walk);
        Check(requests.Count == 1 && GameInput.Maps.Count == 1 && brakes.Parks == 2,
            "Missing original camera cannot activate any native input changes");
        bus.Emit(Drive);
        camera.parent = savedCamera;
        brakes.handbrakeState = VehicleInput.Brake.Unknown;
        bus.Emit(Walk);
        Check(requests.Count == 2 && GameInput.Maps.Count == 1 && brakes.Parks == 2, "Reject unknown brake mode");
        bus.Emit(Drive);
        brakes.handbrakeState = VehicleInput.Brake.Disengaged;
        brakes.Fail = true;
        bus.Emit(Ride);
        Check(requests.Count == 3 && GameInput.Maps.Count == 1 && camera.parent == savedCamera &&
            brakes.handbrakeState == VehicleInput.Brake.Disengaged, "Unconfirmed brake rolls back the native map");
        bus.Emit(Drive);
        brakes.Fail = false;
        bus.Emit(Ride with { Home = T1, Current = T2 });
        Check(requests.Count == 4 && target.CachedFusionPlayer.vehicleInput.Parks == 0,
            "Mismatched local home cannot brake the other player's vehicle");
        bus.Emit(Drive);
        GameInput.Active = false;
        bus.Emit(Ride);
        Check(requests.Count == 5 && GameInput.Maps.Count == 1 && camera.parent == savedCamera,
            "Inactive orbit map blocks boarding and pops the exact token");
        GameInput.Active = true;
        bus.Emit(Drive);
        bus.Emit(Ride);
        UnityEngine.Object.Destroy(target);
        bus.Advance(bus.Current with { NowMs = 500 });
        bus.Advance(bus.Current with { NowMs = 750 });
        Check(requests.Count == 6 && requests.Last() == new Intent(ActionKind.ReturnHome, T2) &&
            GameInput.Maps.Count == 1 && camera.parent == savedCamera,
            "Destroyed truck still in roster triggers one recovery and releases native controls");
        bus.Emit(Drive);
        target = new Vehicle();
        bus.Track(T1, target);
        bus.Emit(Ride);
        brakes.Fail = true;
        brakes.handbrakeState = VehicleInput.Brake.Disengaged;
        bus.Advance(bus.Current with { NowMs = 1000 });
        Check(requests.Count == 6 && GameInput.Maps.Count == 2 && camera.parent==target.transform,
            "A failed repark leaves the committed passenger in control");
        bus.Emit(Walk);
        bus.Emit(Truck2 with { SpeedMps = 3.4f });
        for (int n=1;n<=73;n++) bus.Advance(bus.Current with { NowMs = 1000+n*250 });
        Check(requests.Count == 6 && GameInput.Maps.Count==2 && module.SuppressDriving &&
            camera.parent == GameObject.Last?.transform, "Moving home truck does not pull the walker home");
        brakes.Fail = false;
        bus.Emit(Drive);
        bus.Emit(Ride);
        var replacement = new Vehicle();
        replacement.CachedFusionPlayer.vehicleInput.handbrakeState = VehicleInput.Brake.Disengaged;
        bus.Track(T2, replacement);
        bus.Emit(Drive);
        Check(replacement.CachedFusionPlayer.vehicleInput.handbrakeState == VehicleInput.Brake.Disengaged &&
            GameInput.Maps.SetEquals(new[] { baseline }) && camera.parent == savedCamera,
            "Even same-key replacement is protected and other resources released");
        GameInput.Maps.Remove(baseline);
        CameraFollowUpdater.ActiveCameraUpdater = null;
    }
}
