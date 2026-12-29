using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Lab;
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
internal sealed partial class FieldProof : IDisposable
{
    internal readonly SessionCost Cost=new();
    internal bool FourWalking { get; set; }
    private readonly PushTrial pushTrial=new();
    internal string PushDirectory { get; set; }
    internal FieldLoadout Loadout { get; set; }
    internal FieldRoster Roster;
    internal GripBindingsTrial GripBindings;
    private readonly bool host, controls;
    private bool scripted;
    internal string Motion { get; private set; }
    internal bool CharacterShot(string request,string stage) => controls &&
        Session?.GetValue(Melon<CrewMod>.Instance) is GameSession session &&
        CharacterTrial.Shot(request,session,stage);
    private readonly string run;
    private readonly StockTrace trace;
    private readonly Rigging rigging = new();
    private readonly List<IDisposable> records = new();
    private readonly Dictionary<string, bool> results = new();
    private ICrew observed;
    private uint? anchorItem;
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

    internal FieldProof(string run, bool host, Action<string> log, Func<bool> foreground, Func<bool> companion, StockTrace trace, bool controls = false)
    {
        this.trace = trace;
        this.controls = controls;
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
        public object stock { get; set; }
        public object cable { get; set; }
        public object operation { get; set; }
    }

    private sealed class Person
    {
        public int owner { get; init; }
        public bool seated { get; init; }
        public bool crouched { get; init; }
        public float stance { get; init; }
        public bool carrying { get; init; }
        public object gear { get; set; }
        public float x { get; init; }
        public float y { get; init; }
        public float z { get; init; }
        public bool mesh { get; set; }
        public bool hiddenInSeat { get; set; }
        public Wear? coating { get; set; }
        public bool visible { get; set; }
        public bool outsideFrame { get; set; }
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
        public long messagesSent { get; set; } = -1;
        public long bytesSent { get; set; } = -1;
        public int batchesSent { get; set; }
        public int groupedReceived { get; set; }
        public bool motor { get; set; }
        public string inputMap { get; set; } = "";
        public string nativeTopMap { get; set; } = "";
        public bool? orbitMapActive { get; set; }
        public bool paused { get; set; } = true;
        public bool relaying { get; set; }
        public bool peerWindow { get; set; }
        public string underlyingMap { get; set; } = "";
        public List<string> maps { get; } = new();
        public bool drivingMapActive { get; set; }
        public bool toolsActive { get; set; }
        public List<Car> cars { get; } = new(2);
        public List<Person> people { get; } = new(2);
        public int trucks { get; set; }
        public int actors { get; set; }
        public bool hud { get; set; }
        public bool expiredWinchNotice { get; set; }
        public float yaw { get; set; }
        public object hook { get; set; }
        public object offer { get; set; }
        public object motion { get; set; }
        public object character { get; set; }
        public object hands { get; set; }
        public object traversal { get; set; }
        public object picker { get; set; }
        public object rings { get; set; }
        public object exitProbe { get; set; }
        public object vehicleAction { get; set; }
        public object effects { get; set; }
        public object brace { get; set; }
        public object shove { get; set; }
        public object pairedShove { get; set; }
        public object cabin { get; set; }
        public object trail { get; set; }
        public object capacity { get; set; }
        public object brake { get; set; }
        public object roof { get; set; }
        public object sprayLane { get; set; }
        public object bed { get; set; }
        public object grip { get; set; }
        public object riderPose { get; set; }
        public object riderLoad { get; set; }
        public object bankLoad { get; set; }
        public object impact { get; set; }
        public object joints { get; set; }
        public object exposure { get; set; }
        public object partnerExposure { get; set; }
        public object terrainPhoto { get; set; }
        public object swim { get; set; }
        public object swimmer { get; set; }
        public object partnerSwimmer { get; set; }
        public object navigation { get; set; }
        public object radio { get; set; }
        public object wheelScreens { get; set; }
        public object ignition { get; set; }
        public object lamp { get; set; }
        public object partnerLamp { get; set; }
        public object view { get; set; }
        public object rig { get; set; }
        public object tools { get; set; }
        public object inventory { get; set; }
        public object kit { get; set; }
        public int expected { get; set; }
        public bool? selectable { get; set; }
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
            if (trace != null) anchorItem = FieldSurvey.AnchorItem();
            return JsonSerializer.Serialize(new
            {
                run, host, pid = Environment.ProcessId, atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                tick = runner.Tick.Raw, driver = trace == null ? FieldSurvey.Driver(player) : trace.Survey(player)
            });
        }
        return null;
    }

    public string Sample(bool focused, bool verify,bool tracking)
    {
        scripted = verify;
        Motion = null;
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
        if (TerrainPhotos!=null && controls && scripted && s.both && s.crew && !s.paused &&
            s.expected==2 && s.state==nameof(StateGame)) s.terrainPhoto=ObserveTerrainPhoto(s,tracking);
        // Restrict the optional four-walker measurement to active, dressed
        // bodies on every peer. The ordinary drive still measures the whole trip.
        if (controls && scripted) Cost.Sample(s.crew && !s.paused && (!FourWalking ||
            s.expected==4 && s.mode=="Walking" && s.state=="StateGame" && s.people.Count==4 &&
            s.people.TrueForAll(p=>!p.seated && p.mesh && p.coating.HasValue)),
            s.expected,s.messagesSent,s.bytesSent,s.batchesSent);
        if (controls)
            Motion = JsonSerializer.Serialize(new {s.run,s.pid,s.me,s.atMs,s.tick,s.state,s.mode,s.crew,s.both,s.paused,
                s.motion,s.people,s.character,s.roof,s.swim,s.bed,s.grip,s.riderPose,s.riderLoad,s.impact,s.joints,
                s.exposure,s.partnerExposure,s.terrainPhoto});
        if (trace!=null && GripBindings!=null && (s.crew || s.state==nameof(StateFeedbackMenu)))
            GripBindings.Observe(trace,s.mode,s.grip,s.state,s.paused,s.atMs);
        if (trace != null && s.crew)
        {
            trace.Record("field", s);
            trace.Flush();
        }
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
            var car = new Car
            {
                owner = owner, id = obj.Id.Raw, local = obj.HasInputAuthority, kinematic = body.isKinematic,
                x = p.x, y = p.y, z = p.z, speed = v, throttle = input.Throttle, steering = input.Steering
            };
            if (trace != null)
            {
                if (car.local)
                {
                    trace.Frame(runner, player);
                    s.inventory = FieldSurvey.AnchorCounts(player, anchorItem);
                    if (s.state == nameof(StateSelectTool)) s.selectable = StockExercise.ToolButton(player, owner) != null;
                }
                var winch = Live.VehicleWinch(player.vehicleBase) as VehicleWinchSystem;
                car.stock = new
                {
                    facing = FieldSurvey.At(body.transform.forward), right = FieldSurvey.At(body.transform.right),
                    cable = FieldSurvey.Cable(winch), brake = input.Brake,
                    pull = input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.AttachAndPullWinch),
                    extend = input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ExtendWinch),
                    release = input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ReleaseWinch),
                    portable = FieldSurvey.Portable(authority),
                    tow = controls && (Roster?.Count ?? 2)==2 ? TowTrial.Sample(winch, players) : null
                };
            }
            s.cars.Add(car);
        }

        var mine = s.cars.Find(c => c.local);
        s.expected=Roster?.Count ?? 2;
        var other = s.cars.Find(c => !c.local && (host || s.expected==2 || c.owner==Roster.Capacity));
        bool toolUi = trace != null && (s.state is nameof(StateSelectTool) or nameof(StatePortableWinchAnchorPositioning) ||
            controls && s.state is "StateCarRepair" or "StatePortableJack" or "StatePortablePlank" or
                "StateCampTool" or "StateCloudClearingBellTool" or "StateMeteoriteCompassTool");
        bool selecting = controls && s.state is nameof(StateCarWinchPointSelection) or nameof(StateWorldWinchPointSelection);
        bool music = controls && s.state == nameof(StateMusicMenu) && RadioTrial.Current?.InMenu == true;
        bool wheelScreen = controls && RadioTrial.Current?.ExpectedScreen(s.state) == true;
        s.inField = mine != null && (s.state == nameof(StateGame) || toolUi || selecting || music || wheelScreen) && s.area.Length > 0 && s.scene.Length > 0;
        s.both = s.inField && s.cars.Count == s.expected && other != null && mine.id != other.id;
        if (s.both && s.expected>2)
        {
            var ids=new HashSet<uint>();
            for (int i=0; i<s.expected; i++)
            {
                var car=s.cars.Find(c=>c.owner==Roster.Index(i)+1);
                if (car==null || !ids.Add(car.id) || car.local!=(i==Roster.Position))
                {
                    s.both=false;
                    break;
                }
            }
        }
        try { ObserveMod(s, runner, mine, other); }
        catch (Exception e) { Report("mod", e); }
    }

    private void ObserveMod(Snapshot s, NetworkRunner runner, Car mine, Car other)
    {
        var mod = Melon<CrewMod>.Instance;
        if (mod == null || !mod.Registered || Session?.GetValue(mod) is not GameSession active
            || active.Solo || !Live.Same(active.Runner, runner)) return;
        active.SetLocalWindows(foreground, companion);
        active.Scripted = scripted && !ViewTrial.WatchingCursor;
        s.samples = active.Samples;
        if (active.Network is { } link)
        {
            if (Live.Get(link, "MessagesSent") is long messages) s.messagesSent = messages;
            if (Live.Get(link, "PayloadBytesSent") is long bytes) s.bytesSent = bytes;
            if (Live.Get(link, "FramesSent") is int sent) s.batchesSent = sent;
            if (Live.Get(link, "GroupedReceived") is int received) s.groupedReceived = received;
        }
        s.motor = active.MotorBound;
        s.inputMap = Asset(active.InputMap?.Invoke());
        s.paused = active.Paused;
        s.relaying = foreground != null && Live.Get(active, "relaying") is true;
        if (scripted && foreground != null && s.focus && !s.paused)
        {
            // InputMap was sampled before seat transitions. Read the native
            // stack independently now, without replacing that earlier label.
            try
            {
                var maps = GameInput.GetActiveMaps();
                if (maps != null && maps.Length > 0) s.nativeTopMap = Asset(maps[0].ToString());
                s.orbitMapActive = GameInput.IsMapActive(GameInput.Map.UIWithCameraZoomAndOrbit);
            }
            catch (Exception e) { Report("foreground maps", e); }
        }
        if (foreground != null && s.paused)
        {
            // The visible "No focus" label masks Unity's top map. Preserve the
            // underlying reason a background driver may not accept a stroke.
            s.peerWindow = companion?.Invoke() == true;
            s.toolsActive = Live.Get(Live.Get(active, "hooks"), "PortableUiActive") is true;
            if (Live.Get(active, "active") is Delegate read && read.Target != null)
            {
                bool orbit = Live.Get(Live.Get(active, "seats"), "SuppressDriving") is true;
                s.underlyingMap = Asset(Live.Call(read.Target, "CurrentMap", orbit) as string);
                object maps = Live.Call(typeof(GameInput), "GetActiveMaps");
                int length = Convert.ToInt32(Live.Get(maps, "Length"));
                for (int i = 0; i < Math.Min(12, length); i++)
                {
                    object mode = maps is Array a ? a.GetValue(i) :
                        Live.Call(maps, "get_Item", i) ?? Live.Call(maps, "get_Item", (long)i);
                    s.maps.Add(Asset(mode?.ToString()));
                }
                var type = Live.TypeOf("Il2Cpp.GameInput+Map");
                if (type?.IsEnum == true && Enum.TryParse(type, "Driving", out object driving))
                    s.drivingMapActive = Live.Call(typeof(GameInput), "IsMapActive", driving) is true;
            }
        }
        var crew = active.Host;
        if (crew?.Complete != true || crew.Bus.Current.Me != s.me || crew.Bus.Current.IsHost != s.server
            || Self?.GetValue(active) is not CrewState state || state.Player != s.me || mine?.id != state.Home.NetworkId) return;
        s.mode = state.Mode.ToString();
        s.current = state.Current.NetworkId;
        var network = crew.Module<NetworkModule>();
        // HasHost alone is always true on a server. Check the exact other player's two-way handshake.
        s.crew = s.both && network?.HasHost == true && Paired?.Invoke(network, new object[] { other.owner }) is true;
        if (s.crew && s.expected>2 && host)
            foreach (var car in s.cars)
                if (!car.local && Paired?.Invoke(network, new object[] { car.owner }) is not true) s.crew=false;
        s.hud = Live.Get(Live.Get(mod, "overlay"), "priorFont") is int font && font > 0;
        if (!s.both || crew.Module<WalkerModule>() is not WalkerModule walkers) return;
        if (controls && scripted && s.crew && Loadout!=null)
            s.kit=Loadout.Sample(players,runnerId,s.mode=="Driving" && s.state=="StateGame");
        if (trace != null && s.crew)
        {
            ObserveRig(s, active, crew);
            // A late reconciliation after key-up must not tell the operator
            // their successful winch command expired. Store no HUD text.
            if (Live.Get(active, "notice") is string hint && hint.StartsWith("Winch command expired", StringComparison.Ordinal))
                foreach (var line in active.Lines())
                    if (line == hint) { s.expiredWinchNotice = true; break; }
        }
        if (s.crew)
        {
            s.trail = ChallengeTrial.Sample(active);
            s.capacity = CabinCapacityTrial.Sample(active);
            s.brake = PassengerBrakeTrial.Sample(active);
        }
        if (controls && s.crew)
        {
            var player = players.Find(p => p?.Object != null && p.Object.IsValid && p.Object.HasInputAuthority &&
                p.Object.Id.Raw == state.Home.NetworkId);
            s.view = ViewTrial.Sample(player);
            s.exitProbe = ExitTrial.Sample(active, player);
            s.vehicleAction = VehicleActionTrial.Sample(active, player);
            s.effects = FootstepTrial.Sample(active);
            s.brace = FootstepTrial.Brace(active,state.Player);
            s.shove = pushTrial.Sample(active);
            if (PushDirectory!=null) s.pairedShove=PairedShoveTrial.Sample(active);
            s.cabin = active.CabinReadback();
            s.roof = RoofTrial.Sample(active,player);
            if (SprayLane.Current!=null && !s.paused && s.expected==2)
                s.sprayLane=SprayLane.Current.Read(active);
            s.bed = BedTrial.Sample(active,player);
            s.grip = GripTrial.Sample(active,player);
            s.riderPose = RiderPoseTrial.Sample(active,state.Player);
            if (RiderLoadTrial.Enabled) s.riderLoad=RiderLoadTrial.Sample(active,player);
            if (BankLoadTrial.Enabled) s.bankLoad=BankLoadTrial.Sample(active,player);
            if (ImpactTrial.Enabled)
            {
                s.impact=ImpactTrial.Sample(active,player);
                if (s.impact!=null) s.joints=RagdollFrames.Sample(active,ImpactTrial.Rider);
            }
            s.swim = SwimTrial.Sample(active,player);
            s.swimmer = SwimFrames.Sample(active,state.Player);
            s.partnerSwimmer = SwimFrames.Sample(active,other.owner);
            if (ExposureTrial.Enabled)
            {
                s.exposure=ExposureTrial.Sample(active,state.Player);
                s.partnerExposure=ExposureTrial.Sample(active,other.owner);
            }
            s.picker = PickerTrial.Sample(player, active);
            s.navigation = NavigationTrial.Sample(player,active);
            s.radio = RadioTrial.Current?.Sample(active);
            s.wheelScreens = RadioTrial.Current?.Screens(active);
            s.ignition = RadioTrial.Current?.Ignition(active,players);
            s.lamp = NightTrial.Sample(active,state.Player);
            s.partnerLamp = NightTrial.Sample(active,other.owner);
            s.character = CharacterTrial.Sample(active, state.Player);
            s.rings = ViewTrial.Rings(active);
            if (active.Offered is Intent shown)
                s.offer = new
                {
                    kind = shown.Kind.ToString(), truck = shown.Truck.NetworkId, generation = shown.Truck.Generation,
                    seat = shown.Seat, socket = shown.Target.Socket, type = shown.Target.Kind.ToString(),
                    objectId = shown.Target.ObjectId, destination = shown.Target.Destination.NetworkId,
                    destinationSocket = shown.Target.DestinationSocket, destinationGeneration = shown.Target.Destination.Generation,
                    destinationLocal = FieldSurvey.At(new Vector3(shown.Target.DestinationLocal.X, shown.Target.DestinationLocal.Y, shown.Target.DestinationLocal.Z)),
                    x = shown.Target.World.X, y = shown.Target.World.Y,
                    z = shown.Target.World.Z, prompt = active.UsePrompt
                };
            s.traversal = TraverseTrial.Sample(player, active);
            if (state.Mode == Mode.Walking)
            {
                s.motion = MotionTrial.Sample(player, active);
                s.hands = HandsTrial.Sample(active, state.Player);
            }
        }
        s.trucks = (Live.Get(active, "game") as GameWorld)?.Count ?? 0;
        s.actors = (Live.Get(walkers, "actors") as System.Collections.IDictionary)?.Count ?? 0;
        var camera = Camera.main;
        if (camera != null) s.yaw = camera.transform.eulerAngles.y;
        foreach (var car in s.cars)
        {
            if (!walkers.TryGetHuman(car.owner, out var human) || human.Pieces.Length == 0) continue;
            var hip = human.Pelvis.World;
            var person = new Person { owner = car.owner, seated = human.Seated, carrying = human.Carrying,
                crouched = human.Crouched, stance = human.Crouch,
                x = hip.X, y = hip.Y, z = hip.Z };
            if (FourWalking && Live.Get(human,"Coating") is Wear layers) person.coating=layers;
            s.people.Add(person);
            if (Live.Get(Live.Get(Live.Get(walkers, "port"), "view"), "models") is not System.Collections.IDictionary models ||
                Live.Get(models[car.owner], "Bones") is not object[] pieces || pieces.Length != 55 ||
                Live.Get(models[car.owner], "Skins") is not object[] skins || skins.Length != 4 ||
                pieces[0] is not Transform piece || piece == null || !piece.gameObject.activeInHierarchy) continue;
            var render = skins[1] as Renderer;
            if (render == null) continue;
            bool seatedHidden = human.Seated;
            foreach (var item in skins)
                if (item is not Renderer layer || layer == null || layer.enabled || !layer.gameObject.activeInHierarchy)
                    seatedHidden = false;
            if (human.Seated ? !seatedHidden : !render.enabled) continue;
            person.mesh = true;
            person.hiddenInSeat = seatedHidden;
            person.visible = !seatedHidden && render.isVisible;
            if (camera != null)
            {
                // Hood and eye views can legitimately put our own hips and
                // the other truck behind the near plane. Check the actual view.
                var uv = camera.WorldToViewportPoint(piece.position);
                person.outsideFrame = float.IsFinite(uv.x) && float.IsFinite(uv.y) && float.IsFinite(uv.z) &&
                    (uv.z < camera.nearClipPlane || uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1);
            }
            person.drawnLayer = camera != null && (camera.cullingMask & (1 << piece.gameObject.layer)) != 0;
            var shade = render.sharedMaterial?.shader;
            person.supported = shade != null && shade.isSupported;
            if (controls && s.crew && active.Scripted && state.Mode == Mode.Driving && car.owner != s.me &&
                !person.seated && person.visible && !person.outsideFrame && person.drawnLayer && person.supported)
                person.gear = HandsTrial.Sample(active, car.owner);
            if (reported.Add("renderer" + car.owner))
                log($"Avatar renderer layer {piece.gameObject.layer} shader {Asset(shade?.name?.Replace('/', '-'))} supported {person.supported}");
        }
    }

    private void ObserveRig(Snapshot s, GameSession active, CrewHost crew)
    {
        if (observed == null)
        {
            observed = crew.Bus;
            if (controls) RoofTrial.Watch(observed,records);
            if (controls) GripTrial.Watch(observed,records);
            if (RiderLoadTrial.Enabled) RiderLoadTrial.Watch(observed,records);
            if (ImpactTrial.Enabled) ImpactTrial.Watch(observed,records);
            if (controls) pushTrial.Watch(observed,records);
            if (controls && PushDirectory!=null) PairedShoveTrial.Watch(observed,records,PushDirectory);
            rigging.Bind(active, observed, (id, ok, detail) =>
            {
                results[id] = ok;
                trace.Record("rig", new { id, ok, detail });
            });
            records.Add(observed.On<Pending>(_ => results["prompt"] = false));
            records.Add(observed.On<Reset>(_ => results["reset"] = false));
            records.Add(observed.On<MemberLeft>(_ => results["left"] = false));
            records.Add(observed.On<HillCrew.V1.Input>(key => trace.Record("key", new { key = key.Kind.ToString(), key.Held })));
            records.Add(observed.On<Decision>(d =>
            {
                var r = d.Request;
                var i = r.Intent;
                trace.Record("decision", new { r.Sender, r.Sequence, d.Accepted, action = i.Kind.ToString(),
                    truck = i.Truck.NetworkId, generation = i.Truck.Generation, i.Cable, i.Ref,
                    socket = i.Target.Socket, kind = i.Target.Kind.ToString(), i.Target.ObjectId, end = Where(i.Target.World),
                    destination = i.Target.Destination.NetworkId, destinationGeneration = i.Target.Destination.Generation,
                    destinationSocket = i.Target.DestinationSocket, destinationLocal = Where(i.Target.DestinationLocal) });
            }));
            records.Add(observed.On<Control>(c => trace.Record("control", c)));
            records.Add(observed.On<DriveWinch>(pulse => trace.Record("pulse", pulse)));
        }
        if (observed != crew.Bus) { results["changed"] = false; return; }
        rigging.Tick(observed.Current.NowMs);
        if (!trace.Complete) results["trace"] = false;
        s.rig = results;
        var hooks = crew.Module<HookModule>();
        var preview = Live.Get(hooks, "PortablePreview");
        s.tools = new
        {
            active = Live.Get(hooks, "PortableUiActive") is true, screen = Live.Get(preview, "Screen")?.ToString(),
            item = Live.Get(preview, "ItemId"), cursor = Live.Get(preview, "Cursor") is Vec cursor ? Where(cursor) : null,
            charges = trace.Charges, placements = trace.Placements, chargedOwner = trace.ChargedPlayer,
            chargedItem = trace.ChargedItem, placedItem = trace.PlacedItem, placedAt = trace.PlacedAt,
            ground = trace.Ground?.Report
        };
        var pickup = hooks.Pickup;
        var line = hooks.Preview;
        s.hook = new
        {
            truck = line?.Socket.Truck.NetworkId ?? pickup?.Truck.NetworkId ?? 0,
            generation = line?.Socket.Truck.Generation ?? pickup?.Truck.Generation ?? 0,
            socket = line?.Socket.Index ?? pickup?.Index ?? 0, carrying = line.HasValue,
            hand = line.HasValue ? Where(line.Value.Hand.World) : null,
            ready = line?.CanClip == true, problem = line?.Problem.ToString(),
            kind = line?.Target.Kind.ToString(), objectId = line?.Target.ObjectId,
            end = line.HasValue ? Where(line.Value.Target.World) : null
        };
        if (Live.Get(active, "cables") is not Dictionary<Truck, WinchReadback> cables ||
            Live.Get(active, "control") is not Dictionary<Truck, Control> operations) return;
        foreach (var car in s.cars)
            foreach (var (truck, cable) in cables)
            {
                if (truck.NetworkId != car.id || truck != cable.Truck || observed.FindTruck(truck) == null) continue;
                var op = operations.GetValueOrDefault(truck);
                car.operation = new { id = op.Grant, cable = op.Cable, player = op.Operator };
                car.cable = new { generation = truck.Generation, id = cable.Cable, attached = cable.Attached,
                    length = cable.LengthM, normalized = cable.NormalizedTension };
            }

        static object Where(Vec p) => new { x = p.X, y = p.Y, z = p.Z };
    }

    public void Dispose()
    {
        rigging.Dispose();
        foreach (var sub in records) sub.Dispose();
        records.Clear();
    }
}
