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
    private sealed record Player(Car Object, object vehicleBase, object rigidbody);
    private sealed record Manager(Runner NetworkRunner)
    {
        public static Manager Instance { get; set; }
        public Dictionary<int, Player> SpawnedCharacters { get; } = new();
    }

    private readonly List<object> owned = new();
    private readonly Manager manager;
    private readonly object driverCab;
    private readonly Truck home;
    private Controls controls;
    private bool disposed;

    public GameWorld Game { get; } = new(typeof(Manager), typeof(Player), null, null);
    public Vec Origin { get; } = new(-317, 640, 411);
    public object LocalPlayer { get; }
    public bool Parked => controls?.Parked == true;
    public bool Restored => controls?.Restored == true;
    public float Forward { get; set; }

    public DuoWorld(int me, int driver)
    {
        if (me is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(me));
        if (driver is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(driver));
        if (Manager.Instance != null) throw new InvalidOperationException("Duo course already active");
        manager = new Manager(new Runner(new Peer(me)));
        try
        {
            Create("Floor", Origin with { Y = Origin.Y - .25f }, new Vec(16, .5f, 24));
            for (int i = 1; i <= 2; ++i)
            {
                var cab = Create("Cab" + i, Origin with { X = Origin.X + (i == driver ? 0 : 3.1f), Y = Origin.Y + .5f });
                // Scripted moves change the parked transform, without physics forces.
                var car = new Car(new Peer(i), (uint)(100 + i), i == me);
                var player = new Player(car, cab, new { linearVelocity = Live.Vector(default) });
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

    public void Move(float metres)
    {
        if (disposed) throw new ObjectDisposedException(nameof(DuoWorld));
        if (!float.IsFinite(metres)) throw new ArgumentOutOfRangeException(nameof(metres));
        Place(driverCab, Origin with { Y = Origin.Y + .5f, Z = Origin.Z + metres });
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

    WalkAxes IWalkingInput.ReadAxes() => new(0, Forward, 0);
    bool IWaterProbe.TryDepth(Vec ground, out float metres)
    {
        metres = 0;
        return MathF.Abs(ground.Y - Origin.Y) < .1f;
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
