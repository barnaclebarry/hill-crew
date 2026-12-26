#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

/// <summary>Session-local observer. Never invokes a port, input callback or command.</summary>
public sealed class Rigging : ILiveCheck
{
    // Read only Hill Crew's own cached driver state. Never dereference a native object.
    private static class Driver
    {
        private static readonly FieldInfo? rigs = typeof(WinchModule).GetField("rigs", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly Type? rig = typeof(WinchModule).GetNestedType("Rig", BindingFlags.NonPublic);
        private static readonly FieldInfo? motor = rig?.GetField("Motor");
        private static readonly FieldInfo? missing = rig?.GetField("Missing");
        private static readonly FieldInfo? published = rig?.GetField("LastPublished");
        private static readonly FieldInfo? awaiting = rig?.GetField("Awaiting");

        public static Snapshot? Read(WinchModule module, Truck truck)
        {
            if (rigs?.GetValue(module) is not IDictionary lookup || lookup[truck] is not { } value ||
                missing?.GetValue(value) is not false || motor?.GetValue(value) is not WinchMotor m ||
                published?.GetValue(value) is not WinchReadback w || w.Truck != truck ||
                m.Truck != truck || m.Cable != w.Cable || w.Attached != (w.Cable != 0)) return null;
            return new(w, m.Assignment, m.Motion, m.DeadlineMs, (ActionKind?)awaiting?.GetValue(value));
        }
    }

    private readonly record struct Snapshot(WinchReadback Cable, Control Grant, Direction Motion, long Deadline, ActionKind? Awaiting);
    private readonly List<IDisposable> subscriptions = new();
    private readonly HashSet<string> reported = new();
    private readonly Dictionary<int, Target> hooks = new();
    private readonly Dictionary<int, uint> hookSequence = new();
    private ICrew bus = null!;
    private WinchModule winch = null!;
    private HookModule lines = null!;
    private Action<string, bool, string> report = null!;
    private Func<int?> samples = null!;
    private Truck owner;
    private Target? held;
    private Truck carrying;
    private bool cancelPressed;
    private (Request Request, long At, bool Consented)? issued;
    private Pending? consent;
    private bool approved;
    private Control grant;
    private Movement? moving;

    private sealed class Movement
    {
        public Control Grant;
        public Direction Direction;
        public long Deadline;
        public int StartSample;
        public float StartLength;
        public bool Moved;
        public bool KeyUp;
        public bool Override;
        public Rest? Hold;
        public int? OverdueSample;
    }

    private sealed class Rest
    {
        public int Sample;
        public float Length;
        public long Start, StableSince;
        public bool Retired, StopAccepted, RevokeAccepted;
    }

    public void Bind(GameSession session, ICrew bus, Action<string, bool, string> report) =>
        Observe(bus, session.Host.Module<HookModule>(), session.Host.Module<WinchModule>(),
            () => session.MotorBound && !session.Paused ? session.Samples : null, report);

    internal void Observe(ICrew crew, HookModule hooksModule, WinchModule winchModule,
        Func<int?> freshSamples, Action<string, bool, string> output)
    {
        if (subscriptions.Count != 0) throw new InvalidOperationException("Observer already bound");
        bus = crew;
        report = output;
        lines = hooksModule;
        winch = winchModule;
        samples = freshSamples;
        subscriptions.Add(bus.On<TruckView>(Track));
        subscriptions.Add(bus.On<TruckLost>(v => Lost(v.Truck)));
        subscriptions.Add(bus.On<MemberLeft>(l =>
        {
            Lost(l.Home);
            if (issued?.Request.Sender == l.Player) issued = null;
            if (consent?.Request.Sender == l.Player) consent = null;
            hooks.Remove(l.Player);
            hookSequence.Remove(l.Player);
        }));
        subscriptions.Add(bus.On<Input>(InputEdge));
        subscriptions.Add(bus.On<Pending>(Prompt));
        subscriptions.Add(bus.On<Control>(ControlChanged));
        subscriptions.Add(bus.On<DriveWinch>(Drive));
        subscriptions.Add(bus.On<Decision>(Decided));
        subscriptions.Add(bus.On<WinchReadback>(Readback));
        subscriptions.Add(bus.On<Reset>(_ => Dispose()));
    }

    private void Mark(string id, string detail, bool pass = true)
    {
        if (reported.Add(id)) report(id, pass, detail);
    }

    private void Track(TruckView view)
    {
        if (view.Driver != bus.Current.Me || view.Truck.Generation == 0 || view.Truck == owner) return;
        if (owner.Generation != 0)
        {
            if (view.Truck.Generation < owner.Generation) return;
            Lost(owner);
        }
        owner = view.Truck;
    }

    private void Lost(Truck truck)
    {
        if (truck == carrying) ClearHand();
        if (truck != owner) return;
        owner = default;
        hooks.Clear();
        issued = null;
        consent = null;
        approved = false;
        grant = default;
        moving = null;
    }

    private void ClearHand()
    {
        carrying = default;
        held = null;
        cancelPressed = false;
    }

    private void InputEdge(Input input)
    {
        if (input is { Kind: ActionKind.CancelHook, Held: true } && held.HasValue) cancelPressed = true;
        if (moving is not { Hold: null } run) return;
        if (input is { Kind: ActionKind.Revoke, Held: true }) run.Override = true;
        if (run.Grant.Operator == bus.Current.Me && !input.Held &&
            input.Kind == (run.Direction == Direction.In ? ActionKind.ReelIn : ActionKind.PayOut)) run.KeyUp = true;
    }

    private void Prompt(Pending pending)
    {
        var r = pending.Request;
        var i = r.Intent;
        if (pending.Id == 0 || r.Epoch != bus.Current.Epoch || r.Sender == bus.Current.Me ||
            i.Truck != owner || i.Kind is not (ActionKind.RequestControl or ActionKind.Clip) ||
            (i.Kind == ActionKind.RequestControl && i.Cable == 0) ||
            Driver.Read(winch,owner)?.Cable.Cable != i.Cable) return;
        consent = pending;
        approved = false;
    }

    private void MotorDecision(Request r, bool accepted)
    {
        var i = r.Intent;
        if (consent is { } p)
        {
            if (i.Kind is ActionKind.Approve or ActionKind.Deny && i.Ref == p.Id && r.Sender == bus.Current.Me)
            {
                approved = accepted && i.Kind == ActionKind.Approve;
                if (!approved) consent = null;
            }
            else if (p.Request == r)
            {
                if (i.Kind == ActionKind.RequestControl && approved && accepted && grant.Grant != 0 && grant.Operator == r.Sender &&
                    grant.Cable == i.Cable && Driver.Read(winch,owner)?.Grant == grant)
                    Mark("rig-driver-consent", "Remote request, driver approval and matching active cable grant");
                consent = null;
            }
        }
        if (!accepted || moving is not { Hold: { } hold } run ||
            i.Ref != run.Grant.Grant || i.Cable != run.Grant.Cable) return;
        if (i.Kind == ActionKind.Stop && r.Sender == run.Grant.Operator) hold.StopAccepted = true;
        if (i.Kind == ActionKind.Revoke && r.Sender == bus.Current.Me) hold.RevokeAccepted = true;
    }

    private void ControlChanged(Control value)
    {
        if (value.Truck != owner || owner.Generation == 0) return;
        if (value.Grant != 0)
        {
            if (value == grant) return;
            moving = null;
            grant = Driver.Read(winch,owner)?.Grant == value ? value : default;
        }
        else if (grant.Grant != 0 && value.Cable == grant.Cable)
        {
            if (moving is { Moved: true } run)
            {
                BeginRest(run);
                if (run.Hold != null) run.Hold.Retired = true;
            }
            grant = default;
        }
    }

    private void Drive(DriveWinch pulse)
    {
        if (pulse.Truck != owner || pulse.Grant == 0 || pulse.Grant != grant.Grant || pulse.Cable != grant.Cable) return;
        if (pulse.Direction == Direction.Neutral)
        {
            if (moving is { Moved: true } previous) BeginRest(previous);
            return;
        }
        if (samples() is not int sample || Driver.Read(winch,owner) is not { } s ||
            s.Grant != grant || s.Motion != pulse.Direction || s.Deadline <= bus.Current.NowMs) return;
        if (moving == null || moving.Hold != null || moving.Direction != pulse.Direction)
            moving = new Movement { Grant = grant, Direction = s.Motion, StartSample = sample, StartLength = s.Cable.LengthM };
        moving.Deadline = s.Deadline;
    }

    private void BeginRest(Movement run)
    {
        if (run.Hold != null || samples() is not int sample || Driver.Read(winch,owner) is not { } s ||
            s.Cable.Cable != run.Grant.Cable || s.Motion != Direction.Neutral) return;
        run.Hold = new Rest { Sample = sample, Length = s.Cable.LengthM, Start = bus.Current.NowMs, StableSince = bus.Current.NowMs };
    }

    private void CheckLength(Snapshot state)
    {
        if (grant.Cable != state.Cable.Cable) grant = default;
        if (consent is { } p && p.Request.Intent.Cable != state.Cable.Cable) consent = null;
        if (moving is not { } run) return;
        if (state.Cable.Cable != run.Grant.Cable) { moving = null; return; }
        if (run.Hold is { } hold)
        {
            if (Math.Abs(state.Cable.LengthM - hold.Length) > .02f)
            {
                hold.Length = state.Cable.LengthM;
                hold.StableSince = bus.Current.NowMs;
            }
            return;
        }
        if (run.Moved || samples() is not int sample || sample <= run.StartSample ||
            state.Motion != run.Direction || state.Grant != run.Grant || bus.Current.NowMs >= run.Deadline ||
            state.Cable.Slipping || state.Cable.Stalled) return;
        bool reel = run.Direction == Direction.In;
        float metres = (state.Cable.LengthM - run.StartLength) * (reel ? -1 : 1);
        if (metres < .02f) return;
        run.Moved = true;
        Mark(reel ? "rig-reel-in" : "rig-pay-out",
            FormattableString.Invariant($"Fresh driver sample and {(reel ? "shorter" : "longer")} cable by {metres:G4} m"));
    }

    private void CheckRest(long now)
    {
        if (moving is not { Moved: true } run) return;
        if (samples() is not int sample || Driver.Read(winch,owner) is not { } state ||
            state.Cable.Cable != run.Grant.Cable) { moving = null; return; }
        if (run.Hold is not { } hold)
        {
            if (now < run.Deadline || state.Grant != run.Grant || state.Motion == Direction.Neutral) return;
            run.OverdueSample ??= sample;
            if (sample > run.OverdueSample && now - run.Deadline > WinchMotor.RefreshMs)
                Mark("rig-timeout", "Expired grant still powers the same motor after a fresh driver sample", false);
            return;
        }
        if (now - hold.Start > 1500 || state.Motion != Direction.Neutral) { moving = null; return; }
        if (sample <= hold.Sample || now - hold.StableSince < 250) return;
        if (hold.Retired && state.Grant.Grant == 0)
        {
            if (run.Override && hold.RevokeAccepted)
                Mark("rig-revoke", "Driver revoke accepted, grant retired, neutral with cable retained");
            else if (!run.Override && !hold.StopAccepted && hold.Start >= run.Deadline &&
                hold.Start - run.Deadline <= WinchMotor.RefreshMs)
                Mark("rig-timeout", $"Grant retired and neutral {hold.Start - run.Deadline} ms after local deadline");
        }
        else if (hold.StopAccepted && state.Grant == run.Grant)
        {
            Mark("rig-stop", "Stop accepted, neutral and stable length for 250 ms on same grant");
            if (run.KeyUp) Mark("rig-key-release", "Local direction key up followed by confirmed stop without detaching");
        }
    }

    private void Decided(Decision decision)
    {
        var r = decision.Request;
        var i = r.Intent;
        if (r.Epoch != bus.Current.Epoch || r.Sequence == 0 || i.Truck.Generation == 0) return;
        bool consented = approved && consent?.Request == r;
        if (i.Truck == owner) MotorDecision(r, decision.Accepted);
        if (i.Kind is ActionKind.TakeHook or ActionKind.Clip or ActionKind.CancelHook)
        {
            if (hookSequence.TryGetValue(r.Sender, out uint last) && unchecked((int)(r.Sequence - last)) <= 0) return;
            hookSequence[r.Sender] = r.Sequence;
        }
        if (!decision.Accepted) return;
        bool local = r.Sender == bus.Current.Me;
        switch (i.Kind)
        {
            case ActionKind.TakeHook when i.Target is { Kind: TargetKind.None, Socket: > 0 }:
                if (i.Truck == owner) hooks[r.Sender] = i.Target;
                if (local && lines.Preview is { } line && line.Hand.Player == r.Sender &&
                    line.Socket.Truck == i.Truck && line.Socket.Index == i.Target.Socket)
                {
                    carrying = i.Truck;
                    held = i.Target;
                    cancelPressed = false;
                    Mark("rig-pickup", "Approved pickup and matching hand-to-socket preview");
                }
                break;
            case ActionKind.CancelHook:
                if (i.Truck == owner) hooks.Remove(r.Sender);
                if (issued is { Request.Intent.Kind: ActionKind.Clip } clip &&
                    clip.Request.Sender == r.Sender && clip.Request.Intent.Truck == i.Truck) issued = null;
                if (local && i.Truck == carrying)
                {
                    if (cancelPressed && held.HasValue && lines.Preview == null)
                        Mark("rig-cancel", "Manual cancel approved and carried preview cleared");
                    ClearHand();
                }
                break;
            case ActionKind.Clip when i.Truck == owner &&
                hooks.TryGetValue(r.Sender, out var from) && from.Socket == i.Target.Socket &&
                (i.Target is { Kind: TargetKind.Tree, ObjectId: 0 } or { Kind: TargetKind.Portable, ObjectId: > 0 }):
                if (Driver.Read(winch, owner) is { Awaiting: ActionKind.Clip, Cable.Attached: false })
                    issued ??= (r, bus.Current.NowMs, consented);
                break;
            case ActionKind.Detach when i.Truck == owner && i.Cable != 0:
                if (Driver.Read(winch, owner) is { Awaiting: ActionKind.Detach } state && state.Cable.Cable == i.Cable)
                    issued ??= (r, bus.Current.NowMs, false);
                break;
        }
    }

    private void Readback(WinchReadback value)
    {
        if (value.Truck == carrying && value.Attached) ClearHand();
        if (value.Truck != owner || Driver.Read(winch, owner) is not { } state || value != state.Cable) return;
        CheckLength(state);
        if (value.Attached) hooks.Clear();
        if (issued is not { } pending) return;
        long lag = bus.Current.NowMs - pending.At;
        if (lag is < 0 or > 2000) { issued = null; return; }
        var action = pending.Request.Intent;
        if (action.Kind == ActionKind.Clip && value.Attached)
        {
            string id = action.Target.Kind == TargetKind.Portable ? "rig-clip-portable" : "rig-clip-tree";
            Mark(id, $"Selected matching hook and observed new cable in {lag} ms");
            if (pending.Consented)
                Mark("rig-clip-consent", "Remote clip request, driver approval and new cable readback");
            issued = null;
        }
        else if (action.Kind == ActionKind.Detach && value.Cable != action.Cable)
        {
            if (!value.Attached) Mark("rig-detach", $"Issued release and observed detached cable in {lag} ms");
            issued = null;
        }
    }

    public void Tick(long nowMs)
    {
        if (issued is { } p && nowMs - p.At > 2000) issued = null;
        CheckRest(nowMs);
    }

    public void Dispose()
    {
        foreach (var sub in subscriptions) sub.Dispose();
        subscriptions.Clear();
        reported.Clear();
        hookSequence.Clear();
        Lost(owner);
        ClearHand();
    }
}
