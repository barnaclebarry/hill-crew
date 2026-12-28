using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

/// <summary>One private two-truck course per process. Only owned Unity objects are writable.</summary>
internal sealed class DuoWorld : IDisposable, IWalkingInput, IWaterProbe
{
    // GameWorld reads these members through Live. The runner and authority identities
    // are independent of which truck is carrying the passenger on this trip.
    private sealed record Peer(int RawEncoded);
    private sealed record Runner(Peer LocalPlayer)
    {
        public bool IsRunning => true;
        public bool IsServer => LocalPlayer.RawEncoded == 1;
    }
    private sealed record Car(Peer InputAuthority, uint Id, bool HasInputAuthority);
    private sealed class Body
    {
        public object linearVelocity = Live.Vector(default);
        public CabPose Cab;
    }
    private sealed record Player(Car Object, object vehicleBase, Body rigidbody);
    private sealed record Manager(Runner NetworkRunner)
    {
        public static Manager Instance { get; set; }
        public Dictionary<int, Player> SpawnedCharacters { get; } = new();
    }

    private readonly List<object> owned = new();
    private readonly List<object> curbs = new();
    private readonly Manager manager;
    private readonly object driverCab;
    private readonly Truck home;
    private readonly int me;
    private readonly bool manual;
    private WalkAxes axes;
    private Controls controls;
    private bool disposed;

    public GameWorld Game { get; } = new(typeof(Manager), typeof(Player), null, null);
    public Vec Origin { get; } = new(-317, 640, 411);
    public object LocalPlayer { get; }
    public bool Parked => controls?.Parked == true;
    public bool Restored => controls?.Restored == true;
    public float Forward { get; set; }

    public DuoWorld(int me, int driver, bool manual = false)
    {
        if (me is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(me));
        if (driver is not (1 or 2) || (manual && driver != 1)) throw new ArgumentOutOfRangeException(nameof(driver));
        if (Manager.Instance != null) throw new InvalidOperationException("Duo course already active");
        this.me = me;
        this.manual = manual;
        manager = new Manager(new Runner(new Peer(me)));
        try
        {
            Create("Floor", Origin with { Y = Origin.Y - .25f }, manual ? new Vec(38, .5f, 38) : new Vec(16, .5f, 24));
            for (int i = 1; i <= 2; ++i)
            {
                float x = i == driver ? 0 : 3.1f;
                var cab = Create("Cab" + i, Origin with { X = Origin.X + x, Y = Origin.Y + .5f });
                var car = new Car(new Peer(i), (uint)(100 + i), i == me);
                var player = new Player(car, cab, new Body { Cab = new CabPose(x, 0, 0, 0) });
                manager.SpawnedCharacters.Add(i, player);
                if (i == driver) driverCab = cab;
                if (i == me)
                {
                    LocalPlayer = player;
                    home = new Truck(car.Id, car.Id);
                }
            }
            Manager.Instance = manager;
        }
        catch { Dispose(); throw; }
    }

    private static Type Unity(string name) => Live.TypeOf("UnityEngine." + name) ??
        throw new MissingMemberException("UnityEngine." + name);

    private static void Place(object item, Vec position)
    {
        if (!Live.Set(Live.Get(item, "transform"), "position", Live.Vector(position)))
            throw new MissingMemberException("Duo transform position");
    }

    private object Create(string name, Vec position, Vec? size = null)
    {
        var item = Activator.CreateInstance(Unity("GameObject"), "HillCrew.Duo." + name);
        owned.Add(item);
        if (!Live.Invoke(Unity("Object"), "DontDestroyOnLoad", out _, item) ||
            !Live.Invoke(item, "SetActive", out _, false))
            throw new MissingMemberException("Duo root setup");
        Place(item, position);
        if (size is Vec dimensions)
        {
            var box = Unity("BoxCollider");
            var type = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", box) ?? box;
            var added = Live.Call(item, "AddComponent", type);
            var collider = box.IsInstanceOfType(added) ? added : Live.Component(item, box);
            if (!Live.Alive(collider) || !Live.Set(collider, "size", Live.Vector(dimensions)))
                throw new MissingMemberException("Duo floor collider");
        }
        if (!Live.Invoke(item, "SetActive", out _, true)) throw new MissingMemberException("Duo root activation");
        return item;
    }

    public float CabOffset => Live.TryPosition(Live.Get(Live.Get(driverCab, "transform"), "position"), out var pos)
        ? pos.Z - Origin.Z : throw new InvalidOperationException("Missing cab position");

    // Test geometry only. Never called in Play, in a stock session or on
    // the ordinary Duo route. The floor, trucks and input remain unchanged.
    internal void Curb(bool rightOnly)
    {
        if (manual || disposed || MathF.Abs(CabOffset)>.001f || curbs.Count!=(rightOnly ? 0 : 1))
            throw new InvalidOperationException("Unexpected exit course");
        void Add(float x,float z,float width,float length)=>curbs.Add(Create("Curb",
            new Vec(Origin.X+x,Origin.Y+.15f,Origin.Z+z),new Vec(width,.30f,length)));
        // The ordinary foot ray still hits the floor. The standing capsule
        // overlaps a low lip 15 cm inboard. The outer route can step over it.
        if (rightOnly) Add(1.5f,0,.08f,5.1f);
        else
        {
            Add(-1.5f,0,.08f,5.1f);
            Add(0,2.65f,3,.08f);
            Add(0,-2.65f,3,.08f);
        }
    }

    internal bool CurbsReleased=>disposed && owned.Count==0 && curbs.Count==4 &&
        curbs.TrueForAll(o=>!Live.Alive(o) || Live.Get(o,"activeSelf") is false);

    public void Move(float metres)
    {
        if (disposed) throw new ObjectDisposedException(nameof(DuoWorld));
        if (manual) throw new InvalidOperationException("Scripted travel unavailable while driving");
        if (!float.IsFinite(metres)) throw new ArgumentOutOfRangeException(nameof(metres));
        Place(driverCab, Origin with { Y = Origin.Y + .5f, Z = Origin.Z + metres });
    }

    private void RequireManual()
    {
        if (disposed) throw new ObjectDisposedException(nameof(DuoWorld));
        if (!manual) throw new InvalidOperationException("Manual controls unavailable on a scripted trip");
    }

    internal CabPose GetCab(int player)
    {
        RequireManual();
        if (player is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(player));
        return manager.SpawnedCharacters[player].rigidbody.Cab;
    }

    private void ApplyCab(int player, CabPose pose)
    {
        RequireManual();
        if (!pose.Valid) throw new ArgumentOutOfRangeException(nameof(pose));
        var car = manager.SpawnedCharacters[player];
        if (car.rigidbody.Cab == pose) return;
        Place(car.vehicleBase, new Vec(Origin.X + pose.X, Origin.Y + .5f, Origin.Z + pose.Z));
        if (!Live.Set(Live.Get(car.vehicleBase, "transform"), "eulerAngles", Live.Vector(new Vec(0, pose.Yaw, 0))))
            throw new MissingMemberException("Duo transform rotation");
        // GameWorld retains this rigidbody between roster scans. Publish an
        // actual velocity vector so exit and boarding checks see both directions.
        float angle = pose.Yaw * MathF.PI / 180;
        car.rigidbody.linearVelocity = Live.Vector(new Vec(MathF.Sin(angle) * pose.Speed, 0, MathF.Cos(angle) * pose.Speed));
        car.rigidbody.Cab = pose;
    }

    internal void SetPeer(CabPose pose) => ApplyCab(3 - me, pose);

    internal void Drive(float throttle, float steer, float delta) =>
        ApplyCab(me, GetCab(me).Drive(Parked ? 0 : throttle, steer, delta, GetCab(3 - me)));

    internal void Walk(float right, float forward, float yaw, bool jog)
    {
        RequireManual();
        axes = new WalkAxes(right, forward, yaw, jog);
    }

    public void Register(CrewBus bus)
    {
        if (disposed) throw new ObjectDisposedException(nameof(DuoWorld));
        // Leave IFootPort unregistered so WalkerModule creates and disposes its own
        // production UnityFootPort (including the controller and UnityHumanView).
        bus.Register<IWalkingInput>(this);
        bus.Register<IWaterProbe>(this);
        controls = new Controls(bus, home);
        bus.Register<ISeatPort>(controls);
        bus.Register<ISeatVisual>(controls);
    }

    WalkAxes IWalkingInput.ReadAxes() => manual ? axes : new WalkAxes(0, Forward, 0);
    bool IWaterProbe.TryDepth(Vec ground, out float metres)
    {
        metres = 0;
        // The foot motor stops at an unsupported point. Keep a safety margin
        // inside the collider and leave space to dismount at the driving limit.
        return MathF.Abs(ground.Y - Origin.Y) < .1f &&
            (!manual || (MathF.Abs(ground.X - Origin.X) <= 17.5f && MathF.Abs(ground.Z - Origin.Z) <= 17.5f));
    }

    // No real camera, input map or brake changes. Each bus owns one lease.
    private sealed class Controls : ISeatPort, ISeatVisual
    {
        private readonly CrewBus bus;
        private readonly Truck local;
        private object camera;
        private Guid map;
        private ParkingBrake brake;
        public bool Parked => brake == ParkingBrake.ExternallyEngaged;
        public bool Restored => !Parked && map == Guid.Empty && camera is Truck saved && saved == local;

        public Controls(CrewBus bus, Truck home)
        {
            this.bus = bus;
            local = home;
            camera = home;
        }

        public bool TryTransform(Truck truck, out Vec position, out Vec eulerDegrees)
        {
            position = eulerDegrees = default;
            var transform = Live.Get(bus.FindTruck(truck), "transform");
            return Live.Alive(transform) && Live.TryPosition(Live.Get(transform, "position"), out position) &&
                Live.TryPosition(Live.Get(transform, "eulerAngles"), out eulerDegrees);
        }

        public object CaptureCamera() => camera;
        public void FollowTruck(Truck occupied) => camera = occupied;
        public void FollowWalker(CameraTarget target) => camera = target;
        public void RestoreCamera(object saved) => camera = saved;
        public Guid PushOrbitMap() => map == Guid.Empty ? (map = Guid.NewGuid()) : Guid.Empty;
        public void PopMap(Guid token)
        {
            if (map != token) throw new InvalidOperationException("Wrong Duo map");
            map = Guid.Empty;
        }
        private void CheckHome(Truck truck)
        {
            if (truck != local) throw new InvalidOperationException("Wrong Duo home truck");
        }
        public ParkingBrake ReadBrake(Truck home) { CheckHome(home); return brake; }
        public void Park(Truck home) { CheckHome(home); brake = ParkingBrake.ExternallyEngaged; }
        public void RestoreBrake(Truck home, ParkingBrake original) { CheckHome(home); brake = original; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ReferenceEquals(Manager.Instance, manager)) Manager.Instance = null;
        Game.Reset();
        controls = null;
        Exception failure = null;
        foreach (var item in owned)
        {
            try
            {
                if (!Live.Alive(item)) continue;
                Live.Invoke(item, "SetActive", out _, false);
                if (!Live.Invoke(Unity("Object"), "Destroy", out _, item) &&
                    !Live.Invoke(Unity("Object"), "Destroy", out _, item, 0f))
                    throw new MissingMemberException("Duo root destruction");
            }
            catch (Exception error) { failure ??= error; }
        }
        owned.Clear();
        if (failure != null) throw new InvalidOperationException("Duo cleanup failed", failure);
    }
}
