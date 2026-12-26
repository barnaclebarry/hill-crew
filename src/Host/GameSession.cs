using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Net;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Host;

/// <summary>Coordinates a single local user. A runner or role change discards the entire session.</summary>
public sealed class GameSession : IDisposable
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
    private Truck lastRig;
    private CrewHost host;
    private SeatModule seats;
    private WalkerModule walker;
    private WinchModule winch;
    private HookModule hooks;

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
    private bool relaying;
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
        router = new ControlRouter(settings, Dispatch, () => Detailed = !Detailed);
    }

    private void Report(string component, string message)
    {
        string row = $"{component} | {message}";
        if (row == lastLog && last - lastLogMs < 3000) return;
        lastLog = row;
        lastLogMs = last;
        log(row);
        if (component is "Seat" or "Seats" && (message.Contains("home=") || message.StartsWith("Crossed "))) return;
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
        bus.On<CrewState>(s => { if (s.Player == world.Me) self = s; });
        bus.On<MemberLeft>(left =>
        {
            if (left.Player == world.Me) self = null;
            cables.Remove(left.Home);
            control.Remove(left.Home);
            if (lastRig == left.Home) lastRig = default;
        });
        bus.On<WinchReadback>(w => cables[w.Truck] = w);
        bus.On<Control>(c =>
        {
            if (c.Grant != 0) control[c.Truck] = c;
            else control.Remove(c.Truck);
        });
        bus.On<Decision>(d =>
        {
            if (d.Request.Sender != world.Me) return;
            if (!d.Accepted) { Inform(d.Reason); return; }
            if (d.Request.Intent.Kind == ActionKind.Clip) lastRig = d.Request.Intent.Truck;
        });
        bus.On<Intent>(i =>
        {
            if (i.Kind is ActionKind.Board or ActionKind.RequestControl or ActionKind.Clip && i.Truck != game.LocalTruck)
                Inform("Request sent");
        });
        host.Start();
        if (!host.Complete) throw new InvalidOperationException("Incomplete crew modules");
        walker = host.Module<WalkerModule>();
        seats = host.Module<SeatModule>();
        winch = host.Module<WinchModule>();
        hooks = host.Module<HookModule>();
        winch.Diagnostics = settings.Diagnostics;
        walker.Suspend();
        winch.Suspend();
        paused = true;
        log($"Session ready | {game.Status} | P{world.Me} | local truck {game.LocalTruck.NetworkId}");
    }

    private void Dispatch(Input input)
    {
        if (host == null) return;
        if (input.Held && input.Kind == ActionKind.Plant &&
            host.Bus.GetService(typeof(IPortablePort)) == null)
        {
            Inform("Place ground anchors through the game first, or use a tree.");
            return;
        }
        if (input.Held && !MotorBound && (input.Kind == ActionKind.RequestControl ||
            (input.Kind == ActionKind.Approve && seats.Prompt?.Request.Intent.Kind == ActionKind.RequestControl)))
        {
            Inform("Winch input unavailable. Use stock driver controls.");
            if (input.Kind == ActionKind.Approve)
            {
                host.Bus.Emit(new Input(ActionKind.Deny, true));
                host.Bus.Emit(new Input(ActionKind.Deny, false));
            }
            return;
        }
        host.Bus.Emit(input);
    }

    private void Pause(bool keepPeer = false)
    {
        if (paused && relaying == keepPeer) return;
        paused = true;
        // Release any local lever before deciding whether to keep a remote grant.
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
        if (elapsed >= WinchMotor.TimeoutMs) Pause();
        else if (readable) Resume();
        else Pause(!world.Solo && MotorBound && InputMap?.Invoke() == "No focus" &&
            PairedWindowFocused?.Invoke() == true && active.Target is UnityKeys keys && keys.IsGameplay(seats.SuppressDriving));
        var nextFrame = host.Bus.Current with { NowMs = now, DeltaSeconds = Math.Clamp(elapsed * .001f, 0, .1f) };
        host.Bus.Advance(nextFrame, game.Publish);
        if (!world.Host && self.HasValue && !host.Module<NetworkModule>().HasHost)
        {
            End();
            StatusChanged("Lost co-op host. Restored local controls.");
            return;
        }
        bool connected = self is { } state && state.Home == game.LocalTruck;
        StatusChanged(connected ? game.Status : "Waiting for a compatible host");
        router.Sample(connected && !paused, key);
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
        if (seats.SuppressDriving) InputCapture.SuppressAxes(sample);
        bool delegated = relaying && control.TryGetValue(game.LocalTruck, out var permission) &&
            permission.Operator != world.Me && PairedWindowFocused?.Invoke() == true;
        if ((!paused || delegated) && MotorBound && now >= last && now - last < WinchMotor.TimeoutMs)
            winch.MergeNative(game.LocalTruck, sample, now);
        return true;
    }

    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        if (disposed || !settings.Enabled) return lines;
        var prompt = seats?.Prompt;
        if (host == null || !self.HasValue)
        {
            if (settings.Diagnostics || status.Contains("unavailable") || status.Contains("compatible host"))
                lines.Add($"HILL CREW   /   {status}");
            if (host != null && notice.Length > 0 && last - lastNotice < 5000) lines.Add(notice);
            return lines;
        }
        bool show = Detailed || settings.ShowHints || prompt.HasValue || last - lastNotice < 3300 && notice.Length != 0;
        if (!show) return lines;
        var actor = self.Value;
        string Key(ActionKind kind) => settings.Keys[kind.ToString()];
        lines.Add($"HILL CREW   /   {status}   /   P{world.Me}   /   {actor.Mode}     {settings.Help} help");
        if (paused)
        {
            lines.Add(InputMap == null ? "Controls paused" : $"Controls paused   /   {InputMap()}");
            return lines;
        }
        if (prompt is { } p)
        {
            var request = p.Request;
            string title = request.Intent.Kind switch
            {
                ActionKind.Board => "ride with you",
                ActionKind.Clip => "clip your winch",
                ActionKind.RequestControl => "operate your winch",
                ActionKind.Plant => "place an anchor",
                _ => "interact"
            };
            lines.Add($"P{request.Sender} wants to {title}");
            lines.Add($"{Key(ActionKind.Approve)} accept     {Key(ActionKind.Deny)} decline");
        }
        else if (actor.Mode == Mode.Walking)
        {
            if (hooks.Preview is { } line)
            {
                string hint = line.CanClip ? Key(ActionKind.Clip) + (line.Target.Kind == TargetKind.Portable ?
                    " clip ground anchor" : " clip tree") : line.Problem switch
                {
                    HookProblem.BeyondCable => "Move closer to the truck",
                    HookProblem.Obstructed => "Clear the path to the anchor",
                    HookProblem.Ambiguous => "Move closer to one anchor",
                    _ => "Approach a tree or ground anchor"
                };
                lines.Add($"{hint}     {line.RemainingMetres:0.0} m left     {Key(ActionKind.CancelHook)} cancel");
            }
            else
            {
                lines.Add($"WASD walk     Shift jog     {Key(ActionKind.Board)} board     {Key(ActionKind.ReturnHome)} recover");
                if (hooks.Pickup is { } point) lines.Add($"{Key(ActionKind.TakeHook)} take hook from socket {point.Index}");
            }
        }
        else
        {
            string door = seats.CanExit is false ? "Stop and check door clearance" : $"{Key(ActionKind.Exit)} get out";
            lines.Add(actor.Mode == Mode.Riding ? $"{door}     {Key(ActionKind.ReturnHome)} recover" : door);
        }
        var rig = actor.Current;
        if (actor.Mode == Mode.Walking && cables.TryGetValue(lastRig, out var prior) && prior.Attached) rig = lastRig;
        foreach (var item in control.Values) if (item.Operator == world.Me) { rig = item.Truck; break; }
        if (cables.TryGetValue(rig, out var w) && w.Attached)
        {
            string flags = w.Stalled ? "   STALLED" : w.Slipping ? "   SLIPPING" : "";
            lines.Add($"Cable {w.LengthM:0.0} m     tension {Math.Clamp(w.NormalizedTension, 0, 1):0%}{flags}");
            if (control.TryGetValue(rig, out var granted))
                lines.Add(granted.Operator == world.Me ?
                    $"{Key(ActionKind.ReelIn)} reel     {Key(ActionKind.PayOut)} pay out     {Key(ActionKind.Stop)} stop     {Key(ActionKind.Detach)} detach" :
                    $"P{granted.Operator} operates" + (rig == game.LocalTruck ? "     " + Key(ActionKind.Revoke) + " revoke" : ""));
            else lines.Add(MotorBound ? Key(ActionKind.RequestControl) + " request winch control" : "Use stock driver controls");
        }
        if (last - lastNotice < 3300 && notice.Length > 0) lines.Add(notice);
        if (Detailed)
        {
#if HILLCREW_MELON
            lines.Add($"Build {CrewMod.ReleaseVersion}    Use the same Hill Crew version on both PCs");
#endif
            lines.Add($"{Key(ActionKind.Exit)} exit     {Key(ActionKind.Board)} board     {Key(ActionKind.ReturnHome)} return home");
            lines.Add($"{Key(ActionKind.TakeHook)} hook     {Key(ActionKind.Clip)} clip     {Key(ActionKind.CancelHook)} cancel");
            lines.Add($"{Key(ActionKind.RequestControl)} control     {Key(ActionKind.Revoke)} revoke     {Key(ActionKind.Detach)} detach");
            lines.Add($"Hold {Key(ActionKind.ReelIn)} to reel or {Key(ActionKind.PayOut)} to extend. Release to hold.");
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
                finally { host.Dispose(); }
            }
        }
        finally
        {
            if (Network is HillNetTransport bridge) bridge.ClearInbox();
            host = null;
            seats = null;
            winch = null;
            walker = null;
            hooks = null;
            self = null;
            notice = "";
            lastRig = default;
            world = default;
            control.Clear();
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
