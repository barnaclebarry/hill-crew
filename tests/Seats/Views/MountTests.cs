#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace UnityEngine
{
    public readonly record struct Quaternion(float x, float y, float z, float w);
    public enum QueryTriggerInteraction { Ignore }
    public sealed record Collider(Transform transform);
    public sealed record RaycastHit(float distance, Collider collider)
    {
        public RaycastHit() : this(0, new(new())) { }
    }
    public static class Physics
    {
        public static RaycastHit? FollowHit;
        public static bool SphereCast(Vector3 from, float radius, Vector3 direction, out RaycastHit hit,
            float distance, int mask, QueryTriggerInteraction mode)
        {
            hit = FollowHit ?? new();
            return FollowHit != null && hit.distance <= distance;
        }

        public static RaycastHit[] Obstacles = Array.Empty<RaycastHit>();
        public static RaycastHit[] SphereCastAll(Vector3 from, float radius, Vector3 direction,
            float distance, int mask, QueryTriggerInteraction mode) => throw new NotSupportedException("Stripped");
        public static int SphereCastNonAlloc(Vector3 from, float radius, Vector3 direction,
            RaycastHit[] buffer, float distance, int mask, QueryTriggerInteraction mode)
        {
            int count=Math.Min(buffer.Length,Obstacles.Length);
            Array.Copy(Obstacles,buffer,count);
            return count;
        }
    }
}

namespace Il2Cpp
{
    public sealed record Wheel(float tireRadius, Vector3 Center);
    public sealed record WheelState(Wheel wheelCol);
    public sealed partial class Vehicle
    {
        public VehicleCameraAnchor? Hood;
        public VehicleCameraAnchor[] GetComponentsInChildren(Type type, bool inactive) =>
            Hood == null ? Array.Empty<VehicleCameraAnchor>() : new[] { Hood };
        public WheelState[] wheelState { get; } =
        {
            new(new(.45f, new(-.91f, .35f, -1.5f))), new(new(.45f, new(.91f, .35f, -1.5f))),
            new(new(.45f, new(-.91f, .35f, 1.5f))), new(new(.45f, new(.91f, .35f, 1.5f)))
        };
        public Vector3 GetWheelLocalPosition(Wheel wheel) => wheel.Center;
    }

    // Camera defaults measured on the stock trial vehicle in 27598189.
    public enum VehicleCameraView { Orbit, Hood, Rear }
    public sealed class VehicleCameraAnchor : UnityEngine.Object
    {
        public VehicleCameraView View { get; set; } = VehicleCameraView.Hood;
        public float MaxLookYaw => 60;
        public float MaxLookPitchUp => 30;
        public float MaxLookPitchDown => 15;
        public Vector3 GetLookDownOffset(float amount) => new(0, amount * .19283628f, amount * .22981334f);
        public Transform transform { get; } = new();
    }

    public sealed class VehicleCameraController : UnityEngine.Object
    {
        public static VehicleCameraController[] All = Array.Empty<VehicleCameraController>();
        public readonly Dictionary<VehicleCameraView, VehicleCameraAnchor> anchors = new();
        public int Selections;
        public readonly Player localPlayer;
        public VehicleCameraView SelectedView { get; private set; }
        public VehicleCameraView LiveView { get; set; }
        public float mousePixelsForFullLook => 300;
        public float fieldOfView => 65;
        public bool HasView(VehicleCameraView v) => anchors.ContainsKey(v);
        public bool TrySelect(VehicleCameraView v)
        {
            if (v != VehicleCameraView.Orbit && !HasView(v)) return false;
            Selections++;
            SelectedView = LiveView = v;
            return true;
        }
        public VehicleCameraController(Vehicle car)
        {
            localPlayer = car.CachedFusionPlayer;
            localPlayer.vehicleBase = car;
            var p = car.transform.position;
            car.Hood = new();
            car.Hood.transform.Parent = car.transform;
            car.Hood.transform.position = new(p.x, p.y + 1.45f, p.z + .75f);
            // The field truck's hood faces five degrees above its forward axis.
            car.Hood.transform.eulerAngles = new(355, 0, 0);
            anchors[VehicleCameraView.Hood] = car.Hood;
        }
    }
}

internal static partial class Spec
{
    private static void MountTests()
    {
        using var bus = new CrewBus(new(3, 2, false, 0, 1f / 60));
        var car = new Vehicle();
        var other = new Vehicle();
        other.transform.position = new(12, 3, 24);
        var local = new VehicleCameraController(car);
        var foreign = new VehicleCameraController(other);
        VehicleCameraController.All = new[] { foreign, local };
        CameraFollowUpdater.ActiveCameraUpdater = car.CachedFusionPlayer.cameraFollowUpdater;
        using var module = new SeatModule();
        module.Bind(bus);
        bus.Track(T1, other);
        bus.Track(T2, car);
        bus.Emit(Truck1);
        bus.Emit(Truck2);
        bus.Emit(Drive);
        var mouse = Mouse.current;
        var camera = Camera.main;
        bool Looks(float yaw, float pitch)
        {
            const float rad = MathF.PI / 180;
            var actual = camera.transform.rotation;
            var expected = Q.CreateFromYawPitchRoll(yaw * rad, pitch * rad, 0);
            return MathF.Abs(Q.Dot(new Q(actual.x, actual.y, actual.z, actual.w), expected)) > .999999f;
        }
        var scripted = Play with { AllowCursor = false };
        Vector3 Move(float x = 0, float y = 0)
        {
            mouse.delta.Value = new(x, y, 0);
            for (int i = 0; i < 50; i++)
            {
                bus.Emit(scripted);
                mouse.delta.Value = default;
                bus.Emit(new RenderView());
            }
            return camera.transform.position;
        }
        local.anchors[VehicleCameraView.Hood] = other.Hood!;
        bus.Emit(scripted);
        Check(local.Selections == 0 && local.SelectedView == VehicleCameraView.Orbit,
            "A stale driver dictionary cannot select a different truck's hood");
        local.anchors[VehicleCameraView.Hood] = car.Hood!;
        car.Hood!.View = VehicleCameraView.Rear;
        bus.Advance(bus.Current with { NowMs = 300 });
        bus.Emit(scripted);
        Check(local.Selections == 0, "A rear mount under the correct truck cannot impersonate its hood");
        car.Hood.View = VehicleCameraView.Hood;
        bus.Advance(bus.Current with { NowMs = 600 });
        Move();
        Check(local.Selections == 1 && local.LiveView == VehicleCameraView.Hood && foreign.Selections == 0 &&
            Cursor.visible && Cursor.lockState == CursorLockMode.Confined, "Native local Hood once, no scripted grab");
        Physics.Obstacles = new[] { new RaycastHit(.01f, new(car.Hood!.transform)) };
        var side = Move(-860, -25);
        Check(side.x < -1.3f && side.z < .35f, "Driver sees along the body on the left, ignoring own hull");
        Check(Looks(-172, 5), "A five-degree hood tilt cannot double the driver side pitch");
        var down = Move(0, -400);
        var q = camera.transform.rotation;
        var ray = V.Transform(V.UnitZ, new Q(q.x, q.y, q.z, q.w));
        Check(ray.Y < -.99f && down.x < -1.3f, "Steep aim reaches driver-side ground beyond the stock pitch limit");
        Check(Move() == down && local.Selections == 1, "Hold inspection beyond native recenter delay");
        car.Hood.transform.Parent = other.transform;
        camera.transform.position = new(5, 7, 9);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(5, 7, 9), "Skip a driver anchor moved between input and render");
        car.Hood.transform.Parent = car.transform;
        bus.Emit(Play);
        Application.isFocused = false;
        mouse.delta.Value = new(400, -120, 0);
        bus.Emit(Play with { Toggle = true });
        bus.Emit(new RenderView());
        Check(Cursor.visible && camera.transform.position == down && local.Selections == 1,
            "A blurred driver keeps the inspection without consuming mouse or B");
        Application.isFocused = true;
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(!Cursor.visible && camera.transform.position == down, "Refocus ignores the stale delta");
        mouse.delta.Value = default;
        Cursor.lockState=CursorLockMode.Confined;
        Cursor.visible=true;
        int hoodLocks=Cursor.Locks, hoodShows=Cursor.Visibility;
        for(int frame=0;frame<45;++frame) bus.Emit(Play);
        Check(!Cursor.visible && Cursor.Visibility==hoodShows+1 && Cursor.Locks==hoodLocks,
            "delayed foreground cursor reset hides once without fighting the native hood");
        local.LiveView = VehicleCameraView.Orbit;
        bus.Emit(Play with { Ui = true, Toggle = true });
        camera.transform.position = new Vector3(5, 7, 9);
        Check(Move(999) == new Vector3(5, 7, 9) && Cursor.visible && local.Selections == 1,
            "Temporary orbit has presentation priority without changing the selected mode");
        local.LiveView = VehicleCameraView.Hood;
        Check(Move(999) == down, "Ignore stale delta on the first hood frame");
        var forward = Move(860, 425);
        Check(forward == car.Hood.transform.position && Looks(0, -5), "Looking forward restores the stock anchor and pitch");
        bus.Emit(scripted with { Toggle = true });
        Move();
        Check(local.Selections == 2 && local.LiveView == VehicleCameraView.Orbit, "One exterior toggle");
        local.anchors[VehicleCameraView.Hood] = other.Hood!;
        bus.Emit(scripted with { Toggle = true });
        Check(local.Selections == 2 && local.LiveView == VehicleCameraView.Orbit,
            "B must recheck the driver's native entry after a mount swap");
        local.anchors[VehicleCameraView.Hood] = car.Hood;
        bus.Emit(scripted with { Toggle = true });
        Check(local.Selections == 3 && local.LiveView == VehicleCameraView.Hood, "Return to native Hood");
        local.TrySelect(VehicleCameraView.Orbit);
        Move();
        Check(local.Selections == 4, "Native manual switch is never fought");
        bus.Emit(Walk);
        bus.Emit(Ride);
        Physics.Obstacles = Array.Empty<RaycastHit>();
        Check(Move() == other.Hood!.transform.position && camera.fieldOfView == 65 && Looks(0, -5),
            "Borrow the occupied hood including its forward pitch");
        Move(860, -25);
        Check(Looks(172, 5), "Passenger side view uses the occupied truck axes");
        var right = Move(-190, -390);
        Check(Looks(134, 83), "Passenger ground inspection keeps pitch and roll on a tilted hood");
        Check(right.x > 13.3f && right.z > 24 && other.transform.position == new Vector3(12, 3, 24) &&
            foreign.Selections == 0 && foreign.LiveView == VehicleCameraView.Orbit, "Passenger inspects right independently");
        bus.Emit(scripted with { Focused = false, Toggle = true });
        camera.transform.position = default;
        bus.Emit(new RenderView());
        Check(camera.transform.position == right && camera.fieldOfView == 65,
            "Background passenger retains the last independent view with no toggle");
        other.Hood.transform.Parent = car.transform;
        camera.transform.position = new(5, 4, 3);
        bus.Emit(scripted);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(5, 4, 3) && camera.fieldOfView == 52 &&
            camera.nearClipPlane == .3f, "Reparented passenger anchor cannot keep the borrowed lens");
        other.Hood.transform.Parent = other.transform;
        Check(Move(999) == right, "Passenger reuses a verified anchor without applying the stale delta");
        var barrier = new Collider(new Transform());
        Physics.Obstacles = new[] { new RaycastHit(1.1f, barrier), new RaycastHit(.015f, new(other.Hood.transform)),
            new RaycastHit(.52f, barrier) };
        var blocked = Move();
        Check(blocked.x > 12 && blocked.x < 12.5f, "Nearest exterior obstruction limits a passenger lean");
        Physics.Obstacles=new RaycastHit[64];
        Array.Fill(Physics.Obstacles,new RaycastHit(.015f,new(other.Hood.transform)));
        Check(MathF.Abs(Move().x-12)<.001f,"A saturated probe cannot clear a passenger view");
        Physics.Obstacles=Array.Empty<RaycastHit>();
        Check(Move()==right,"Old contacts cannot hold the view after the wall is gone");
        bus.Emit(scripted with { Toggle = true });
        camera.transform.position = new(5, 4, 3);
        Check(Move() == new Vector3(5, 4, 3) && camera.fieldOfView == 52 && camera.nearClipPlane == .3f,
            "Passenger exterior releases the borrowed hood lens");
        UnityEngine.Object.Destroy(other.Hood);
        other.Hood = new VehicleCameraAnchor();
        other.Hood.transform.Parent = other.transform;
        other.Hood.transform.position = new(12, 4.6f, 24.8f);
        bus.Emit(scripted with { Toggle = true });
        Check(Move() == other.Hood.transform.position && foreign.Selections == 0,
            "B reacquires the occupied truck's replacement hood without selecting on the remote controller");
        Physics.Obstacles = Array.Empty<RaycastHit>();
        bus.Emit(Drive);
        Move();
        Check(local.LiveView == VehicleCameraView.Hood && foreign.Selections == 0, "Return to one's own hood");
        bus.Emit(Play);
        Check(Cursor.lockState == CursorLockMode.Locked, "Focused owner gets relative mouse look");
        // Foreground replay. Unity can reset the hood to a visible confined
        // cursor between input and an accepted exit in that same frame.
        Cursor.lockState=CursorLockMode.Confined;
        Cursor.visible=true;
        int exitLocks=Cursor.Locks, exitShows=Cursor.Visibility;
        bus.Emit(Walk);
        Check(Cursor.lockState==CursorLockMode.Locked && !Cursor.visible &&
            Cursor.Locks==exitLocks+1 && Cursor.Visibility==exitShows+1,
            "first walking render already owns the hidden pointer");
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(Cursor.Locks==exitLocks+1 && Cursor.Visibility==exitShows+1,
            "second walking frame writes neither cursor field");
        Application.isFocused = false;
        bus.Emit(Play);
        Check(Cursor.visible && Cursor.lockState == CursorLockMode.Confined, "Unity blur cannot hold the system cursor");
        Application.isFocused = true;
        bus.Emit(new Reset(4, "scene changed"));
        Check(local.LiveView == VehicleCameraView.Orbit && foreign.Selections == 0 && GameInput.Maps.Count == 0,
            "Reset restores original native view even when already driving");
        VehicleCameraController.All = Array.Empty<VehicleCameraController>();
        CameraFollowUpdater.ActiveCameraUpdater = null;
        Sightlines();
    }

    private static void Sightlines()
    {
        foreach (int hz in new[] { 30, 60, 120 })
        foreach (int side in new[] { -1, 1 })
        foreach (float slope in new[] { 0f, .24f, -.17f })
        {
            var model = new HoodLook();
            model.Configure(side == 1, 1.1f, .24f, new(0, .19283628f, .22981334f), 60, 30, 15, 300);
            model.Read(true, default);
            model.Read(true, new(865 * side, -425, 0, false, false));
            var truck = Q.CreateFromYawPitchRoll(.71f, slope, slope / 3);
            var hood = new V(0, 1.45f, .75f);
            var anchor = truck * Q.CreateFromYawPitchRoll(0, -5 * MathF.PI / 180, 0);
            var heading = V.Transform(V.UnitZ, model.Rotation(truck, anchor));
            for (int n = 0; n < hz * 2; n++)
            {
                var position = V.Transform(V.UnitZ * (.4f * n / hz), truck);
                var camera = position + V.Transform(hood + model.Offset(hood, 1f / hz), truck);
                if (n < hz) continue;
                var up = V.Transform(V.UnitY, truck);
                var ground = camera - heading * (V.Dot(camera - position, up) / V.Dot(heading, up));
                var contact = V.Transform(ground - position, Q.Conjugate(truck));
                Check(side * contact.X is > 1.25f and < 1.55f && MathF.Abs(contact.Z) < .4f,
                    "Ground sightline stays beside occupied door while crawling on a slope");
            }
        }
        Console.WriteLine("Synthetic hood. Two seats, level and inclined crawls at 30, 60 and 120 Hz, wall shortening.");
    }
}
