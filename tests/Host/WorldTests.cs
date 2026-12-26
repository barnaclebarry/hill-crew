using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private readonly record struct Ref(int RawEncoded)
    {
        public int PlayerId => RawEncoded - 1;
        public bool IsRealPlayer => RawEncoded > 0;
    }
    private readonly record struct xyz(float x, float y, float z);
    private sealed class RunnerDouble
    {
        public IntPtr Pointer => (IntPtr)321;
        public Ref LocalPlayer { get; set; } = new(1);
        public string GameMode { get; set; } = "Host";
        public bool IsRunning { get; set; } = true;
        public bool IsServer { get; set; } = true;
        public Ref[] ActivePlayers { get; set; } = Array.Empty<Ref>();
        public bool IsPlayerValid(Ref player) => ActivePlayers.Length == 0 || ActivePlayers.Contains(player);
    }
    private static class SceneCars
    {
        public static Avatar[] Visible = Array.Empty<Avatar>();
        public static Avatar[] FindObjectsOfType(Type type) => type == typeof(Avatar) ? Visible : Array.Empty<Avatar>();
    }
    private sealed class Overland
    {
        public static Overland Instance { get; set; }
        public RunnerDouble NetworkRunner { get; } = new();
        public bool IsMigratingHost { get; set; }
        public Dictionary<int, NetworkCar> SpawnedCharacters { get; } = new();
    }
    private sealed class NetworkCar
    {
        public Ref InputAuthority { get; set; }
        public bool HasInputAuthority => InputAuthority == Runner.LocalPlayer;
        public RunnerDouble Runner { get; set; }
        public bool IsValid { get; set; } = true;
        public object Id { get; set; }
        public Avatar Avatar { get; }
        public NetworkCar(RunnerDouble runner, int player, uint netId)
        {
            Runner = runner;
            Id = new { Raw = netId };
            InputAuthority = new(player);
            Avatar = new Avatar { Object = this };
        }
        public object GetComponent(Type component) => component == typeof(Avatar) ? Avatar : null;
    }
    private sealed class Avatar
    {
        public NetworkCar Object { get; set; }
        public object vehicleBase { get; set; } = new { transform = new { position = new xyz(3, 4, 5) } };
        public object rigidbody { get; set; } = new { linearVelocity = new xyz(0, 3, 4) };
    }

    static partial void GameTests()
    {
        var scanner = new GameWorld(typeof(Overland), typeof(Avatar), null, null);
        Check(!scanner.TryWorld(out _), "no session, no controls");
        var map = Overland.Instance = new();
        var runner = map.NetworkRunner;
        Check(scanner.TryWorld(out var world) && world.Me == 1 && world.Host && !world.Solo &&
              GameWorld.Id(new { PlayerId = 0 }) == 1 && GameWorld.Id(new Ref(-1)) == 0, "Fusion player zero maps to a positive crew ID");
        Check(!scanner.Refresh(world, 0), "delay play until a real local truck exists");
        var us = map.SpawnedCharacters[1] = new NetworkCar(runner, 1, 101);
        var other = map.SpawnedCharacters[2] = new NetworkCar(runner, 2, 102);
        var stray = map.SpawnedCharacters[3] = new NetworkCar(runner, 3, 103) { IsValid = false };
        var key = new Truck(101, 101);
        Check(scanner.Refresh(world, 500) && scanner.Count == 2 && scanner.LocalTruck == key &&
            scanner.LocalPlayer == us.Avatar, "live input authority identifies one local truck and ignores despawned replicas");
        using var bus = new CrewBus(new(1, 1, true, 500, .025f));
        var views = new List<TruckView>();
        bus.On<TruckView>(views.Add);
        scanner.Publish(bus);
        Check(views.Count == 2 && views.Single(s => s.Driver == 1) == new TruckView(key, 1, new(3, 4, 5), 5)
            && bus.FindTruck(key) == us.Avatar.vehicleBase, "component discovery, world transform and measured velocity");
        var guest = new GameWorld(typeof(Overland), typeof(Avatar), typeof(SceneCars), null);
        runner.ActivePlayers = new Ref[] { new(1), new(2) };
        runner.IsServer = false;
        runner.GameMode = "Client";
        map.SpawnedCharacters.Remove(2);
        map.SpawnedCharacters.Remove(3);
        SceneCars.Visible = new[] { other.Avatar, new NetworkCar(runner, 4, 104).Avatar };
        Check(guest.TryWorld(out var client) && guest.Refresh(client, 0) && guest.Count == 2,
            "client finds missing active truck even when the character table has only one matching record");
        runner.ActivePlayers = new Ref[] { new(1) };
        Check(guest.Refresh(client, 550) && guest.Count == 1, "departed driver is not rediscovered from the scene");
        runner.ActivePlayers = Array.Empty<Ref>();
        runner.IsServer = true;
        runner.GameMode = "Host";
        SceneCars.Visible = Array.Empty<Avatar>();
        map.SpawnedCharacters[2] = other;
        map.SpawnedCharacters[3] = stray;
        other.IsValid = false;
        views.Clear();
        scanner.Publish(bus);
        Check(views.Count == 1 && bus.FindTruck(new(102, 102)) == null, "despawned truck is unavailable before rescan");
        us.Avatar.rigidbody = null;
        Check(scanner.Refresh(world, 1000), "missing rigidbody can remain visible");
        views.Clear();
        scanner.Publish(bus);
        Check(views.Single().SpeedMps > 100, "unknown speed never appears parked");
        us.Avatar.vehicleBase = new { transform = new { position = new xyz(0, 0, 0) } };
        Check(!scanner.Refresh(world, 1500) && scanner.Replaced, "reused network ID with different vehicle forces a reset");
        map.IsMigratingHost = true;
        Check(!scanner.TryWorld(out _), "migration suspends all gameplay");
        map.IsMigratingHost = false;
        runner.GameMode = "Single";
        runner.IsServer = false;
        Check(scanner.TryWorld(out var solo) && solo.Solo && solo.Host && !solo.Matches(world), "local authority in solo with separate session");
        runner.IsRunning = false;
        Check(!scanner.TryWorld(out _), "closed runner releases session");
        Overland.Instance = null;
        RuntimeChecks();
    }

    static partial void RuntimeChecks();
}
