using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppFusion;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HillCrew.Local;

/// <summary>Passive main-thread sample. Observe the game even when Hill Crew is not connected yet.</summary>
internal sealed class FieldProof
{
    private readonly bool host;
    private readonly string run;
    private readonly Action<string> log;
    private readonly HashSet<string> reported = new();
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    private static readonly FieldInfo Session = typeof(CrewMod).GetField("session", Private);
    private static readonly FieldInfo Self = typeof(GameSession).GetField("self", Private);
    private static readonly MethodInfo Paired = typeof(NetworkModule).GetMethod("Paired", Private);
    private readonly List<FusionPlayer> players = new();
    private IntPtr runnerId;
    private long rescanAt;

    private readonly Func<bool> foreground, companion;
    private bool played;
    public bool ReturnedToMenu { get; private set; }

    internal FieldProof(string run, bool host, Action<string> log, Func<bool> foreground, Func<bool> companion)
    {
        this.run = run;
        this.foreground = foreground;
        this.host = host;
        this.log = log;
        this.companion = companion;
    }

    public bool InField { get; private set; }
    public bool Both { get; private set; }
    public bool CanJoin { get; private set; }

    private sealed class Car
    {
        public int owner { get; init; }
        public uint id { get; init; }
        public bool local { get; init; }
        public bool kinematic { get; init; }
        public float x { get; init; }
        public float y { get; init; }
        public float z { get; init; }
        public float speed { get; init; }
        public float throttle { get; init; }
        public float steering { get; init; }
    }

    private sealed class Person
    {
        public int owner { get; init; }
        public bool seated { get; init; }
        public bool carrying { get; init; }
        public float x { get; init; }
        public float y { get; init; }
        public float z { get; init; }
        public bool mesh { get; set; }
        public bool visible { get; set; }
        public bool drawnLayer { get; set; }
        public bool supported { get; set; }
    }

    private sealed class Snapshot
    {
        public string run { get; init; }
        public int pid { get; } = Environment.ProcessId;
        public long atMs { get; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public bool host { get; init; }
        public bool server { get; set; }
        public bool running { get; set; }
        public string gameMode { get; set; } = "";
        public bool focus { get; set; }
        public string area { get; set; } = "";
        public string scene { get; set; } = "";
        public string state { get; set; } = "";
        public int tick { get; set; }
        public int me { get; set; }
        public bool spawned { get; set; }
        public bool inField { get; set; }
        public bool both { get; set; }
        public bool crew { get; set; }
        public string mode { get; set; } = "";
        public uint current { get; set; }
        public int samples { get; set; }
        public bool motor { get; set; }
        public string inputMap { get; set; } = "";
        public bool paused { get; set; } = true;
        public List<Car> cars { get; } = new(2);
        public List<Person> people { get; } = new(2);
        public int trucks { get; set; }
        public int actors { get; set; }
        public bool hud { get; set; }
        public float yaw { get; set; }
    }

    // Only game asset and state identifiers. Do not log scene paths, session metadata or player labels.
    internal static string Asset(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 96) return "";
        foreach (var c in value)
            if (!char.IsLetterOrDigit(c) && c is not ('_' or '-' or ' ' or '.' or '(' or ')')) return "";
        return value;
    }

    private void Report(string stage, Exception e)
    {
        var issue = $"{stage} {e.GetBaseException().GetType().Name}";
        if (reported.Add(issue)) log?.Invoke("Field observation unavailable: " + issue);
    }

    public string Survey()
    {
        var runner = OverlandNetworkRunner.Instance?.NetworkRunner;
        if (!Both || runner == null || runner.Pointer != runnerId || runner.IsResimulation) return null;
        foreach (var player in players)
        {
            var obj = player?.Object;
            if (obj == null || !obj.IsValid || obj.Runner?.Pointer != runnerId ||
                !obj.HasInputAuthority || obj.InputAuthority.RawEncoded != runner.LocalPlayer.RawEncoded) continue;
            return JsonSerializer.Serialize(new
            {
                run, host, pid = Environment.ProcessId, atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                tick = runner.Tick.Raw, driver = FieldSurvey.Driver(player)
            });
        }
        return null;
    }

    public string Sample(bool focused, bool verify)
    {
        var s = new Snapshot { run = run, host = host, focus = focused };
        try { Observe(s); }
        catch (Exception e)
        {
            s.inField = s.both = s.crew = false;
            players.Clear();
            rescanAt = 0;
            Report("game", e);
        }
        CanJoin = host && s.running && s.server && s.gameMode == "Host" && s.me > 0 && s.spawned &&
            s.area == "R1A1_Valley" && (s.state == "StateLobbyMenu" || s.inField);
        if (verify && s.both && !s.crew && Environment.TickCount64 >= inspectAt)
        {
            inspectAt = Environment.TickCount64 + 5000;
            try { Inspect(); } catch (Exception e) { Report("peers", e); }
        }
        played |= s.inField;
        ReturnedToMenu = played && s.state == nameof(StateMainMenu);
        InField = s.inField;
        Both = s.both;
        return JsonSerializer.Serialize(s);
    }

    private long inspectAt;

    // Diagnostics for supervised two-player checks. Never record payloads or account identifiers.
    private void Inspect()
    {
        if (Session?.GetValue(Melon<CrewMod>.Instance) is not GameSession active) return;
        var overlay = Live.Get(Melon<CrewMod>.Instance, "overlay");
        var font = Live.Get(overlay, "priorFont");
        if (reported.Add("overlay" + font)) log($"HUD font {font} content {active.Lines().Count}");
        var bus = active.Network;
        var mod = active.Host?.Module<NetworkModule>();
        var api = Live.Get(bus, "api");
        string peers = "";
        if (Live.Get(bus, "players") is System.Collections.IDictionary table)
            foreach (int id in table.Keys) peers += " " + id;
        string links = "";
        if (Live.Get(mod, "links") is System.Collections.IDictionary channels)
            foreach (int id in channels.Keys)
            {
                var link = channels[id];
                links += $" {id}(sent={Live.Get(link,"Out")} received={Live.Get(link,"In")} ready={Live.Get(link,"Ready")})";
            }
        string roster = "";
        var list = Live.Get(active.Runner, "ActivePlayers");
        foreach (var p in Live.Elements(list, 8))
        {
            var id = Live.Get(p,"PlayerId");
            roster += $" {Live.Get(p,"RawEncoded")}/{id}/{Live.Call(api, "PlayerHas",id,"HillCrew.v1")}";
        }
        log($"crew host {Live.Get(bus,"leader")} local {Live.Get(bus,"local")} hostChannel {Live.Call(api,"HostHas","HillCrew.v1")}" +
            $" roster {list?.GetType().Name}[{roster}] peers [{peers}] links [{links}]" +
            $" incoming {Live.Get(bus,"Received")}/{Live.Get(bus,"Accepted")} from {Live.Get(bus,"LastSource")} same {Live.Get(bus,"LastSameRunner")}");
    }

    private void Observe(Snapshot s)
    {
        // The player may keep Unity focus when running in background. Use the actual foreground window.
        s.scene = Asset(SceneManager.GetActiveScene().name);
        if (!HybridSingleton<GameStateManager>.Initialised()) return;
        var top = HybridSingleton<GameStateManager>.Instance?.PeekState();
        s.state = Asset(top?.GetIl2CppType()?.Name);
        var world = OverlandNetworkRunner.Instance;
        var runner = world?.NetworkRunner;
        if (runner == null || !runner.IsRunning || runner.IsShutdown || world.IsMigratingHost)
        {
            players.Clear();
            runnerId = IntPtr.Zero;
            return;
        }
        s.running = true;
        s.gameMode = runner.GameMode.ToString();
        s.server = runner.IsServer;
        s.tick = runner.Tick.Raw;
        s.me = runner.LocalPlayer.RawEncoded;
        s.area = Asset(world.GameSetupContext?.AreaInfo?.name);
        s.spawned = OverlandNetworkRunner.IsLocalPlayerSpawned;
        if (s.me <= 0 || !s.spawned || runner.IsSinglePlayer || runner.GameMode != (host ? GameMode.Host : GameMode.Client)
            || s.server != host || StateLobbyMenu.IsInLobby || StateMapScreen.IsOpen) return;

        // A client may have an incomplete SpawnedCharacters table. Discover the actual FusionPlayer components
        // at most once a second. Revalidate the network object and authority on every read.
        long now = Environment.TickCount64;
        if (runnerId != runner.Pointer || now >= rescanAt)
        {
            runnerId = runner.Pointer;
            rescanAt = now + 1000;
            players.Clear();
            foreach (var player in UnityEngine.Object.FindObjectsOfType<FusionPlayer>()) players.Add(player);
        }
        foreach (var player in players)
        {
            if (player == null || !player.isActiveAndEnabled || player.vehicleBase == null) continue;
            var obj = player.Object;
            if (obj == null || !obj.IsValid || obj.Runner?.Pointer != runnerId || obj.Id.Raw == 0) continue;
            var authority = obj.InputAuthority;
            if (!authority.IsRealPlayer || !runner.IsPlayerValid(authority)) continue;
            int owner = authority.RawEncoded;
            if (owner <= 0 || obj.HasInputAuthority != (owner == s.me)) continue;
            var body = player.rigidbody ?? player.vehicleBase.cachedRigidbody;
            if (body == null || !body.gameObject.activeInHierarchy) continue;
            var p = body.position;
            var v = body.linearVelocity.magnitude;
            var input = player.lastConfirmedInput;
            if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z) || !float.IsFinite(v)
                || !float.IsFinite(input.Throttle) || !float.IsFinite(input.Steering)) continue;
            s.cars.Add(new Car
            {
                owner = owner, id = obj.Id.Raw, local = obj.HasInputAuthority, kinematic = body.isKinematic,
                x = p.x, y = p.y, z = p.z, speed = v, throttle = input.Throttle, steering = input.Steering
            });
        }

        var mine = s.cars.Find(c => c.local);
        var other = s.cars.Find(c => !c.local);
        s.inField = mine != null && s.state == nameof(StateGame) && s.area.Length > 0 && s.scene.Length > 0;
        s.both = s.inField && s.cars.Count == 2 && other != null && mine.id != other.id;
        try { ObserveMod(s, runner, mine, other); }
        catch (Exception e) { Report("mod", e); }
    }

    private void ObserveMod(Snapshot s, NetworkRunner runner, Car mine, Car other)
    {
        var mod = Melon<CrewMod>.Instance;
        if (mod == null || !mod.Registered || Session?.GetValue(mod) is not GameSession active
            || active.Solo || !Live.Same(active.Runner, runner)) return;
        active.SetLocalWindows(foreground, companion);
        s.samples = active.Samples;
        s.motor = active.MotorBound;
        s.inputMap = Asset(active.InputMap?.Invoke());
        s.paused = active.Paused;
        var crew = active.Host;
        if (crew?.Complete != true || crew.Bus.Current.Me != s.me || crew.Bus.Current.IsHost != s.server
            || Self?.GetValue(active) is not CrewState state || state.Player != s.me || mine?.id != state.Home.NetworkId) return;
        s.mode = state.Mode.ToString();
        s.current = state.Current.NetworkId;
        var network = crew.Module<NetworkModule>();
        // HasHost alone is always true on a server. Check the exact other player's two-way handshake.
        s.crew = s.both && network?.HasHost == true && Paired?.Invoke(network, new object[] { other.owner }) is true;
        s.hud = Live.Get(Live.Get(mod, "overlay"), "priorFont") is int font && font > 0;
        if (!s.both || crew.Module<WalkerModule>() is not WalkerModule walkers) return;
        s.trucks = (Live.Get(active, "game") as GameWorld)?.Count ?? 0;
        s.actors = (Live.Get(walkers, "actors") as System.Collections.IDictionary)?.Count ?? 0;
        var camera = Camera.main;
        if (camera != null) s.yaw = camera.transform.eulerAngles.y;
        foreach (var car in s.cars)
        {
            if (!walkers.TryGetHuman(car.owner, out var human) || human.Pieces.Length == 0) continue;
            var hip = human.Pieces[0].Center;
            var person = new Person { owner = car.owner, seated = human.Seated, carrying = human.Carrying,
                x = hip.X, y = hip.Y, z = hip.Z };
            s.people.Add(person);
            if (Live.Get(Live.Get(Live.Get(walkers, "port"), "view"), "models") is not System.Collections.IDictionary models ||
                Live.Get(models[car.owner], "Transforms") is not object[] pieces || pieces.Length == 0 ||
                pieces[0] is not Transform piece || piece == null || !piece.gameObject.activeInHierarchy) continue;
            var render = Live.Component(piece, typeof(Renderer)) as Renderer;
            if (render == null || !render.enabled) continue;
            person.mesh = true;
            person.visible = render.isVisible;
            person.drawnLayer = camera != null && (camera.cullingMask & (1 << piece.gameObject.layer)) != 0;
            var shade = render.sharedMaterial?.shader;
            person.supported = shade != null && shade.isSupported;
            if (reported.Add("renderer" + car.owner))
                log($"Avatar renderer layer {piece.gameObject.layer} shader {Asset(shade?.name?.Replace('/', '-'))} supported {person.supported}");
        }
    }
}
