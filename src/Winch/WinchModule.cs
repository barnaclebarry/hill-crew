#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Winch;

/// <summary>Only the local input owner may read or commit through this service.
/// True on Clip/Detach means issued. Confirmation always comes from a subsequent read.</summary>
public interface IWinchPort
{
    bool TryRead(Truck truck, out WinchReadback value);
    bool TryClip(Truck truck, Target target);
    bool TryDetach(Truck truck, uint cable);
}

public sealed partial class WinchModule : IModule
{
    private sealed class Rig
    {
        public readonly WinchMotor Motor;
        public TruckView View;
        public bool Missing;
        public WinchReadback? LastPublished;
        public long LastPublishMs;
        public ActionKind? Awaiting;
        public long IssuedMs;
        public Rig(TruckView view) { View = view; Motor = new(view.Truck); }
    }

    private ICrew crew = null!;
    private IWinchPort? port;
    private readonly List<IDisposable> subscriptions = new();
    private readonly Dictionary<Truck, Rig> rigs = new();
    private readonly HashSet<Truck> replaced = new();
    private readonly HashSet<(int Sender, uint Sequence)> commits = new();
    private readonly HashSet<ActionKind> pressed = new();
    private readonly WinchLever lever = new();
    private CrewState member;
    private Truck operated, lastClip;
    private bool suspended;
    private long sentMs;

    /// <summary>Log outgoing forward-tick buttons and owner readback to the local ICrew reporter.</summary>
    public bool Diagnostics { get; set; }

    public void Bind(ICrew instance)
    {
        if (subscriptions.Count != 0) throw new InvalidOperationException("WinchModule already bound");
        crew = instance ?? throw new ArgumentNullException(nameof(instance));
        port = (crew as IServiceProvider)?.GetService(typeof(IWinchPort)) as IWinchPort
            ?? NativeWinchPort.Discover(crew);
        subscriptions.Add(crew.On<Reset>(_ => Clear()));
        subscriptions.Add(crew.On<TruckView>(Track));
        subscriptions.Add(crew.On<MemberLeft>(left =>
        {
            if (rigs.Remove(left.Home, out var rig)) ForgetControl(rig);
            if (lastClip == left.Home) lastClip = default;
        }));
        subscriptions.Add(crew.On<CrewState>(s =>
        {
            if (s.Player != crew.Current.Me) return;
            member = s;
            if (s.Mode != Mode.Walking) lastClip = default;
        }));
        subscriptions.Add(crew.On<LocalPose>(p =>
        {
            if (p.Value.Player == crew.Current.Me && member.Mode == Mode.Walking)
                member = member with { Position = p.Value.Position };
        }));
        subscriptions.Add(crew.On<WinchReadback>(Observe));
        subscriptions.Add(crew.On<Control>(Assign));
        subscriptions.Add(crew.On<DriveWinch>(Drive));
        subscriptions.Add(crew.On<Input>(HandleInput));
        subscriptions.Add(crew.On<Decision>(Commit));
        subscriptions.Add(crew.On<Frame>(Tick));
    }

    private void Track(TruckView view)
    {
        if (view.Truck.Generation == 0 || replaced.Contains(view.Truck)) return;
        if (rigs.TryGetValue(view.Truck, out var known))
        {
            if (view.Driver == known.View.Driver) known.View = view;
            return;
        }
        foreach (var pair in rigs)
        {
            if (view.Truck.NetworkId != pair.Key.NetworkId && view.Driver != pair.Value.View.Driver) continue;
            if (pair.Key.Generation > view.Truck.Generation) return;
            ForgetControl(pair.Value);
            replaced.Add(pair.Key);
            rigs.Remove(pair.Key);
        }
        rigs.Add(view.Truck, new Rig(view));
    }

    private bool Owner(Rig rig) => rig.View.Driver == crew.Current.Me;
    private static bool Valid(WinchReadback value) =>
        value.Attached == (value.Cable != 0) && float.IsFinite(value.LengthM) && value.LengthM >= 0 &&
        float.IsFinite(value.NormalizedTension);

    private void Observe(WinchReadback value)
    {
        if (!Valid(value) || !rigs.TryGetValue(value.Truck, out var rig)) return;
        if (rig.Motor.Cable != value.Cable)
        {
            ForgetControl(rig);
            if (lastClip == value.Truck && value.Cable == 0) lastClip = default;
        }
        rig.Motor.Observe(value.Cable);
        if ((rig.Awaiting == ActionKind.Clip && value.Attached) ||
            (rig.Awaiting == ActionKind.Detach && !value.Attached))
        {
            crew.Report("Winch", $"{rig.Awaiting} readback on {value.Truck} after {crew.Current.NowMs - rig.IssuedMs} ms.");
            rig.Awaiting = null;
        }
    }

    private void ForgetControl(Rig rig)
    {
        if (operated == rig.View.Truck)
        {
            operated = default;
            lever.Cancel();
        }
        rig.Motor.Revoke();
    }

    private void CutControl(Rig rig)
    {
        var control = rig.Motor.Assignment;
        ForgetControl(rig);
        if (control.Grant != 0 && (Owner(rig) || control.Operator == crew.Current.Me))
            Send(control, ActionKind.Revoke);
    }

    private void Assign(Control value)
    {
        if (!rigs.TryGetValue(value.Truck, out var rig)) return;
        var before = rig.Motor.Assignment;
        if (!rig.Motor.Assign(value) || before == rig.Motor.Assignment) return;
        if (operated == value.Truck)
        {
            lever.Cancel();
            operated = default;
        }
        if (value.Grant == 0) return;
        if (suspended || rig.Missing) { CutControl(rig); return; }
        if (value.Operator != crew.Current.Me) return;
        if (rigs.TryGetValue(operated, out var previous)) CutControl(previous);
        operated = value.Truck;
    }

    private void Drive(DriveWinch value)
    {
        if (suspended || !rigs.TryGetValue(value.Truck, out var rig) || !Owner(rig)) return;
        if (Expired(rig, crew.Current.NowMs)) return;
        rig.Motor.Apply(value, crew.Current.NowMs);
    }

    private bool Expired(Rig rig, long nowMs)
    {
        if (rig.Motor.Motion == Direction.Neutral || nowMs < rig.Motor.DeadlineMs) return false;
        CutControl(rig);
        return true;
    }

    // A calls on a fresh outgoing sample only. During resimulation Fusion uses its saved input.
    public WinchButtons MergeInput(Truck truck, uint liveCable, WinchButtons original, long nowMs,
        bool driverOverride = false)
    {
        if (!rigs.TryGetValue(truck, out var rig) || !Owner(rig)) return original;
        var motor = rig.Motor;
        var previous = motor.Assignment;
        var buttons = motor.MergeInput(original, liveCable, nowMs, driverOverride);
        if (Diagnostics)
            crew.Report("Winch", $"t={nowMs} owner truck={truck.NetworkId}/{truck.Generation} cable={liveCable} grant={previous.Grant} input={original} output={buttons}");
        if (previous.Grant != 0 && motor.Assignment.Grant == 0)
        {
            ForgetControl(rig);
            Send(previous, ActionKind.Revoke);
        }
        return buttons;
    }

    private void Tick(Frame frame)
    {
        foreach (var rig in rigs.Values)
        {
            if (!Owner(rig)) continue;
            Expired(rig, frame.NowMs);
            if (port != null) Sample(rig, frame.NowMs);
            if (rig.Awaiting != null && frame.NowMs - rig.IssuedMs >= 2000)
            {
                crew.Report("Winch", $"{rig.Awaiting} unconfirmed on {rig.View.Truck}. No automatic retry.");
                rig.Awaiting = null;
            }
        }
        if (suspended || lever.Motion == Direction.Neutral || !rigs.TryGetValue(operated, out var active)) return;
        long elapsed = frame.NowMs - sentMs;
        if (elapsed >= WinchMotor.TimeoutMs) CutControl(active);
        else if (elapsed >= WinchMotor.RefreshMs) SendMotion(active);
    }

    private bool Sample(Rig rig, long nowMs)
    {
        Truck truck = rig.View.Truck;
        WinchReadback value = default;
        bool read = false;
        try { read = port!.TryRead(truck, out value) && value.Truck == truck && Valid(value); }
        catch (Exception ex) { if (!rig.Missing) crew.Report("Winch", ex.GetType().Name); }
        if (!read)
        {
            if (!rig.Missing) crew.Report("Winch", $"No valid readback for {truck}. Stopping delegation.");
            rig.Missing = true;
            rig.LastPublished = null;
            CutControl(rig);
            return false;
        }
        rig.Missing = false;
        Observe(value);
        if (rig.LastPublished is { } last && last.Cable == value.Cable &&
            last.Slipping == value.Slipping && last.Stalled == value.Stalled &&
            (last == value || nowMs - rig.LastPublishMs < WinchMotor.RefreshMs)) return true;
        rig.LastPublished = value;
        rig.LastPublishMs = nowMs;
        if (Diagnostics) crew.Report("Winch", $"t={nowMs} owner readback {value}");
        crew.Emit(value);
        return true;
    }

    private Rig? SelectRig()
    {
        if (member.Mode == Mode.Walking)
        {
            if (rigs.TryGetValue(lastClip, out var clip) && clip.Motor.Cable != 0) return clip;
            Rig? nearest = null;
            float best = float.PositiveInfinity;
            foreach (var candidate in rigs.Values)
            {
                if (candidate.Motor.Cable == 0) continue;
                Vec a = member.Position, b = candidate.View.Position;
                float x = a.X-b.X, y = a.Y-b.Y, z = a.Z-b.Z;
                float distance = x*x+y*y+z*z;
                if (distance < best) { best = distance; nearest = candidate; }
            }
            return nearest;
        }
        return rigs.GetValueOrDefault(member.Current);
    }

    private void HandleInput(Input input)
    {
        rigs.TryGetValue(operated, out var active);
        if (input.Kind is ActionKind.ReelIn or ActionKind.PayOut)
        {
            if (lever.Change(input, !suspended && active != null) && active != null) SendMotion(active);
            return;
        }
        if (input.Kind is not (ActionKind.RequestControl or ActionKind.Stop or ActionKind.Detach or ActionKind.Revoke))
            return;
        if (!input.Held) { pressed.Remove(input.Kind); return; }
        if (!pressed.Add(input.Kind) || suspended) return;
        var rig = active ?? SelectRig();
        if (rig == null || rig.Motor.Cable == 0 || rig.Missing) return;
        if (input.Kind == ActionKind.RequestControl)
        {
            if (active == null)
                crew.Emit(new Intent(input.Kind, rig.View.Truck, Cable: rig.Motor.Cable));
            return;
        }

        if (active == null && !Owner(rig)) return;
        var control = rig.Motor.Assignment;
        if (input.Kind == ActionKind.Detach)
        {
            ForgetControl(rig);
            crew.Emit(new Intent(input.Kind, rig.View.Truck, Ref: control.Grant, Cable: rig.Motor.Cable));
        }
        else if (input.Kind == ActionKind.Revoke || active == null) CutControl(rig);
        else
        {
            lever.Cancel();
            SendMotion(active);
        }
    }

    private void SendMotion(Rig rig)
    {
        sentMs = crew.Current.NowMs;
        Send(rig.Motor.Assignment, lever.Motion switch
        {
            Direction.In => ActionKind.ReelIn,
            Direction.Out => ActionKind.PayOut,
            _ => ActionKind.Stop
        });
    }

    private void Send(Control control, ActionKind action) =>
        crew.Emit(new Intent(action, control.Truck, Ref: control.Grant, Cable: control.Cable));

    private void Commit(Decision decision)
    {
        var request = decision.Request;
        var i = request.Intent;
        if (!decision.Accepted || request.Epoch != crew.Current.Epoch ||
            i.Kind is not (ActionKind.Clip or ActionKind.Detach) ||
            !commits.Add((request.Sender, request.Sequence))) return;
        if (i.Kind == ActionKind.Clip && request.Sender == crew.Current.Me) lastClip = i.Truck;
        if (suspended || port == null || !rigs.TryGetValue(i.Truck, out var rig) || !Owner(rig)) return;
        if (!Sample(rig, crew.Current.NowMs) || rig.Awaiting == i.Kind) return;
        bool issued;
        try
        {
            if (i.Kind == ActionKind.Clip)
            {
                if (rig.Motor.Cable != 0 || i.Target.Socket <= 0 ||
                    i.Target.Kind is not (TargetKind.Tree or TargetKind.Portable)) return;
                issued = port.TryClip(i.Truck, i.Target);
            }
            else
            {
                if (i.Cable == 0 || rig.Motor.Cable != i.Cable) return;
                ForgetControl(rig);
                issued = port.TryDetach(i.Truck, i.Cable);
            }
        }
        catch (Exception ex)
        {
            crew.Report("Winch", $"Native {i.Kind} failed ({ex.GetType().Name})");
            return;
        }
        if (issued)
        {
            rig.Awaiting = i.Kind;
            rig.IssuedMs = crew.Current.NowMs;
        }
        crew.Report("Winch", issued ? $"{i.Kind} issued for {i.Truck}, awaiting readback." :
            $"{i.Kind} unavailable for {i.Truck}.");
    }

    public void Suspend()
    {
        if (suspended) return;
        suspended = true;
        lever.Cancel();
        foreach (var rig in rigs.Values) CutControl(rig);
    }

    public void Resume() => suspended = false;

    private void Clear()
    {
        if (port is NativeWinchPort native) native.Clear();
        lever.Cancel();
        pressed.Clear();
        rigs.Clear();
        replaced.Clear();
        commits.Clear();
        member = default;
        operated = lastClip = default;
        sentMs = 0;
    }

    public void Dispose()
    {
        foreach (var sub in subscriptions) sub.Dispose();
        subscriptions.Clear();
        Clear();
        port = null;
        suspended = false;
    }
}
