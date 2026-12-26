using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Host;

public readonly record struct World(object Runner, int Me, bool Host, bool Solo)
{
    public bool Matches(World other) => Me == other.Me && Host == other.Host && Solo == other.Solo &&
        Live.Same(Runner, other.Runner);
}

/// <summary>Reads only active player cars. Discovery is infrequent, positions and authority are checked each frame.</summary>
public sealed class GameWorld
{
    private readonly Type overland, fusion, objects, body;
    private readonly Dictionary<int, Vehicle> roster = new();
    private readonly HashSet<Truck> published = new();
    private object manager;
    private long nextScan;
    private World world;
    private bool reset;
    public Truck LocalTruck { get; private set; }
    public object LocalPlayer { get; private set; }
    public string Status { get; private set; } = "Waiting for a session";
    public int Count => roster.Count;
    public bool Replaced => reset;
    private sealed record Vehicle(Truck Truck, object Player, object VehicleBase, object Rigidbody);

    public GameWorld() : this(Live.TypeOf("Il2Cpp.OverlandNetworkRunner"), Live.TypeOf("Il2Cpp.FusionPlayer"),
        Live.TypeOf("UnityEngine.Object"), Live.TypeOf("UnityEngine.Rigidbody")) { }

    public GameWorld(Type runner, Type player, Type unity, Type rigidbody)
    {
        overland = runner;
        fusion = player;
        objects = unity;
        body = rigidbody;
    }

    public static int Id(object player)
    {
        if (Live.Get(player, "IsRealPlayer") is false) return 0;
        if (Live.Get(player, "RawEncoded") is int raw) return Math.Max(0, raw);
        return Live.Get(player, "PlayerId") is int id && id is >= 0 and < int.MaxValue ? id + 1 : 0;
    }

    private static uint Raw(object value)
    {
        object raw = Live.Get(value, "Raw") ?? value;
        return raw switch { uint n => n, int n when n > 0 => (uint)n, _ => 0 };
    }

    public bool TryWorld(out World result)
    {
        result = default;
        if (overland == null || fusion == null) { Status = "Game projections unavailable"; return false; }
        manager = Live.Get(overland, "Instance");
        var runner = Live.Get(manager, "NetworkRunner");
        if (!Live.Alive(runner) || Live.Get(runner, "IsRunning") is not true)
        { Status = "Waiting for a running session"; return false; }
        if (Live.Get(manager, "IsMigratingHost") is true || Live.Get(overland, "IsMigratingHost") is true ||
            Live.Get(runner, "IsShutdown") is true) { Status = "Session changing"; return false; }
        int me = Id(Live.Get(runner, "LocalPlayer") ?? Live.Get(overland, "LocalPlayerRef"));
        if (me == 0) { Status = "Waiting for local player"; return false; }
        bool single = Live.Get(runner, "GameMode")?.ToString() == "Single" || Live.Get(runner, "IsSinglePlayer") is true;
        result = new(runner, me, single || Live.Get(runner, "IsServer") is true, single);
        return true;
    }

    public void Reset()
    {
        world = default;
        reset = false;
        nextScan = 0;
        roster.Clear();
        published.Clear();
        LocalTruck = default;
        LocalPlayer = null;
    }

    // The network object ID is shared, unlike Unity's GetInstanceID. The optional spawn tick
    // protects against reused IDs, and a local replacement invalidates the entire old session.
    private bool Describe(object player, out int driver, out Vehicle value)
    {
        driver = 0;
        value = null;
        if (!Live.Alive(player) || Live.Get(player, "isActiveAndEnabled") is false) return false;
        var obj = Live.Get(player, "Object");
        if (!Live.Alive(obj) || Live.Get(obj, "IsValid") is false) return false;
        var runner = Live.Get(obj, "Runner");
        if (runner != null && !Live.Same(runner, world.Runner)) return false;
        var owner = Live.Get(obj, "InputAuthority");
        if (!world.Solo && Live.Call(world.Runner, "IsPlayerValid", owner) is false) return false;
        driver = Id(owner);
        if (driver <= 0 || (driver == world.Me && Live.Get(obj, "HasInputAuthority") is false)) return false;
        var id = Raw(Live.Get(obj, "Id"));
        if (id == 0) return false;
        var generation = Raw(Live.Get(obj, "SpawnTick"));
        var truck = new Truck(id, generation == 0 ? id : generation);
        var vehicle = Live.Get(player, "vehicleBase");
        if (!Live.Alive(vehicle)) return false;
        var rb = Live.Get(player, "rigidbody") ?? Live.Get(vehicle, "cachedRigidbody") ??
            Live.Get(vehicle, "rigidbody") ?? Live.Component(vehicle, body);
        value = new Vehicle(truck, player, vehicle, rb);
        return true;
    }

    private void Scan()
    {
        var found = new Dictionary<int, Vehicle>();
        void Include(object candidate)
        {
            if (candidate == null) return;
            var fp = Live.Project(candidate, fusion) ?? Live.Component(candidate, fusion);
            if (!Describe(fp, out var driver, out var vehicle)) return;
            // Prefer the character table over other scene objects during a vehicle swap.
            found.TryAdd(driver, vehicle);
        }
        var spawned = Live.Get(manager, "SpawnedCharacters") ?? Live.Get(overland, "SpawnedCharacters");
        var values = Live.Get(spawned, "Values");
        foreach (var entry in Live.Elements(values ?? spawned, 128))
            Include(values != null ? entry : Live.Get(entry, "Value") ?? entry);
        Include(Live.Get(manager, "LocalPlayerNetworkObject") ?? Live.Get(overland, "LocalPlayerNetworkObject"));
        var count = Live.Get(spawned, "Count") as int?;
        // A client may have a complete-looking SpawnedCharacters table containing just
        // itself. Reconcile it against Fusion before trusting its count. Recheck every
        // component's runner and input authority, and prefer existing character entries.
        bool incomplete = !world.Solo && (!count.HasValue || found.Count < count ||
            Live.Elements(Live.Get(world.Runner, "ActivePlayers"), 64)
                .Select(Id).Any(id => id > 0 && !found.ContainsKey(id)));
        if (!found.ContainsKey(world.Me) || incomplete)
        {
            var type = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", fusion) ?? fusion;
            foreach (var item in Live.Elements(Live.Call(objects, "FindObjectsOfType", type), 128)) Include(item);
        }
        foreach (var (player, old) in roster)
        {
            if (found.TryGetValue(player, out var next) &&
                (old.Truck != next.Truck || !Live.Same(old.VehicleBase, next.VehicleBase))) reset = true;
        }
        roster.Clear();
        foreach (var entry in found) roster.Add(entry.Key, entry.Value);
    }

    private bool Valid(int driver, Vehicle vehicle)
    {
        if (!Live.Alive(vehicle.Player) || !Live.Alive(vehicle.VehicleBase)) return false;
        var obj = Live.Get(vehicle.Player, "Object");
        return Live.Alive(obj) && Live.Get(obj, "IsValid") is not false &&
            Raw(Live.Get(obj, "Id")) == vehicle.Truck.NetworkId && Id(Live.Get(obj, "InputAuthority")) == driver &&
            (driver != world.Me || Live.Get(obj, "HasInputAuthority") is not false) &&
            Live.Same(Live.Get(vehicle.Player, "vehicleBase"), vehicle.VehicleBase);
    }

    private static bool Sample(int driver, Vehicle vehicle, out TruckView view)
    {
        view = default;
        var t = Live.Get(vehicle.VehicleBase, "transform");
        if (!Live.TryPosition(Live.Get(t, "position"), out var pos)) return false;
        // Unknown velocity must never count as parked.
        float speed = float.MaxValue;
        if (Live.Alive(vehicle.Rigidbody) && Live.TryPosition(Live.Get(vehicle.Rigidbody, "linearVelocity") ??
            Live.Get(vehicle.Rigidbody, "velocity"), out var v))
        {
            float square = v.X*v.X + v.Y*v.Y + v.Z*v.Z;
            if (float.IsFinite(square)) speed = MathF.Sqrt(square);
        }
        view = new TruckView(vehicle.Truck, driver, pos, speed);
        return true;
    }

    public bool Refresh(World current, long now)
    {
        if (!world.Matches(current)) { Reset(); world = current; }
        if (now >= nextScan)
        {
            nextScan = now + 500;
            Scan();
        }
        if (reset) { Status = "Vehicle changed"; return false; }
        if (!roster.TryGetValue(world.Me, out var local) || !Valid(world.Me, local) || !Sample(world.Me, local, out _))
        { Status = "Waiting for local vehicle"; return false; }
        LocalPlayer = local.Player;
        LocalTruck = local.Truck;
        Status = world.Solo ? "Solo" : world.Host ? "Host" : "Guest";
        return true;
    }

    public void Publish(CrewBus bus)
    {
        var seen = new HashSet<Truck>();
        foreach (var (driver, car) in roster)
        {
            if (!Valid(driver, car) || !Sample(driver, car, out var view) || !seen.Add(car.Truck)) continue;
            bus.Track(car.Truck, car.VehicleBase);
            bus.Emit(view);
        }
        foreach (var lost in published)
            if (!seen.Contains(lost)) bus.Forget(lost);
        published.Clear();
        published.UnionWith(seen);
    }
}
