using System;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.Seats;
using HillCrew.Winch;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;
using UnityEngine.InputSystem;

internal static partial class Program
{
    private static readonly CrewMod Mod = new();
    private static readonly Keyboard K = Keyboard.current;
    private static readonly FusionPlayer Local = new() { Object = new() };
    private static readonly NetworkRunner Runner = OverlandNetworkRunner.Instance.NetworkRunner;
    private static int passes;
    private static long now;
    private static GameSession Session => (GameSession)Live.Get(Mod, "session");

    private static void Assert(bool value, string test)
    {
        if (!value) throw new Exception(test + "\n" + string.Join("\n", Mod.LoggerInstance.Lines) +
            "\nHUD\n" + string.Join("\n", GUI.Text));
        passes++;
        Console.WriteLine("PASS " + test);
    }
    private static void Frame()
    {
        now += 20;
        Mod.OnUpdate();
        GUI.Text.Clear();
        Mod.OnGUI();
    }
    private static void Tap(Button button)
    {
        K.leftCtrlKey.isPressed = button.isPressed = true;
        Frame();
        K.leftCtrlKey.isPressed = button.isPressed = false;
        Frame();
        Frame();
    }
    private static NetworkInputData Sample(FusionPlayer player)
    {
        return Mod.HarmonyInstance.Sample(player);
    }

    private static void LateRevoke(Request stop)
    {
        // Focused field replay. A late audit can ask for cleanup after the
        // actual Stop was already accepted on this cable and grant.
        const string expired = "Winch command expired";
        var bus = Session.Host.Bus;
        bool ErrorVisible()
        {
            GUI.Text.Clear();
            Mod.OnGUI();
            return GUI.Text.Contains(expired);
        }
        var settings = (CrewSettings)Live.Get(Session, "settings");
        var diagnostics = settings.Diagnostics;
        var revoke = stop with { Sequence = stop.Sequence + 1, Intent = stop.Intent with { Kind = ActionKind.Revoke } };
        int observed = 0;
        using var watch = bus.On<Decision>(d => { if (d.Request == revoke && !d.Accepted) observed++; });
        try
        {
            settings.Diagnostics = false;
            int logs = Mod.LoggerInstance.Lines.Count;
            bus.Emit(new Decision(revoke, false, expired));
            Assert(observed == 1 && !ErrorVisible() && Mod.LoggerInstance.Lines.Count == logs,
                "accepted stop followed by rejected automatic revoke stays quiet on the walking HUD");
            settings.Diagnostics = true;
            bus.Emit(new Decision(revoke, false, expired));
            Assert(observed == 2 && !ErrorVisible() &&
                Mod.LoggerInstance.Lines.Skip(logs).Any(s => s.Contains("Revoke") && s.Contains(expired)),
                "automatic cleanup rejection remains observable in diagnostics");
            bus.Emit(new Decision(stop with { Sequence = revoke.Sequence + 1 }, false, expired));
            Assert(ErrorVisible(), "a rejected user stop still displays the same error");
        }
        finally { settings.Diagnostics = diagnostics; }
    }

    private static void WinchMounts()
    {
        var vehicle = Local.vehicleBase;
        var winch = vehicle.winch;
        Assert(Live.VehicleWinch(vehicle) == winch && vehicle.ChildLookups == 0, "direct mount takes precedence");
        vehicle.ChildMount = true;
        Assert(Live.VehicleWinch(vehicle) == null, "unverified child refused");
        var other = new FusionPlayer();
        winch.NearestVehicle = other.vehicleBase;
        Assert(Live.VehicleWinch(vehicle) == null, "nested vehicle cannot lend its child winch");
        winch.NearestVehicle = vehicle;
        Assert(Live.VehicleWinch(vehicle) == winch, "nearest parent confirms mount without owner fields");
        winch.fusionPlayer = other;
        Assert(Live.VehicleWinch(vehicle) == null, "foreign player wins over matching parent");
        winch.NearestVehicle = null;
        winch.fusionPlayer = Local;
        winch.vehicleInput = other.vehicleBase.vehicleInput;
        Assert(Live.VehicleWinch(vehicle) == null, "conflicting input owner refused");
        winch.vehicleInput = vehicle.vehicleInput;
        Assert(Live.VehicleWinch(vehicle) == winch, "projected child belongs to local truck");
        using var bus = new CrewBus(new Frame(1,1,true,0,0));
        var home = new Truck(10,1);
        bus.Track(home, vehicle);
        vehicle.vehicleInput = null;
        Assert(new UnitySeatPort(bus).ReadBrake(home) == ParkingBrake.AutoHandbrake,
            "brake fallback resolves vehicle input through verified child mount");
        vehicle.vehicleInput = winch.vehicleInput;
        winch.fusionPlayer = other;
        Assert(Live.VehicleWinch(vehicle) == null, "cached cast never bypasses current ownership");
        winch.fusionPlayer = Local;
        // Leave the child mounted for the full pickup, clip, motor and release replay.
    }

    private static void WindowMaps()
    {
        var keys = new UnityKeys();
        const GameInput.Map blur = GameInput.Map.GameHasNoFocus, drive = GameInput.Map.Driving;
        const GameInput.Map menu = GameInput.Map.LoadingScreen;
        try
        {
            GameInput.Overlay = new[] { blur, drive };
            Assert(keys.IsGameplay(false) && !keys.Active(false) && !keys.IsGameplay(true),
                "paired driver relay can see through the stock blur map without reading background keys");
            foreach (var stack in new[] { new[] { blur }, new[] { blur, menu },
                new[] { blur, menu, drive }, new[] { menu, drive }, new[] { blur, drive, menu },
                new[] { blur, GameInput.Map.UIWithCameraZoomAndOrbit } })
            {
                GameInput.Overlay = stack;
                Assert(!keys.IsGameplay(false) && !keys.Active(false), "reject covered driving map " + string.Join(",", stack));
            }
        }
        finally { GameInput.Overlay = null; }
    }

    public static void Main()
    {
        WindowMaps();
        Local.Object.Player = Local;
        WinchMounts();
        OverlandNetworkRunner.Instance.SpawnedCharacters.Add(Runner.LocalPlayer, Local.Object);
        PlacementControls();
        WaterInteractionTests();
        PassengerBrakeTests();
        passes += ExteriorTests.Run();
        var camera = CameraFollowUpdater.ActiveCameraUpdater;
        var original = camera.parent;
        var winch = Local.vehicleBase.winch;
        var input = Local.vehicleBase.vehicleInput;
        Mod.TimeSource = () => now;
        Mod.OnInitializeMelon();
        Mod.OnInitializeMelon();
        Frame(); Frame(); Frame();
        Assert(Mod.HarmonyInstance.Patches == 1 && Session.Host?.Complete == true, "one loader entry binds the complete module set and one input callback");
        Assert(GUI.Text.Any(t => t.Contains("Driving")), "HUD sees the real session mode through the callback");
        GUI.Text.Clear();
        Event.current.type = EventType.Layout;
        Mod.OnGUI();
        Event.current.type = EventType.KeyDown;
        Mod.OnGUI();
        Assert(GUI.Text.Count == 0, "input and layout events do not draw the HUD");
        Event.current.type = EventType.repaint;
        Mod.OnGUI();
        Assert(GUI.Text.Any(t => t.Contains("get out")), "lowercase Unity repaint alias draws the controls at 960x540");
        var sample = Sample(Local);
        Assert(sample.Steering == .73f && sample.Throttle == .4f && sample.Buttons.Mask == 2 && Session.MotorBound,
            "unmodified local input when driving");
        ReplaySolo();
        CrewControls();
        Tap(K.f9Key);
        Assert(GUI.Text.Any(t => t.Contains("input samples")), "keyboard to diagnostics overlay");
        Assert(GUI.Text.Any(t => t.Contains(CrewMod.ReleaseVersion)), "expanded HUD identifies the exact multiplayer build");
        Assert(GUI.Text.Any(t => t.Contains("Stock radial menu (default Q)")) &&
            GUI.Text.Any(t => t.Contains("[ reel") && t.Contains("] pay out") && t.Contains("Ctrl+X detach")) &&
            !GUI.Text.Any(t => t.Contains("Tap Q") || t.Contains("Hold Q") || t.Contains("Hold R") || t.Contains("R reel") ||
                t.Contains("T pay out") || t.Contains("X drop")), "seated F9 shows stock wheel and seated winch bindings");
        var panel = GUI.Panel;
        Assert(panel.width > 0 && panel.height > 0 && panel.x >= 0 && panel.y >= 0 &&
            panel.x + panel.width <= Screen.width && panel.y + panel.height <= Screen.height,
            "compact window keeps all help rows on screen");
        WaterBodyRegistry.Surface = 1.1f;
        Tap(K.eKey);
        Assert(WaterBodyRegistry.Probes > 0 && !Session.Host.Module<SeatModule>().SuppressDriving &&
            camera.parent == original, "river surface reported by water registry blocks deep exits on dry-looking terrain");
        WaterBodyRegistry.Surface = float.NaN;
        Tap(K.eKey);
        Assert(GameInput.CurrentMap == GameInput.Map.Driving, "invalid water height cannot authorize exit");
        WaterBodyRegistry.Surface = null;
        Tap(K.eKey);
        Assert(Session.Host.Module<SeatModule>().SuppressDriving && GameInput.CurrentMap == GameInput.Map.UIWithCameraZoomAndOrbit &&
            camera.parent != original && input.handbrakeState == VehicleInput.Brake.ExternallyEngaged,
            "exit pushes orbit map, parks the home truck and moves the chase target");
        Assert(Session.Host.Module<WalkerModule>().TryGetHuman(1, out var human) && !human.Seated && human.Pieces.Length >= 10 &&
            GameObject.All.Any(o => o.Name == "HillCrew.LocalWalker" && !o.Dead), "live-path doubles create walk body and human pieces");
        var mesh = GameObject.All.Single(o => !o.Dead && o.Name == "HillCrew.Human.1").transform.Children;
        Assert(mesh.Count > 0 && mesh.All(p => p.GetComponent(typeof(Renderer)) is Renderer r &&
            r.sharedMaterial.shader.isSupported && p.layer == 0), "camera-visible meshes replace unsupported primitive shader");
        SystemInfo.graphicsDeviceType = "Null";
        try
        {
            using var batch = new UnityHumanView();
            batch.Draw(human);
            Assert(GameObject.All.Count(o => !o.Dead && o.Name == "HillCrew.Human.1") == 2,
                "batch-mode rigs keep their geometry and hand even without a graphics device");
        }
        finally { SystemInfo.graphicsDeviceType = "Direct3D11"; }
        sample = Sample(Local);
        Assert(sample.Steering == 0 && sample.Throttle == 0 && sample.Buttons.Mask == 2, "copy back a boxed non-driver sample without changing unrelated bits");
        Assert(Sample(new FusionPlayer { Object = new NetworkObject() }).Steering == .73f, "another player's input remains untouched");
        GameInput.Covered = true;
        Frame();
        Tap(K.homeKey);
        Assert(Session.Paused && GameInput.CurrentMap == GameInput.Map.UIWithCameraZoomAndOrbit &&
            GUI.Text.Any(s => s.Contains("LoadingScreen")),
            "a menu over the orbit map prevents crew actions");
        GameInput.Covered = false;
        Frame();
        Assert(!Session.Paused, "closing a covering menu resumes walking");
        Runner.IsResimulation = true;
        Assert(Sample(Local).Throttle == .4f, "resimulation skips local filtering");
        Runner.IsResimulation = false;
        Tap(K.gKey);
        Assert(Session.Host.Module<HookModule>().Preview?.CanClip == true && GameObject.All.Any(o =>
            !o.Dead && o.Name.Contains("carried line")), "hook, native candidate and hand line via projected components");
        var entry = winch.WorldAnchorPoints[0];
        var registry = MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject;
        var obj = entry.Collider.Parent = new NetworkObject { Id = new { Raw = 71u } };
        Frame();
        Assert(Live.StockAnchorId(entry) == 0 && Session.Host.Module<HookModule>().Preview?.CanClip == false,
            "unregistered network objects cannot pose as scenery");
        registry.Add(Runner.LocalPlayer, obj);
        Frame();
        var line = Session.Host.Module<HookModule>().Preview.Value;
        Assert(line.CanClip && line.Target.Kind == TargetKind.Portable && line.Target.ObjectId == 71 &&
            GUI.Text.Any(s => s.Contains("clip ground anchor")), "registered stock ground anchor carries its network ID");
        var ownerPort = new NativeWinchPort(_ => winch,Live.StockAnchorId);
        Assert(!ownerPort.TryClip(line.Socket.Truck,line.Target with { Kind=TargetKind.Tree, ObjectId=0 }),
            "owner rejects ground anchor disguised as tree");
        registry.Clear();
        Assert(!ownerPort.TryClip(line.Socket.Truck,line.Target), "removed anchor is rejected between preview and commit");
        registry[Runner.LocalPlayer] = entry.Collider.Parent = new NetworkObject { Id = new { Raw = 72u } };
        Assert(!ownerPort.TryClip(line.Socket.Truck,line.Target) && winch.Clips == 0,
            "owner refuses a replacement anchor at identical coordinates");
        entry.Collider.Parent.IsValid = false;
        Assert(Live.StockAnchorId(entry) == 0, "invalid network object is unavailable");
        registry.Clear();
        entry.Collider.Parent = null;
        Frame();
        Tap(K.cKey);
        Assert(winch.Clips == 1 && winch.WinchIsAttached && Session.Host.Module<HookModule>().Preview == null,
            "sole driver commits a real adapter clip to a simulated stock endpoint");
        Assert(Session.Lines().Any(x => x.Contains("reel") && x.Contains("pay out")) &&
            !Session.Lines().Any(x => x.Contains("request winch")), "direct winch actions appear on connection");
        Assert(Session.Lines().Contains("Step clear of the truck and cable before pulling"),
            "a walking operator sees a clearance reminder with the attached cable");
        K.rKey.isPressed = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask==10,"on-foot R writes the existing stock pull bit");
        GameInput.Covered = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask==2,"menu always releases a held contextual lever");
        GameInput.Covered = false;
        Frame();
        Assert(Sample(Local).Buttons.Mask==2,"R held across a menu cannot re-engage");
        K.rKey.isPressed = false;
        Frame();
        K.tKey.isPressed = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask==34,"on-foot T writes native pay out without opening Feedback");
        Request stop = default;
        using (Session.Host.Bus.On<Decision>(d =>
            { if (d.Accepted && d.Request.Intent.Kind == ActionKind.Stop) stop = d.Request; }))
        {
            K.tKey.isPressed = false;
            Frame();
        }
        Assert(Sample(Local).Buttons.Mask==2,"context pay release returns to neutral");
        Assert(stop.Intent.Ref > 0 && stop.Intent.Cable > 0, "pay release retires the live grant and cable");
        LateRevoke(stop);
        K.leftBracketKey.isPressed = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask == 10, "held pull writes only its network bit");
        Application.isFocused = false;
        Frame();
        Assert(Session.Paused && Sample(Local).Buttons.Mask == 2, "focus loss cuts projected pull");
        Application.isFocused = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask == 2, "no restart when focus returns with key held");
        K.leftBracketKey.isPressed = false;
        Frame();
        K.rightBracketKey.isPressed = true;
        Frame();
        Assert(Sample(Local).Buttons.Mask == 34, "pay out preserves stock lights");
        K.rightBracketKey.isPressed = false;
        Frame();
        Assert(Sample(Local).Buttons.Mask == 2 && winch.WinchIsAttached, "release goes neutral without detaching");
        Tap(K.xKey);
        Assert(winch.Releases == 0 && winch.WinchIsAttached, "detach waits for the actual outgoing input");
        Assert(Sample(Local).Buttons.Mask == 18 && Sample(Local).Buttons.Mask == 2 &&
            winch.Releases == 1 && !winch.WinchIsAttached, "one release edge preserves the lights and does not replay");
        Frame();
        RadialTests();
        NavigationTests();
        ChallengeTests();
        ClipByMenu();
        Tap(K.fKey);
        Assert(Session.Host.Module<SeatModule>().SuppressDriving, "stock Feedback shortcut cannot board");
        Tap(K.jKey);
        Assert(!Session.Host.Module<SeatModule>().SuppressDriving && input.handbrakeState == VehicleInput.Brake.AutoHandbrake &&
            camera.parent == original && GameInput.CurrentMap == GameInput.Map.Driving, "board restores camera, original brake and original input map");
        Tap(K.eKey);
        Runner.Interrupted = true;
        Frame();
        Assert(Session.Host == null && camera.parent == original && GameInput.CurrentMap == GameInput.Map.Driving &&
            input.handbrakeState == VehicleInput.Brake.AutoHandbrake && GameObject.All.All(o => o.Dead) && !Session.MotorBound,
            "transient runner failure retires the walk, camera, brake and input grant");
        Runner.Interrupted = false;
        Frame();
        Assert(Session.Host == null && Sample(Local).Throttle == .4f, "no changes to driver input while waiting for a fresh scene");
        now += 1000;
        Frame(); Frame();
        Assert(Session.Host?.Complete == true && Mod.HarmonyInstance.Patches == 1 && Sample(Local).Throttle == .4f &&
            Session.MotorBound, "fresh scene observes a new sample through the one existing callback");
        Tap(K.eKey);
        Runner.IsRunning = false;
        Frame();
        Assert(Session.Host == null && camera.parent == original && GameInput.CurrentMap == GameInput.Map.Driving &&
            GameObject.All.All(o => o.Dead), "runner loss releases all simulated Unity objects and controls");
        Runner.GameMode = "Host";
        Runner.IsRunning = true;
        Frame();
        Assert(Session.Host == null && Session.Status.Contains("Joof"), "online mode does not silently become solo without the co-op transport");
        Runner.GameMode = "Single";
        Frame(); Frame();
        Assert(Session.Host?.Complete == true && Mod.HarmonyInstance.Patches == 1, "fresh runner reuses the single input callback");
        Mod.OnApplicationQuit();
        Mod.OnDeinitializeMelon();
        Assert(Mod.HarmonyInstance.Removed == 1 && Mod.HarmonyInstance.Callback == null && GameObject.All.All(o => o.Dead),
            "quit and deinitialize are idempotent");
        passes += HandTests.Run();
        passes += VehicleActionTests.Run();
        passes += EffectsTests.Run();
        passes += SwimPresentationTests.Run();
        passes += CabinTests.Run();
        passes += RiderPoseTests.Run();
        passes += RiderLoadTests.Run();
        passes += JointTests.Run();
        passes += ExposureTests.Run();
        passes += RagdollTests.Run();
        Console.WriteLine($"PASS {passes} projected loader checks (offline)");
    }
}
