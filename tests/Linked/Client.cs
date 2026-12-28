// Each side has its own assembly context. Only serialized envelopes cross the boundary.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.Foot;
using HillCrew.Seats;
using HillCrew.Hooks;
using HillCrew.Net;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityEngine.InputSystem
{
    public partial class Keyboard { public Button backslashKey = new(); }
}

namespace Il2Cpp
{
    public static class OverlandSessionPlayers { public static PlayerRef HostPlayerRef => new(1); }
}

namespace JoofOTHFramework
{
    public static class HillNet
    {
        private static readonly Dictionary<string,Action<int,string>> handlers = new();
        internal static Action<int,string,string> Route;
        internal static bool Online = true;
        internal static int Frames;
        public static void Register<T>(string channel, Action<NetworkRunner,PlayerRef,T> handler) where T : class
        {
            handlers.Add(channel, (from, json) => handler(OverlandNetworkRunner.Instance.NetworkRunner,
                new PlayerRef(from), JsonSerializer.Deserialize<T>(json)));
        }
        // The public HillNet API keeps channels registered across client shutdowns.
        public static bool HostHas(string channel) => Online && handlers.ContainsKey(channel);
        public static bool PlayerHas(int id, string channel) => Online && id == 1 && handlers.ContainsKey(channel);
        public static void Tick() => Frames++;
        public static void SendToHost(string channel, object body) => Route(1, channel, JsonSerializer.Serialize(body));
        public static void SendTo(PlayerRef peer, string channel, object body) =>
            Route(peer.RawEncoded, channel, JsonSerializer.Serialize(body));
        public static void Receive(int sender, string channel, string body)
        {
            var runner = OverlandNetworkRunner.Instance.NetworkRunner;
            // In the live Windows build the server callback identifies the client,
            // and the addressed client receives its own PlayerRef for a server send.
            int slot = !runner.IsServer && sender == 1 ? runner.LocalPlayer.RawEncoded : sender;
            handlers[channel](slot, body);
        }
        public static int Channels => handlers.Count;
    }
}

public static partial class Client
{
    private static readonly CrewMod Mod = new();
    private static readonly Keyboard Keys = Keyboard.current;
    private static readonly OverlandNetworkRunner Game = OverlandNetworkRunner.Instance;
    private static GameSession Session => (GameSession)Live.Get(Mod, "session");
    private static int me, driver;
    private static long clock;
    private static NetworkInputData sample;
    private static CrewHost observed;
    private static uint stroke;
    private static int starts;
    private static FusionPlayer Truck(int id) => Game.SpawnedCharacters[new PlayerRef(id)].Player;
    public static void Init(int user, int truck, Action<int,string,string> route)
    {
        me = user;
        driver = truck;
        var runner = Game.NetworkRunner;
        runner.GameMode = me == 1 ? "Host" : "Client";
        runner.IsServer = me == 1;
        runner.LocalPlayer = new PlayerRef(me);
        runner.ActivePlayers = new SplitPlayerList(new PlayerRef(1), new PlayerRef(2));
        for (int i = 1; i <= 2; i++)
        {
            var car = new NetworkObject { InputAuthority = new(i), HasInputAuthority = i == me, Id = new { Raw = (uint)(100 + i) } };
            car.Player = new FusionPlayer { Object = car };
            Game.SpawnedCharacters.Add(car.InputAuthority, car);
            var vehicle = car.Player.vehicleBase;
            vehicle.transform.position = new Vector3(i == driver ? 0 : 3.1f, .5f, 0);
            vehicle.winch.CarWinchPoints[0].position = new Vector3(i == driver ? 1.1f : 4.4f, .95f, .4f);
            vehicle.winch.WorldAnchorPoints[0].Position = new Vector3(1.7f, 1.05f, 3.3f);
        }
        if (driver == 2)
        {
            var portable = new NetworkObject { Id = new { Raw = 202u } };
            MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject.Add(new PlayerRef(driver), portable);
            var anchor = Truck(driver).vehicleBase.winch.WorldAnchorPoints[0];
            anchor.IsRigidbody = true;
            anchor.Collider.Parent = portable;
            anchor.Collider.attachedRigidbody = new Rigidbody {
                isKinematic = true, position = new Vector3(anchor.Position.x, anchor.Position.y-.943f, anchor.Position.z) };
        }
        JoofOTHFramework.HillNet.Route = route;
        Mod.TimeSource = () => clock;
        Mod.OnInitializeMelon();
    }

    public static void Key(string name, bool value)
    {
        if (name == "longRangeFixture") { SetRangeFixture(value); return; }
        if (name.StartsWith("seat/")) { SetSeatFixture(name,value); return; }
        if (name == "replaceScenery")
        {
            Truck(driver).vehicleBase.winch.WorldAnchorPoints[0] = new VehicleWinchSystem.Anchor
                { Position = new Vector3(value ? 1.22f : 1.1f, .95f, 10.35f) };
            return;
        }
        if (name == "lookAtHook") { AimAtSocket(value); return; }
        if (name == "channel") { JoofOTHFramework.HillNet.Online = value; return; }
        if (name is "blur" or "blurLoading")
        {
            GameInput.Overlay = !value ? null : name == "blurLoading"
                ? new[] { GameInput.Map.GameHasNoFocus, GameInput.Map.LoadingScreen, GameInput.Map.Driving }
                : new[] { GameInput.Map.GameHasNoFocus, GameInput.Map.Driving };
            return;
        }
        if (name == "focus") { Application.isFocused = value; return; }
        if (name == "companion") { Session.SetLocalWindows(() => !value, () => value); return; }
        if (name == "replaceAnchor")
        {
            var portable = new NetworkObject { Id = new { Raw = 203u } };
            MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject[new PlayerRef(driver)] = portable;
            var anchor = Truck(driver).vehicleBase.winch.WorldAnchorPoints[0];
            anchor.IsRigidbody = true;
            anchor.Collider.Parent = portable;
            anchor.Collider.attachedRigidbody = new Rigidbody {
                isKinematic = true, position = new Vector3(anchor.Position.x, anchor.Position.y-.943f, anchor.Position.z) };
            return;
        }
        if (name == "driverLeft")
        {
            Game.NetworkRunner.ActivePlayers = new SplitPlayerList(new PlayerRef(3-driver));
            Game.SpawnedCharacters.Remove(new PlayerRef(driver));
            return;
        }
        ((Button)Live.Get(Keys, name)).isPressed = value;
    }

    public static void Step(int frame)
    {
        clock = me * 17123 + frame * 25L;
        Mod.OnUpdate();
        if (observed != Session?.Host)
        {
            observed = Session?.Host;
            stroke = 0;
            observed?.Bus.On<HillCrew.V1.Control>(c =>
            {
                if (c.Truck.NetworkId != 100 + driver) return;
                if (c.Grant != 0 && c.Grant != stroke) starts++;
                stroke = c.Grant;
            });
        }
        if (Game.SpawnedCharacters.ContainsKey(new PlayerRef(me)) && Mod.HarmonyInstance.Callback != null)
        {
            var owner = Truck(me);
            sample = Mod.HarmonyInstance.Sample(owner);
        }
        Mod.OnGUI();
    }

    public static string Read(string property)
    {
        var h = Session?.Host;
        int rider = 3-driver;
        return property switch
        {
            "mode" => h == null ? "inactive" : h.Module<SeatModule>().SuppressDriving ? GameInput.CurrentMap.ToString() : "drive",
            "hud" => string.Join(" / ", GUI.Text),
            "actor" => Live.Get(Session,"self") is HillCrew.V1.CrewState s ? s.Mode.ToString() : "missing",
            "lease" => $"{departures}/{brakeChanges}/{returns}",
            "bits" => sample.Buttons.Mask.ToString(),
            "steering" => sample.Steering > 0 ? "yes" : "no",
            "axes" => sample.Steering == .73f && sample.Throttle == .4f ? "stock" :
                sample.Steering == 0 && sample.Throttle == 0 ? "parked" : "changed",
            "stroke" => stroke.ToString(),
            "starts" => starts.ToString(),
            "rider" => h != null && h.Module<WalkerModule>().TryGetHuman(rider, out var rig) ?
                rig.Seated ? "seat" : rig.Carrying ? "hook" : "walk" : "missing",
            "parked" => Truck(me).vehicleBase.vehicleInput.handbrakeState.ToString(),
            "preview" => h?.Module<HookModule>().Preview?.CanClip == true ? "clip" : "no",
            "clip" => Truck(driver).vehicleBase.winch.Clips.ToString(),
            "release" => Truck(driver).vehicleBase.winch.Releases.ToString(),
            "log" => string.Join(" | ", Mod.LoggerInstance.Lines.TakeLast(12)),
            "channels" => JoofOTHFramework.HillNet.Channels.ToString(),
            "restart" => CheckFrameworkRestart(),
            "iterators" => SplitPlayerList.Created > 0 && SplitPlayerList.Created == SplitPlayerList.Released ? "ok" : "leak",
            "clean" => GameObject.All.All(o => o.Dead) && GameInput.CurrentMap == GameInput.Map.Driving &&
                JoofOTHFramework.HillNet.Channels == 3 && Mod.HarmonyInstance.Removed == 1 ? "yes" : "no",
            _ => InspectControls(property)
        };
    }
    private static string CheckFrameworkRestart()
    {
        using var bridge = HillNetTransport.TryCreate(() => Game.NetworkRunner, _ => { });
        if (bridge == null || bridge.HostId != 1 || bridge.Peers.Count != 2 || JoofOTHFramework.HillNet.Channels != 3)
            return "unexpected registration";
        if (bridge.TryReceive(out _,out _,out _)) return "stale input";
        JoofOTHFramework.HillNet.Receive(3-me, "HillCrew.v1", "{\"Data\":\"AQID\"}");
        return bridge.TryReceive(out int peer, out var data, out bool pose) && peer == 3-me && !pose &&
            data.SequenceEqual(new byte[] {1,2,3}) ? "ok" : "callback lost";
    }
    public static void End() => Mod.OnDeinitializeMelon();
}
