using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Hooks;
using HillCrew.Effects;
using HillCrew.Net;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.VehicleActions;
using HillCrew.Winch;

namespace HillCrew.Host;

/// <summary>Coordinates a single local user. A runner or role change discards the entire session.</summary>
public sealed partial class GameSession : IDisposable
{
    private readonly CrewSettings settings;
    private readonly GameWorld game;
    private readonly Func<bool, bool> active;
    private readonly Func<string, bool> key;
    private readonly Action<CrewBus> services;
    private readonly Action<string> log;
    private readonly ControlRouter router;
    private readonly Dictionary<Truck, WinchReadback> cables = new();
    private readonly Dictionary<Truck, Control> control = new();
    private World world;
    private long last, lastNotice;
    private bool disposed, paused = true;
    private string lastLog;
    private long lastLogMs;
    private int leader;
    private string status = "Waiting for a session";
    private string notice = "";
    private CrewState? self;
    private CrewHost host;
    private SeatModule seats;
    private WalkerModule walker;
    private Equipment equipment;
    private FieldEffects effects;
    private FieldWeather weather;
    private CabinRadio radio;
    private HillCrew.Challenges.ChallengeModule trails;
    private TruckIgnition starter;
    public EngineReading? EngineReadback(uint networkId) => starter?.Find(networkId);
    public object CabinReadback() => new
    {
        truck=radio?.Occupied,station=radio?.Playing,sequence=radio?.LastSequence,
        published=radio?.Published,confirmed=radio?.Confirmed,refused=radio?.Refused,
        ignition=new { sequence=starter?.Sequence,presses=starter?.Sent,
            confirmed=starter?.Confirmed,refused=starter?.Refused,pending=starter?.Waiting }
    };
    private WinchModule winch;
    private HookModule hooks;
    private VehicleActionsModule actions;
    private RiderLoadModule riders;
    private readonly Type physicsClock=Live.TypeOf("UnityEngine.Time");
    internal void Simulate()
    {
        if (host?.Complete != true) return;
        double step=Live.Get(physicsClock,"inFixedTimeStep") is true &&
            Live.Get(physicsClock,"fixedTimeAsDouble") is double t ? t : double.NaN;
        if (double.IsFinite(step)) walker?.FixedImpact(step);
        walker?.FixedSupport();
        if (double.IsFinite(step)) riders?.FixedLoad(step);
        actions?.Simulate();
    }

    public INetworkTransport Network { get; set; }
    public object Runner => world.Runner;
    public CrewHost Host => host;
    public bool Paused => paused;
    public bool Detailed { get; private set; }
    public bool MotorBound { get; set; }
    public bool Solo => world.Solo;
    public string Status => status;
    public string InputDescription { get; set; } = "";
    public Func<string> InputMap { get; set; }
    private Func<bool> PairedWindowFocused { get; set; }

    // Optional local multi-window session. Normal Steam play uses Unity focus.
    public void SetLocalWindows(Func<bool> foreground, Func<bool> companion)
    {
        if (active.Target is not UnityKeys keys) return;
        keys.Foreground = foreground;
        PairedWindowFocused = companion;
    }
    private bool relaying, releaseWalkKeys;
    private bool MovingOnFoot() => key("wKey") || key("aKey") || key("sKey") || key("dKey");
    public int Samples { get; private set; }

    public GameSession(CrewSettings settings, GameWorld game, Func<bool, bool> active, Func<string, bool> key,
        Action<string> log, Action<CrewBus> services = null)
    {
        this.settings = settings;
        this.game = game;
        this.active = active;
        this.key = key;
        this.log = log;
        this.services = services;
        buttons = new ContextInput(settings);
        router = new ControlRouter(settings, Dispatch, () => Detailed = !Detailed);
    }

    private void Report(string component, string message)
    {
        string row = $"{component} | {message}";
        if (row == lastLog && last - lastLogMs < 3000) return;
        lastLog = row;
        lastLogMs = last;
        log(row);
        if (component is "Seat" or "Seats" &&
            (message.Contains("home=") || message.StartsWith("Crossed ", StringComparison.Ordinal) ||
             message.StartsWith("Brake confirmed after ", StringComparison.Ordinal))) return;
        Inform(message);
    }

    private void Inform(string text)
    {
        lastNotice = last;
        notice = text.Length > 92 ? text[..89] + "..." : text;
    }

    private void StatusChanged(string message)
    {
        if (status == message) return;
        status = message;
        if (settings.Diagnostics || message.Contains("unavailable")) log(message);
    }

    private void Begin(long now, int hostId)
    {
        // Epoch 1 is the common protocol epoch for a fresh bus. NetworkModule negotiates
        // a new connection token for each pair, including late joiners and reloads.
        leader = hostId;
        var initial = new Frame(1, world.Me, world.Host, now, 0);
        host = new CrewHost(initial, Report);
        var bus = host.Bus;
        bus.Register<Func<object>>(() => world.Runner);
        if (!world.Solo) bus.Register<INetworkTransport>(Network);
        services?.Invoke(bus);
        if (bus.GetService(typeof(IPortablePort)) == null && NativePortablePort.TryCreate(bus) is { } tools)
            bus.Register<IPortablePort>(tools);
        bus.Register(equipment = new Equipment(bus));
        bus.Register(effects = new FieldEffects(bus));
        bus.Register(radio = new CabinRadio(bus));
        bus.Register(trails = new HillCrew.Challenges.ChallengeModule(bus));
        bus.Register(starter = new TruckIgnition(bus));
        // Before the hook renderer handles Hand, publish the glove contacts
        // from this frame. The original interaction position is left intact.
        bus.On<Hand>(hand =>
        {
            if (walker == null || !walker.TryGetHuman(hand.Player, out var rig) || rig.Seated) return;
            var grip = rig.CarryDisplay;
            equipment.Display(hand.Player, grip.World, grip.Rotation, rig.RightThumbPad.World, rig.RightIndexPad.World);
            effects.Observe(rig);
        });
        ConnectContext(bus);
        bus.On<CrewState>(s =>
        {
            if (s.Player != world.Me) return;
            // A recovery can return the player mid-stride. Avoid treating
            // held walking keys as fresh driving input on the restored map.
            if (s.Mode != Mode.Driving) releaseWalkKeys = false;
            else if (self?.Mode == Mode.Walking) releaseWalkKeys = paused || MovingOnFoot();
            self = s;
        });
        bus.On<MemberLeft>(left =>
        {
            if (left.Player == world.Me) self = null;
            cables.Remove(left.Home);
            control.Remove(left.Home);
        });
        bus.On<WinchReadback>(w => cables[w.Truck] = w);
        bus.On<Control>(c =>
        {
            if (c.Grant != 0) control[c.Truck] = c;
            else control.Remove(c.Truck);
        });
        bus.On<Decision>(d =>
        {
            if (d.Request.Sender != world.Me || d.Accepted) return;
            // An automatic audit can revoke a grant the player's Stop already retired.
            if (d.Request.Intent.Kind == ActionKind.Revoke)
            {
                if (settings.Diagnostics) log($"Winch | Revoke rejected | {d.Reason}");
                return;
            }
            Inform(d.Reason);
        });
        host.Start();
        if (!host.Complete) throw new InvalidOperationException("Incomplete crew modules");
        walker = host.Module<WalkerModule>();
        riders=new RiderLoadModule(walker);
        riders.Bind(bus);
        bus.Register(riders);
        if (walker.FallWorld!=null) walker.FallRig=new FallRig(walker.ImpactRig,walker.FallWorld);
        bus.Register(weather=new FieldWeather(bus,walker.ImpactRig));
        if (walker.Surfaces != null && bus.GetService(typeof(ISurfaceProbe)) == null)
            bus.Register<ISurfaceProbe>(walker.Surfaces);
        walker.PrepareEquipment = (rig, pose) =>
        {
            bool eye = pose.Player == world.Me && FirstPerson;
            float pitch = eye ? view?.Pitch ?? 0 : 0;
            var glove = equipment.Prepare(pose, eye, pitch, paused && pose.Player == world.Me,
                eye ? view?.EyeAdvance : null);
            rig.SetCarryDisplay(glove.CarryDisplay,pitch);
            rig.SetEquipment(glove.Raised, new RigContact(glove.Center,glove.Rotation), glove.ThumbPad,glove.IndexPad);
            effects.Prepare(rig,pose,eye,pitch,eye ? view?.EyeAdvance : null);
        };
        walker.SetContacts = static (rig,f) =>
            rig.SetFooting(f.LeftRise,f.RightRise,f.Climb,f.Mantle,f.Height,f.Heading,f.Lip);
        seats = host.Module<SeatModule>();
        walker.PrepareExit = seats.PrepareExit;
        host.Module<NetworkModule>().ValidateExit = walker.ValidateExit;
        host.Module<NetworkModule>().SetTerrain(walker.ResolveSupport,walker.TryWaterSurface);
        CanSitOnBed=()=>walker.BedAvailable;
        GripTarget=()=>walker.GripOffer;
        host.Module<NetworkModule>().SetRiders(seats.Capacity,walker.ResolveGrip,walker.IsBed,walker.CanBeginRoofGrip);
        host.Module<NetworkModule>().SetImpacts(walker.ResolveFallContact,walker.VerifyFallLanding);
        walker.Notice = Inform;
        PreviewEmergencyExit = () => walker.EmergencyGround;
        TryEmergencyExit = walker.EmergencyExit;
        winch = host.Module<WinchModule>();
        hooks = host.Module<HookModule>();
        actions = host.Module<VehicleActionsModule>();
        actions.Grounded = () => walker.Grounded;
        actions.InUse = equipment.InUse;
        actions.Focused = () => Scripted || Live.Get(Live.TypeOf("UnityEngine.Application"),"isFocused") is true;
        if (bus.GetService(typeof(IVehicleActions)) == null) bus.Register<IVehicleActions>(actions);
        hooks.SetUseKey(buttons.Bound(LocalButton.Use) ? ControlRouter.KeyName(settings.Controls["Use"]) : null,
            () => Scripted || Live.Get(Live.TypeOf("UnityEngine.Application"),"isFocused") is true);
        winch.Diagnostics = settings.Diagnostics;
        walker.Suspend();
        winch.Suspend();
        paused = true;
        log($"Session ready | {game.Status} | P{world.Me} | local truck {game.LocalTruck.NetworkId}");
    }

    private void Dispatch(Input input)
    {
        if (host == null) return;
        if (walker?.Fallen==true && input.Held && input.Kind!=ActionKind.ReturnHome) return;
        // Opening Tools can change the input map halfway through the same sample.
        // Preserve key-up events so a held lever always returns to neutral.
        if (input.Held && hooks?.PortableUiActive == true) return;
        if (input.Held && input.Kind == ActionKind.Plant && Swimming)
        {
            Inform("Reach ground before using tools.");
            return;
        }
        if (input.Held && input.Kind == ActionKind.Plant &&
            host.Bus.GetService(typeof(IPortablePort)) == null)
        {
            Inform("Tools unavailable here. Use the game menu or a tree.");
            return;
        }
        if (input.Held && !MotorBound && input.Kind is ActionKind.ReelIn or ActionKind.PayOut)
        {
            Inform("Winch input unavailable. Use stock driver controls.");
            return;
        }
        host.Bus.Emit(input);
    }

    private void Pause(bool keepPeer = false)
    {
        if (paused && relaying == keepPeer) return;
        paused = true;
        // Release any local lever before deciding whether to continue relaying to a peer.
        EndLevers();
        CloseMenu();
        buttons.Reset();
        router.Suspend();
        walker?.Suspend();
        relaying = keepPeer;
        if (keepPeer) winch?.Resume();
        else winch?.Suspend();
    }

    private void Resume()
    {
        if (!paused) return;
        paused = false;
        relaying = false;
        // The anchor preview samples Use during the pause. Require fresh
        // gameplay presses so a lever held in that preview cannot start a pull.
        buttons.Reset();
        walker.Resume();
        winch.Resume();
    }

    public void Tick(long now)
    {
        if (!settings.Enabled || disposed) return;
        long elapsed = now - last;
        last = now;
        if (!game.TryWorld(out var next))
        {
            End();
            StatusChanged(game.Status);
            return;
        }
        if (!world.Matches(next))
        {
            End();
            world = next;
        }
        int hostId = world.Solo ? world.Me : settings.Multiplayer && Network != null ? Network.HostId : 0;
        if (hostId <= 0 || (hostId == world.Me) != world.Host)
        {
            if (host != null) End();
            StatusChanged(!settings.Multiplayer ? "Co-op disabled in settings" :
                Network == null ? "Co-op unavailable | JoofOTHFramework required" : "Waiting for host identity");
            return;
        }
        if (host != null && (hostId != leader || elapsed < 0))
        {
            End();
            StatusChanged("Session changing");
            return;
        }
        if (!game.Refresh(world, now))
        {
            if (host != null || game.Replaced) End();
            StatusChanged(game.Status);
            return;
        }
        if (host == null) { Begin(now, hostId); elapsed = 0; }
        bool readable = active(seats.SuppressDriving);
        // The game's placement camera can reuse the orbit map used for walking.
        // Keep stock input and inventory in the native menu until it closes.
        if (elapsed >= WinchMotor.TimeoutMs || hooks.PortableUiActive) Pause();
        else if (readable) Resume();
        else Pause(!world.Solo && MotorBound && InputMap?.Invoke() == "No focus" &&
            PairedWindowFocused?.Invoke() == true && active.Target is UnityKeys keys && keys.IsGameplay(seats.SuppressDriving));
        var nextFrame = host.Bus.Current with { NowMs = now, DeltaSeconds = Math.Clamp(elapsed * .001f, 0, .1f) };
        host.Bus.Advance(nextFrame, bus =>
        {
            game.Publish(bus);
            BeforeFrame(self is CrewState player && player.Home==game.LocalTruck);
        });
        if (!world.Host && self.HasValue && !host.Module<NetworkModule>().HasHost)
        {
            End();
            StatusChanged("Lost co-op host. Restored local controls.");
            return;
        }
        bool connected = self is { } state && state.Home == game.LocalTruck;
        StatusChanged(connected ? game.Status : "Waiting for a compatible host");
        if (releaseWalkKeys && connected && !paused && !MovingOnFoot()) releaseWalkKeys = false;
        AfterFrame(connected);
        UpdateRings();
        hooks.Highlight(ShowCrosshair && !Picker.Open && buttons.Bound(LocalButton.Use) ? displayed : null);
    }

    public void LoseMotorBinding()
    {
        MotorBound = false;
        winch?.Suspend();
        if (!paused) winch?.Resume();
    }

    // Only called by a validated fresh-local input patch. The callback copies the boxed struct back.
    public bool Filter(object owner, object sample, long now)
    {
        if (host == null || disposed || sample == null || !sample.GetType().IsValueType ||
            Live.Get(world.Runner, "IsResimulation") is true ||
            Live.Get(Live.Get(owner, "Object"), "HasInputAuthority") is not true) return false;
        if (!Live.Same(owner, game.LocalPlayer) &&
            !Live.Same(Live.Get(owner, "Object"), Live.Get(game.LocalPlayer, "Object"))) return false;
        Samples++;
        if (seats.SuppressDriving || releaseWalkKeys) InputCapture.SuppressAxes(sample);
        bool delegated = relaying && PairedWindowFocused?.Invoke() == true &&
            ((control.TryGetValue(game.LocalTruck, out var operation) && operation.Operator != world.Me) ||
             winch.HasPendingPeerRelease(game.LocalTruck));
        if ((!paused || delegated) && MotorBound && now >= last && now - last < WinchMotor.TimeoutMs)
            winch.MergeNative(game.LocalTruck, sample, now);
        if ((!paused || relaying && PairedWindowFocused?.Invoke()==true) && now>=last && now-last<350)
            seats.MergePassengerBrake(game.LocalTruck,sample,now);
        return true;
    }

    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        if (disposed || !settings.Enabled) return lines;
        if (host == null || !self.HasValue)
        {
            if (settings.Diagnostics || status.Contains("unavailable") || status.Contains("compatible host"))
            {
#if HILLCREW_MELON
                lines.Add($"HILL CREW {CrewMod.ReleaseVersion}   /   {status}");
#else
                lines.Add($"HILL CREW   /   {status}");
#endif
            }
            if (host != null && notice.Length > 0 && last - lastNotice < 5000) lines.Add(notice);
            return lines;
        }
        if (trails?.Caption is { Length:>0 } trail) lines.Add(trail);
        else if (Detailed && trails?.SessionCaption is { Length:>0 } rides) lines.Add(rides);
        bool show = Detailed || settings.ShowHints || releaseWalkKeys || last - lastNotice < 3300 && notice.Length != 0;
        if (!show && !Picker.Open && !hooks.PortableUiActive) return lines;
        var actor = self.Value;
        string Key(ActionKind kind) => settings.Keys[kind.ToString()];
        string use = Control(LocalButton.Use), menu = Control(LocalButton.Menu), viewKey = Control(LocalButton.View);
        string sprint = Control(LocalButton.Sprint), jump = Control(LocalButton.Jump), cancel = Control(LocalButton.Cancel);
        // A grip and a bed seat keep the on-foot network role but stop foot movement.
        bool walking = actor.Mode == Mode.Walking;
        bool holding = grip.Part != GripPart.None;
        string activity = !walking ? actor.Mode.ToString() :
            seatedOnBed ? "Seated in truck bed" :
            holding ? (hanging ? "Hanging" : "Holding on") :
            water is WaterMotion.Swimming or WaterMotion.Wading ? water.ToString() : actor.Mode.ToString();
        lines.Add($"HILL CREW   /   {status}   /   P{world.Me}   /   {activity}     {settings.Help} help");
        if (buttons.Conflicts.Length > 0) lines.Add("Rebind in HillCrew.json   /   " + buttons.Conflicts);
        if (hooks.PortableUiActive)
        {
            if (hooks.PortablePreview is { Placeable:true } preview)
            {
                var count = preview.Available is int n ? $"     {n} available" : "";
                lines.Add($"{use} place {preview.Label}     Game controls to aim or cancel{count}");
            }
            else if (RepairHint.Length != 0) lines.Add(RepairHint);
            else lines.Add("Choose a tool in the game menu");
            return lines;
        }
        if (paused)
        {
            lines.Add(InputMap == null ? "Controls paused" : $"Controls paused   /   {InputMap()}");
            return lines;
        }
        if (walking && walker.Fallen)
        {
            lines.Add($"Finding your footing     {Key(ActionKind.ReturnHome)} recover");
            return lines;
        }
        if (Picker.Open)
        {
            if (Picker.Page == PickerPage.Radial)
                lines.Add($"{WheelPrompt}     Release {menu} to choose");
            else
            {
                string step = Picker.Page == PickerPage.Sockets ? "Choose a winch" : "Choose an anchor";
                lines.Add($"{step}     Aim, scroll or tap A / D");
                lines.Add($"{use} or click to select     {cancel} or {menu} to cancel");
            }
            return lines;
        }
        var rig = winch.SelectedTruck;
        bool attached = cables.TryGetValue(rig, out var w) && w.Attached;
        if (walking)
        {
            bool mobile = !seatedOnBed && !holding;
            if (UsePrompt.Length != 0) lines.Add(UsePrompt);
            else if (hooks.Awaiting) lines.Add("Checking the hook...");
            else if (mobile && !Swimming && !hooks.Carrying && !attached) lines.Add($"Look at a nearby door or hook     {use} use");
            if (PushHint.Length > 0) lines.Add(PushHint);
            if (GripPrompt.Length > 0) lines.Add(GripPrompt);
            if (BedPrompt.Length > 0) lines.Add(BedPrompt);
            if (hooks.Preview is { } line)
            {
                string hint = line.CanClip ? "" : line.Problem switch
                {
                    HookProblem.BeyondCable => "Move closer to the truck",
                    HookProblem.Obstructed => "Clear the path to the anchor",
                    HookProblem.Ambiguous => "Move closer to one anchor",
                    _ => "Approach a marked point on a truck, tree or anchor"
                };
                if (hint.Length != 0) lines.Add(hint);
                lines.Add($"{line.RemainingMetres:0.0} m left     {cancel} drop hook");
            }
            if (mobile) lines.Add(Swimming ? SwimHint :
                $"WASD walk     {sprint} sprint     {jump} jump     {Control(LocalButton.Crouch)} {(Crouched ? "stand" : "crouch")}");
            lines.Add($"{menu} wheel     {viewKey} {(FirstPerson ? "third person" : "first person")}     {Control(LocalButton.Flashlight)} light {(FlashlightOn ? "off" : "on")}");
        }
        else
        {
            if (releaseWalkKeys) lines.Add("Release WASD to resume driving");
            var seatsLabel = SeatStatus(actor.Current);
            if (seatsLabel.Length > 0) lines.Add(seatsLabel);
            if (BrakePrompt.Length > 0) lines.Add(BrakePrompt);
            if (seats.BrakeSources.Length > 0) lines.Add(seats.BrakeSources);
            string door = ExitPrompt;
            lines.Add($"{door}     {viewKey} hood / exterior");
        }
        if (actor.Mode == Mode.Riding)
            lines.Add($"{Control(LocalButton.Flashlight)} light {(FlashlightOn ? "off" : "on")}     {MapHint}     {menu} wheel");
        if (attached)
        {
            if (walking && !hooks.Carrying) lines.Add("Step clear of the truck and cable before pulling");
            string flags = w.Stalled ? "   STALLED" : w.Slipping ? "   SLIPPING" : "";
            lines.Add($"P{winch.SelectedDriver} cable {w.LengthM:0.0} m     tension {Math.Clamp(w.NormalizedTension, 0, 1):0%}{flags}");
            if (control.TryGetValue(rig, out var operation) && operation.Operator != world.Me)
                lines.Add($"P{operation.Operator} is winching");
        }
        if (attached || Detailed)
        {
            string reel = walking ? Control(LocalButton.Reel) : Key(ActionKind.ReelIn);
            string pay = walking ? Control(LocalButton.Pay) : Key(ActionKind.PayOut);
            string detach = walking && (hooks.Carrying || hooks.Awaiting) ? "" :
                $"     {(walking ? cancel : Key(ActionKind.Detach))} detach";
            lines.Add(MotorBound ? $"{reel} reel     {pay} pay out     Release to stop{detach}" :
                "Use stock driver controls");
        }
        if (last - lastNotice < 3300 && notice.Length > 0) lines.Add(notice);
        if (Detailed)
        {
#if HILLCREW_MELON
            lines.Add($"Build {CrewMod.ReleaseVersion}    Use the same Hill Crew version on both PCs");
#endif
            lines.Add($"{use} {(walking ? "board or handle a hook" : "get out")}     {Key(ActionKind.ReturnHome)} recover");
            lines.Add(walking ? $"Hold {menu} + W for winch     {menu} + D for tools     Center to cancel" :
                "Driver's winch & tools     Stock radial menu (default Q)");
            lines.Add("Third person     Left drag orbit     Right drag steer     Scroll zoom");
            lines.Add("Hood     Turn toward either side and look down");
            lines.Add($"{game.Count} trucks    {InputDescription}    {Samples} input samples");
        }
        return lines;
    }

    public void Interrupted(string error)
    {
        End();
        StatusChanged($"Session unavailable ({error}). Waiting for game objects.");
    }

    public void End()
    {
        try
        {
            if (host != null)
            {
                try
                {
                    Pause();
                    host.Bus.Restart(host.Bus.Current with { Epoch = 2 }, "session end");
                }
                finally
                {
                    try { riders?.Dispose(); }
                    finally { riders=null; host.Dispose(); }
                }
            }
        }
        finally
        {
            if (Network is HillNetTransport bridge) bridge.ClearInbox();
            ClearInteraction();
            host = null;
            seats = null;
            winch = null;
            starter?.Dispose();
            starter = null;
            radio?.Dispose();
            radio = null;
            trails?.Dispose();
            trails = null;
            weather?.Dispose();
            weather=null;
            effects?.Dispose();
            effects = null;
            equipment?.Dispose();
            equipment = null;
            walker = null;
            actions = null;
            hooks = null;
            self = null;
            releaseWalkKeys = false;
            notice = "";
            world = default;
            control.Clear();
            drivers.Clear();
            cables.Clear();
            game.Reset();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        End();
    }
}
