#nullable enable
using System;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Seats;

/// <summary>
/// Late-bound projection for the local peer only. Resolve the previous targets, a writable
/// brake and a matching PopMap signature before touching the input stack.
/// </summary>
internal sealed partial class UnitySeatPort : ISeatPort, ISeatVisual
{
    private const string Override = "Debug_OverrideVehicleToTrack";
    private const string Orbit = "UIWithCameraZoomAndOrbit";
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly ICrew bus;
    private object? vehicle, input, updater, walker, passengerTruck;
    private bool followingWalker, overridden;
    private Map? map;
    private sealed record Map(Guid Key, object Native, MethodInfo Pop, object Mode);
    private sealed record Snapshot(object Updater, object Parent);

    internal UnitySeatPort(ICrew bus)
    {
        this.bus = bus;
        inputEvents = bus.On<ViewInput>(ReadView);
        renderEvents = bus.On<RenderView>(Render);
    }

    private static object Require(object? value, string name)
    {
        if (!Live.Alive(value)) throw new InvalidOperationException("Missing " + name);
        return value!;
    }

    private static object ReadTransform(object? obj) =>
        Require(Live.Get(Require(obj, "truck"), "transform"), "truck transform");

    public bool TryTransform(Truck truck, out Vec position, out Vec eulerDegrees)
    {
        position = eulerDegrees = default;
        var obj = bus.FindTruck(truck);
        if (!Live.Alive(obj)) return false;
        var transform = Live.Get(obj, "transform");
        return Live.Alive(transform) && Live.TryPosition(Live.Get(transform, "position"), out position) &&
            Live.TryPosition(Live.Get(transform, "eulerAngles"), out eulerDegrees);
    }

    public ParkingBrake ReadBrake(Truck home)
    {
        vehicle = Require(bus.FindTruck(home), "local home truck");
        var player = Live.Get(vehicle, "CachedFusionPlayer");
        var inputType = Live.TypeOf("Il2Cpp.VehicleInput");
        input = Require(Live.Get(vehicle, "vehicleInput") ?? Live.Get(player, "vehicleInput") ??
            Live.Component(vehicle, inputType) ?? Live.Component(player, inputType) ??
            Live.Get(Live.VehicleWinch(vehicle), "vehicleInput"),
            "home VehicleInput");
        if (Live.Get(Live.Get(input, "Object"), "HasInputAuthority") is false)
            throw new InvalidOperationException("Lost home truck input authority");
        var type = input.GetType();
        if (type.GetProperty("handbrakeState", Instance)?.CanWrite != true &&
            type.GetField("handbrakeState", Instance) is not { IsInitOnly: false, IsLiteral: false })
            throw new InvalidOperationException("Cannot restore handbrakeState");
        return BrakeMode(input);
    }

    private static ParkingBrake BrakeMode(object owner)
    {
        if (Live.Get(owner, "handbrakeState") is Enum value && Enum.IsDefined(value.GetType(), value) &&
            Enum.TryParse<ParkingBrake>(value.ToString(), out var mode) && Enum.IsDefined(mode)) return mode;
        throw new InvalidOperationException("Unknown handbrakeState");
    }

    private static bool SameObject(object? original, object? current) =>
        Live.Alive(original) && Live.Alive(current) && (ReferenceEquals(original, current) ||
            (Live.Get(original, "Pointer") is IntPtr ptr && ptr != IntPtr.Zero && ptr.Equals(Live.Get(current, "Pointer"))));

    private object HomeInput(Truck home)
    {
        // CrewBus keeps the actual tracked wrapper. Do not write to a replacement, even under a reused ID.
        var current = Require(bus.FindTruck(home), "original home truck");
        if (!SameObject(vehicle, current))
            throw new InvalidOperationException("Home truck replaced");
        var owner = Require(input, "original VehicleInput");
        if (Live.Get(Live.Get(owner, "Object"), "HasInputAuthority") is false)
            throw new InvalidOperationException("Lost home truck input authority");
        return owner;
    }

    public object CaptureCamera()
    {
        updater = Require(Live.Get(Live.TypeOf("Il2Cpp.CameraFollowUpdater"), "ActiveCameraUpdater") ??
            Live.Get(Live.Get(vehicle, "CachedFusionPlayer"), "cameraFollowUpdater"), "local chase camera");
        var parent = Require(Live.Get(updater, "parent"), "original chase target");
        var transform = Live.TypeOf("UnityEngine.Transform");
        if (transform == null || !transform.IsInstanceOfType(parent) ||
            updater.GetType().GetMethod(Override, Instance, null, new[] { transform }, null) == null)
            throw new InvalidOperationException("No reversible chase target override");
        return new Snapshot(updater, parent);
    }

    public Guid PushOrbitMap()
    {
        if (map != null) throw new InvalidOperationException("Previous map still active");
        var type = Live.TypeOf("Il2Cpp.GameInput") ?? throw new InvalidOperationException("Missing GameInput");
        foreach (var push in type.GetMethods(Static))
        {
            if (push.Name != "PushMap" || push.ReturnType == typeof(void) || push.ContainsGenericParameters) continue;
            var args = push.GetParameters();
            if (args.Length != 2 || !args[0].ParameterType.IsEnum || args[1].ParameterType != typeof(int) ||
                !Enum.IsDefined(args[0].ParameterType, Orbit)) continue;
            var pop = type.GetMethod("PopMap", Static, null, new[] { push.ReturnType }, null);
            if (pop == null) continue;
            var mode = Enum.Parse(args[0].ParameterType, Orbit);
            // The native token may be Il2CppSystem.Guid. Retain it untouched, keyed by a managed handle.
            var native = push.Invoke(null, new object[] { mode, 0 }) ??
                throw new InvalidOperationException("GameInput returned no map token");
            map = new Map(Guid.NewGuid(), native, pop, mode);
            return map.Key;
        }
        throw new InvalidOperationException("Unrecognized GameInput.PushMap/PopMap pair");
    }

    public void PopMap(Guid token)
    {
        if (map == null || map.Key != token) throw new InvalidOperationException("Unexpected seat map token");
        if (map.Pop.Invoke(null, new[] { map.Native }) is false)
            throw new InvalidOperationException("GameInput rejected its map token");
        map = null;
    }

    public void Park(Truck home)
    {
        if (map == null || Live.Call(map.Pop.DeclaringType, "IsMapActive", map.Mode) is false)
            throw new InvalidOperationException("Orbit input map did not activate");
        var owner = HomeInput(home);
        var before = BrakeMode(owner);
        if (!Secure(before)) Engage(owner);
        nextEngage = bus.Current.NowMs + 1000;
        bus.Report("Seats", $"Park home={home.NetworkId}/{home.Generation} map={Orbit} brake={before} requested={!Secure(before)}");
    }

    private long nextEngage;

    // Engaged is the stock manual latch. AutoHandbrake by itself is a
    // policy, not a positive engagement, so ask the stock input to latch it.
    private static bool Secure(ParkingBrake mode) =>
        mode is ParkingBrake.Engaged or ParkingBrake.ExternallyEngaged;

    private static void Engage(object owner)
    {
        if ((!Live.Invoke(owner, "EngageExternalHandbrake", out var answer) &&
             !Live.Invoke(owner, "EngageExternalHandbrake", out answer, true)) || answer is false)
            throw new InvalidOperationException("Home truck rejected parking request");
    }

    internal bool Confirmed(Truck home)
    {
        if (map == null || Live.Call(map.Pop.DeclaringType,"IsMapActive",map.Mode) is false)
            throw new InvalidOperationException("Orbit input map no longer active");
        Require(updater, "local chase camera");
        bool secured = Secure(BrakeMode(HomeInput(home)));
        if (secured) nextEngage = 0;
        return secured;
    }

    internal bool CheckTrip(CrewState state)
    {
        Require(updater, "local chase camera");
        if (state.Mode == Mode.Riding && !SameObject(passengerTruck, bus.FindTruck(state.Current)))
            throw new InvalidOperationException("Passenger truck lost or replaced");
        // A covered map, a real tow, or a delayed brake must not dismount a
        // passenger or teleport a walker. Maintain only our own input lease.
        return MaintainBrake(state.Home);
    }

    internal bool MaintainBrake(Truck home)
    {
        var owner = HomeInput(home);
        if (Secure(BrakeMode(owner))) { nextEngage = 0; return true; }
        if (bus.Current.NowMs < nextEngage) return false;
        nextEngage = bus.Current.NowMs + 1000;
        try { Engage(owner); }
        catch (Exception) { return false; }
        return Secure(BrakeMode(owner));
    }

    public void RestoreBrake(Truck home, ParkingBrake original)
    {
        var owner = HomeInput(home);
        var current = Live.Get(owner, "handbrakeState");
        if (current is not Enum || !Enum.TryParse(current.GetType(), original.ToString(), out var value) ||
            !Live.Set(owner, "handbrakeState", value) || BrakeMode(owner) != original)
            throw new InvalidOperationException("Original handbrakeState not confirmed");
        input = vehicle = null;
    }

    private static void Retarget(object? camera, object target)
    {
        if (!Live.Invoke(Require(camera, "local chase camera"), Override, out var result,
            Require(target, "camera target")) || result is false)
            throw new InvalidOperationException("Chase camera could not follow target");
    }

    public void FollowTruck(Truck occupied)
    {
        ReleaseView();
        passengerTruck = bus.FindTruck(occupied);
        var transform = ReadTransform(passengerTruck);
        overridden = true;
        Retarget(updater, transform);
        followingWalker = false;
        EnterPassenger(occupied, transform);
    }

    public void FollowWalker(CameraTarget target)
    {
        if (!Live.Alive(walker))
        {
            var type = Live.TypeOf("UnityEngine.GameObject") ?? throw new InvalidOperationException("Missing GameObject");
            walker = Require(Activator.CreateInstance(type, "HillCrew walk camera target"), "walking target");
            followingWalker = false;
        }
        if (!followingWalker)
        {
            // The seat change can arrive after this frame's input. Transfer
            // the hood lease directly, including a native reset to Confined.
            // Restoring it first would show a pointer for one walking frame.
            mount = null;
            RestoreLens();
            SelectExterior();
            Grab(mayEnterEye && Live.Get(application,"isFocused") is true, enteringEye:true);
            var source = ReadTransform(passengerTruck ?? vehicle);
            walk.Exit(Live.Position(Live.Get(source, "eulerAngles")).Y);
            bus.Emit(walk.Heading);
        }
        eye = target.World;
        var transform = ReadTransform(walker);
        SetPose(transform, eye, new Vec(0, walk.Yaw, 0));
        if (followingWalker) return;
        overridden = true;
        Retarget(updater, transform);
        followingWalker = true;
        passengerTruck = null;
    }

    public void RestoreCamera(object saved)
    {
        var before = (Snapshot)saved;
        try
        {
            if (overridden) Retarget(before.Updater, before.Parent);
        }
        finally
        {
            var anchor = walker;
            passengerTruck = walker = updater = null;
            followingWalker = overridden = false;
            if (Live.Alive(anchor) && !Live.Invoke(Live.TypeOf("UnityEngine.Object"), "Destroy", out _, anchor))
                throw new InvalidOperationException("Could not destroy walking camera target");
        }
    }
}
