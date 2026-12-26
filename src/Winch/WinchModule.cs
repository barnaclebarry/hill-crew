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
    private const int AttachedRefreshMs = 1000;
    private readonly record struct ReleasePulse(int Sender, uint Cable, Mode Mode);

    private sealed class Rig
    {
        public readonly WinchMotor Motor;
        public TruckView View;
        public bool Missing;
        public WinchReadback? LastPublished;
        public long LastPublishMs;
        public long StartedMs;
        public ActionKind? Awaiting;
        public long IssuedMs;
        public long DetachingUntil;
        public ReleasePulse? PendingRelease;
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
    private Intent? starting;
    private bool suspended;
    private long sentMs;

    /// <summary>Log outgoing forward-tick buttons and owner readback to the local ICrew reporter.</summary>
    public bool Diagnostics { get; set; }

    /// <summary>The truck targeted by the local winch controls, or default when no rig is selected.</summary>
    public Truck SelectedTruck => InputRig()?.View.Truck ?? default;
    public int SelectedDriver => InputRig()?.View.Driver ?? 0;

    // A detach can arrive without any active stroke. Only the input owner
    // with a queued peer request can use the paired window's passive relay.
    public bool HasPendingPeerRelease(Truck truck) =>
        !suspended && rigs.TryGetValue(truck, out var rig) && Owner(rig) &&
        rig.PendingRelease is { } pulse && pulse.Sender != crew.Current.Me;

    private static void CancelRelease(Rig rig)
    {
        if (rig.PendingRelease == null) return;
        rig.PendingRelease = null;
        rig.Awaiting = null;
        rig.DetachingUntil = 0;
    }

    public void Bind(ICrew instance)
    {
        if (subscriptions.Count != 0) throw new InvalidOperationException("WinchModule already bound");
        crew = instance ?? throw new ArgumentNullException(nameof(instance));
        port = (crew as IServiceProvider)?.GetService(typeof(IWinchPort)) as IWinchPort
            ?? NativeWinchPort.Discover(crew);
        subscriptions.Add(crew.On<Reset>(_ => Clear()));
        subscriptions.Add(crew.On<TruckView>(Track));
        subscriptions.Add(crew.On<TruckLost>(lost => Remove(lost.Truck)));
        subscriptions.Add(crew.On<MemberLeft>(left =>
        {
            Remove(left.Home);
            foreach (var rig in rigs.Values)
            {
                if (rig.PendingRelease?.Sender == left.Player) CancelRelease(rig);
                if (rig.Motor.Assignment.Operator == left.Player) CutControl(rig);
            }
        }));
        subscriptions.Add(crew.On<CrewState>(s =>
        {
            if (s.Player != crew.Current.Me) return;
            if (member.Player == s.Player && (member.Mode != s.Mode || member.Home != s.Home ||
                member.Current != s.Current || member.Seat != s.Seat))
            {
                foreach (var rig in rigs.Values) CancelRelease(rig);
                Release();
            }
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

    private void Remove(Truck truck)
    {
        if (rigs.Remove(truck, out var rig)) ForgetControl(rig);
        if (lastClip == truck) lastClip = default;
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
            CancelRelease(rig);
            ForgetControl(rig);
            rig.DetachingUntil = 0;
            if (lastClip == value.Truck && rig.Motor.Cable != 0) lastClip = default;
        }
        rig.Motor.Observe(value.Cable);
        if ((rig.Awaiting == ActionKind.Clip && value.Attached &&
             (port is not NativeWinchPort native || native.MatchesClip(value.Truck, value.Cable))) ||
            (rig.Awaiting == ActionKind.Detach && !value.Attached))
        {
            crew.Report("Winch", $"{rig.Awaiting} readback on {value.Truck} after {crew.Current.NowMs - rig.IssuedMs} ms.");
            rig.Awaiting = null;
        }
    }

    private void ForgetControl(Rig rig)
    {
        if (starting?.Truck == rig.View.Truck)
        {
            starting = null;
            lever.Cancel();
        }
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
        rig.StartedMs = crew.Current.NowMs;
        if (suspended || rig.Missing || rig.DetachingUntil > crew.Current.NowMs) { CutControl(rig); return; }
        if (value.Operator != crew.Current.Me)
        {
            // Another press won the race. A local key-up must not stop it.
            if (starting?.Truck == value.Truck)
            {
                starting = null;
                lever.Cancel();
            }
            return;
        }
        // A reply can race a key-up, focus change or rejected operation. A token
        // alone never starts a held direction or chooses a different cable.
        if (starting is not Intent press || press.Truck != value.Truck || press.Cable != value.Cable ||
            lever.Motion == Direction.Neutral || crew.Current.NowMs - sentMs >= WinchMotor.TimeoutMs)
        {
            CutControl(rig);
            return;
        }
        starting = null;
        operated = value.Truck;
    }

    private void Drive(DriveWinch value)
    {
        if (suspended || !rigs.TryGetValue(value.Truck, out var rig) || !Owner(rig)) return;
        if (Expired(rig, crew.Current.NowMs)) return;
        if (rig.Motor.Apply(value, crew.Current.NowMs) && value.Direction == Direction.Neutral &&
            operated == value.Truck) ForgetControl(rig);
    }

    private bool Expired(Rig rig, long nowMs)
    {
        if (rig.Motor.Assignment.Grant == 0) return false;
        if (rig.Motor.Motion == Direction.Neutral ?
            nowMs - rig.StartedMs < WinchMotor.TimeoutMs : nowMs < rig.Motor.DeadlineMs) return false;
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
            if (rig.PendingRelease.HasValue && frame.NowMs - rig.IssuedMs is < 0 or >= WinchMotor.TimeoutMs)
                CancelRelease(rig);
            Expired(rig, frame.NowMs);
            if (port != null) Sample(rig, frame.NowMs);
            if (rig.Awaiting != null && frame.NowMs - rig.IssuedMs >= 2000)
            {
                crew.Report("Winch", $"{rig.Awaiting} unconfirmed on {rig.View.Truck}. No automatic retry.");
                rig.Awaiting = null;
            }
        }
        long elapsed = frame.NowMs - sentMs;
        if (starting != null && elapsed >= WinchMotor.TimeoutMs)
        {
            Release();
            starting = null;
        }
        if (suspended || lever.Motion == Direction.Neutral || !rigs.TryGetValue(operated, out var active)) return;
        if (elapsed >= WinchMotor.TimeoutMs) CutControl(active);
        else if (elapsed >= WinchMotor.RefreshMs)
        {
            sentMs = frame.NowMs;
            Send(active.Motor.Assignment, lever.Motion == Direction.In ? ActionKind.ReelIn : ActionKind.PayOut);
        }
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
            if (!rig.Missing) crew.Report("Winch", $"No valid readback for {truck}. Stopping the winch.");
            rig.Missing = true;
            rig.LastPublished = null;
            CancelRelease(rig);
            CutControl(rig);
            return false;
        }
        rig.Missing = false;
        Observe(value);
        if (rig.LastPublished is { } last && last.Cable == value.Cable &&
            last.Slipping == value.Slipping && last.Stalled == value.Stalled)
        {
            long elapsed = nowMs - rig.LastPublishMs;
            if (elapsed < WinchMotor.RefreshMs) return true;
            // A joining peer can receive the first snapshot before discovering the truck.
            // Repeat only fresh owner observations of an attached cable.
            if (last == value && (!value.Attached || elapsed < AttachedRefreshMs)) return true;
        }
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
            Rig? nearest = null;
            float best = float.PositiveInfinity;
            foreach (var candidate in rigs.Values)
            {
                if (candidate.Motor.Cable == 0) continue;
                Vec a = member.Position, b = candidate.View.Position;
                float x = a.X-b.X, y = a.Y-b.Y, z = a.Z-b.Z;
                float distance = x*x+y*y+z*z;
                if (!float.IsFinite(distance) || distance > WinchReadback.MaxOperatorDistanceM * WinchReadback.MaxOperatorDistanceM) continue;
                if (candidate.View.Truck == lastClip) return candidate;
                if (distance < best) { best = distance; nearest = candidate; }
            }
            return nearest;
        }
        return rigs.GetValueOrDefault(member.Current);
    }

    private Rig? InputRig() => rigs.GetValueOrDefault(starting?.Truck ?? operated) ?? SelectRig();

    private void HandleInput(Input input)
    {
        if (input.Kind is ActionKind.ReelIn or ActionKind.PayOut)
        {
            var target = InputRig();
            bool ready = !suspended && target != null && target.Motor.Cable != 0 && !target.Missing &&
                (target.Motor.Assignment.Grant == 0 || operated == target.View.Truck) &&
                target.DetachingUntil <= crew.Current.NowMs && starting?.Kind != ActionKind.Stop;
            if (!lever.Change(input, ready)) return;
            if (lever.Motion == Direction.Neutral) { Release(); return; }
            // One leading edge. All subsequent refreshes require the matching
            // token returned by the host, even for a local driver in solo.
            var first = new Intent(input.Kind, target!.View.Truck, Cable: target.Motor.Cable);
            starting = first;
            sentMs = crew.Current.NowMs;
            crew.Emit(first);
            return;
        }
        if (input.Kind is not (ActionKind.Stop or ActionKind.Detach)) return;
        if (!input.Held) { pressed.Remove(input.Kind); return; }
        if (!pressed.Add(input.Kind) || suspended) return;
        if (input.Kind == ActionKind.Stop && (starting != null || operated != default))
        {
            Release();
            return;
        }
        var rig = InputRig();
        if (rig == null || rig.Motor.Cable == 0 || rig.Missing || rig.DetachingUntil > crew.Current.NowMs) return;
        var control = rig.Motor.Assignment;
        if (input.Kind == ActionKind.Detach) rig.DetachingUntil = crew.Current.NowMs + 2000;
        if (Owner(rig) || control.Operator == crew.Current.Me || starting?.Truck == rig.View.Truck)
            ForgetControl(rig);
        crew.Emit(new Intent(input.Kind, rig.View.Truck, Ref: control.Grant, Cable: rig.Motor.Cable));
    }

    private void Release()
    {
        lever.Cancel();
        if (starting is { } first)
        {
            if (first.Kind == ActionKind.Stop) return;
            // Keep the cancelled edge until its reply or timeout so a delayed
            // token cannot be mistaken for a new press on the same cable.
            var stop = first with { Kind = ActionKind.Stop };
            starting = stop;
            crew.Emit(stop);
            return;
        }
        if (!rigs.TryGetValue(operated, out var rig)) return;
        var control = rig.Motor.Assignment;
        ForgetControl(rig);
        if (control.Grant != 0 && control.Operator == crew.Current.Me) Send(control, ActionKind.Stop);
    }

    private void Send(Control control, ActionKind action) =>
        crew.Emit(new Intent(action, control.Truck, Ref: control.Grant, Cable: control.Cable));

    private void Commit(Decision decision)
    {
        var request = decision.Request;
        var i = request.Intent;
        if (request.Epoch != crew.Current.Epoch || request.Sequence == 0) return;
        if (request.Sender == crew.Current.Me)
        {
            if (starting == i && (!decision.Accepted || i.Kind == ActionKind.Stop))
            {
                starting = null;
                lever.Cancel();
            }
            if (!decision.Accepted && rigs.TryGetValue(i.Truck, out var target) && target.Motor.Cable == i.Cable)
            {
                if (i.Kind == ActionKind.Detach) target.DetachingUntil = 0;
                if (i.Kind is ActionKind.ReelIn or ActionKind.PayOut && i.Ref != 0 &&
                    i.Ref == target.Motor.Assignment.Grant && operated == i.Truck) ForgetControl(target);
            }
        }
        if (!decision.Accepted || i.Kind is not (ActionKind.Clip or ActionKind.Detach) ||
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
                issued = port is NativeWinchPort native ? native.TryClip(request) : port.TryClip(i.Truck, i.Target);
            }
            else
            {
                if (i.Cable == 0 || rig.Motor.Cable != i.Cable) return;
                if (port is NativeWinchPort && (member.Player != crew.Current.Me || member.Home != i.Truck)) return;
                rig.DetachingUntil = crew.Current.NowMs + 2000;
                ForgetControl(rig);
                issued = port.TryDetach(i.Truck, i.Cable);
                if (issued && port is NativeWinchPort)
                    rig.PendingRelease = new ReleasePulse(request.Sender, i.Cable, member.Mode);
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
        crew.Report("Winch", rig.PendingRelease.HasValue ? $"Detach queued for {i.Truck}." :
            issued ? $"{i.Kind} issued for {i.Truck}, awaiting readback." :
            $"{i.Kind} unavailable for {i.Truck}.");
    }

    public void Suspend()
    {
        if (suspended) return;
        suspended = true;
        Release();
        foreach (var rig in rigs.Values)
        {
            CancelRelease(rig);
            CutControl(rig);
        }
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
        starting = null;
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
