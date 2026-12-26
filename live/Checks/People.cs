#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

/// <summary>Observes a single game-thread session. No commands, patches, or writes to game objects.</summary>
public sealed class PeopleCheck : ILiveCheck
{
    private readonly List<IDisposable> subscriptions = new();
    private readonly Dictionary<string, bool> results = new();
    private readonly Dictionary<Truck, TruckView> trucks = new();
    private readonly Dictionary<(Truck, int), SeatPose> seats = new();
    private readonly Dictionary<int, Hand> hands = new();
    private readonly Dictionary<int, CrewState> actors = new();
    private Action<string, bool, string> report = null!;
    private GameSession session = null!;
    private WalkerModule walker = null!;
    private SeatModule control = null!;
    private ICrew bus = null!;
    private int me;
    private uint epoch;
    private bool ended, away;
    private Pose? pose;
    private long observationAt = -1, evaluatedAt = -1;
    private int bodyMismatch;
    private long Now => bus.Current.NowMs;
    private bool Self(out CrewState s) => actors.TryGetValue(me, out s);
    private static bool Valid(Vec p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    private static Vector3 Point(Vec p) => new(p.X,p.Y,p.Z);
    private static float Distance(Vec a, Vec b) => Vector3.Distance(Point(a), Point(b));
    private static bool SameSeat(CrewState a, CrewState b) => a.Home == b.Home && a.Mode == b.Mode &&
        a.Current == b.Current && a.Seat == b.Seat;

    private sealed class Attempt
    {
        public ActionKind Kind;
        public CrewState From;
        public long At;
        public ExitCheck? Safety;
        public Intent? Sent;
        public bool Accepted, Transition;
    }

    private Attempt? attempt;
    private readonly Dictionary<ActionKind,uint> lastDecision = new();
    private Vec start, previous;
    private long first, latest = -1;
    private int steps;
    private sealed class Invitation
    {
        public Pending Pending;
        public long At, Pressed, AcceptedAt;
        public ActionKind? Button;
        public Intent? Reply;
        public bool Acknowledged, Granted;
    }
    private Invitation? invitation;
    private uint lastPrompt;
    private bool boarded;
    private int baselineSamples, followFrames;
    private long followAt = -1, followStart;
    private Vec origin, priorTruck, priorSeat;

    public void Bind(GameSession session, ICrew bus, Action<string, bool, string> report)
    {
        if (ended || this.bus != null) throw new InvalidOperationException("People check is single-use.");
        this.session = session;
        this.bus = bus;
        this.report = report;
        me = bus.Current.Me;
        epoch = bus.Current.Epoch;
        walker = session.Host.Module<WalkerModule>();
        control = session.Host.Module<SeatModule>();
        // The first Driving event often precedes the lab joining the session. Read only our
        // own cached state once. A snapshot never counts as an observed transition.
        if (typeof(GameSession).GetField("self", BindingFlags.Instance | BindingFlags.NonPublic)?
            .GetValue(session) is CrewState initial && initial.Player == me) State(initial);
        Listen<CrewState>(State);
        Listen<TruckView>(v => { Fresh(); trucks[v.Truck] = v; });
        Listen<SeatPose>(s => { Fresh(); seats[(s.Truck, s.Seat)] = s; });
        Listen<Hand>(h => { Fresh(); hands[h.Player] = h; });
        Listen<LocalPose>(p => { Fresh(); if (p.Value.Player == me) pose = p.Value; });
        Listen<MemberLeft>(m =>
        {
            if (invitation?.Pending.Request.Sender == m.Player) invitation = null;
            if (actors.TryGetValue(m.Player, out var s) && s.Home == m.Home)
            {
                actors.Remove(m.Player);
                if (m.Player == me) { attempt = null; away = boarded = false; }
            }
        });
        Listen<TruckLost>(lost => trucks.Remove(lost.Truck));
        Listen<Pending>(Prompt);
        Listen<Input>(Press);
        Listen<ExitCheck>(Safety);
        Listen<Intent>(Sent);
        Listen<Decision>(Decided);
        Listen<Reset>(ResetSession);
    }

    private void Listen<T>(Action<T> action) => subscriptions.Add(bus.On(action));

    private void Mark(string id, bool pass, string detail)
    {
        // One pass at most. A later contradiction can downgrade it once, never the reverse.
        if (results.TryGetValue(id, out bool prior) && (!prior || pass)) return;
        results[id] = pass;
        report(id, pass, detail);
    }

    private void Fresh()
    {
        if (observationAt == Now) return;
        observationAt = Now;
        trucks.Clear();
        hands.Clear();
        seats.Clear();
        pose = null;
    }

    private void State(CrewState s)
    {
        if (s.Home.Generation == 0 || !Valid(s.Position) || s.Mode switch
            {
                Mode.Driving => s.Current != s.Home || s.Seat != 0,
                Mode.Riding => s.Current.Generation == 0 || s.Current == s.Home || s.Seat != 1,
                Mode.Walking => s.Seat != -1,
                _ => true
            }) return;
        bool changed = !actors.TryGetValue(s.Player, out var prior) || !SameSeat(prior,s);
        actors[s.Player] = s;
        if (!changed) return;
        hands.Remove(s.Player);
        if (s.Player != me) return;
        pose = null;
        latest = -1;
        bodyMismatch = 0;
        away = false;
        boarded = false;
        followAt = -1;
        if (s.Mode != Mode.Driving) invitation = null;
        if (attempt is { } a)
        {
            if (a.Safety is { Safe: false } && Now - a.At <= 1000 && s.Mode == Mode.Walking &&
                s.Home == a.From.Home && s.Current == a.From.Current)
                Mark("people-blocked-exit", false, "Entered walking state after unsafe exit check");
            if (!SameSeat(a.From,prior) || a.Sent == null || a.From.Home != s.Home)
                attempt = null;
            else a.Transition = true;
        }
    }

    private void Press(Input input)
    {
        if (!input.Held || session.Paused || !Self(out var s)) return;
        if (input.Kind is ActionKind.Approve or ActionKind.Deny && invitation is { Reply: null } prompt)
        {
            prompt.Pressed = Now;
            prompt.Button = input.Kind;
        }
        if ((input.Kind == ActionKind.Exit && s.Mode != Mode.Walking) ||
            (input.Kind == ActionKind.ReturnHome && s.Mode != Mode.Driving) ||
            (input.Kind == ActionKind.Board && s.Mode != Mode.Riding))
            attempt = new Attempt { Kind = input.Kind, From = s, At = Now };
    }

    private void Safety(ExitCheck check)
    {
        if (attempt is { Kind: ActionKind.Exit, Safety: null } a && a.At == Now &&
            check.Truck == a.From.Current && check.Seat == a.From.Seat)
            a.Safety = check;
    }

    private void Sent(Intent i)
    {
        if (invitation is { Reply: null } prompt && prompt.Pressed == Now && prompt.Button == i.Kind &&
            i.Truck == prompt.Pending.Request.Intent.Truck && i.Ref == prompt.Pending.Id &&
            Now - prompt.At < 10000) prompt.Reply = i;
        if (attempt is not { } a || i.Kind != a.Kind || Now != a.At || a.Sent.HasValue) return;
        if (i.Kind == ActionKind.Exit)
        {
            if (i.Truck != a.From.Current || i.Seat != a.From.Seat || a.Safety is not ExitCheck e) return;
            if (!e.Safe)
            {
                Mark("people-blocked-exit", false, "Unsafe exit submitted");
                attempt = null;
                return;
            }
            if (!Valid(e.Ground) || e.Ground != i.Target.World) return;
        }
        if (i.Kind == ActionKind.ReturnHome && i.Truck != a.From.Home) return;
        if (i.Kind == ActionKind.Board && (i.Truck.Generation == 0 || i.Seat != (i.Truck == a.From.Home ? 0 : 1))) return;
        a.Sent = i;
    }

    private void Decided(Decision d)
    {
        var r = d.Request;
        if (r.Epoch != epoch || r.Sequence == 0) return;
        if (invitation is { } pending && pending.Pending.Request == r && pending.Reply.HasValue)
            pending.Granted = d.Accepted;
        if (r.Sender != me || r.Sequence <= lastDecision.GetValueOrDefault(r.Intent.Kind)) return;
        lastDecision[r.Intent.Kind] = r.Sequence;
        if (invitation is { } prompt && prompt.Reply == r.Intent)
        {
            prompt.Acknowledged = d.Accepted;
            prompt.AcceptedAt = Now;
            if (!d.Accepted) invitation = null;
        }
        if (attempt is not { } a || a.Sent != r.Intent || Now - a.At > 12000) return;
        if (!d.Accepted) { attempt = null; return; }
        a.Accepted = true;
    }

    private void Prompt(Pending p)
    {
        var r = p.Request;
        if (p.Id <= lastPrompt || r.Epoch != epoch || r.Sequence == 0 || r.Sender == me ||
            control.Prompt != p || !Self(out var self) || self.Mode != Mode.Driving ||
            r.Intent.Truck != self.Home) return;
        lastPrompt = p.Id;
        invitation = r.Intent is { Kind: ActionKind.Board, Seat: 1 }
            ? new Invitation { Pending = p, At = Now } : null;
    }

    private void Driver(CrewState self)
    {
        if (invitation is not { } p) return;
        if (Now - p.At > 12000) { invitation = null; return; }
        if (!p.Acknowledged || self.Mode != Mode.Driving || control.SuppressDriving ||
            self.Home != p.Pending.Request.Intent.Truck || !InSeat(self)) return;
        if (!actors.TryGetValue(p.Pending.Request.Sender, out var guest) ||
            !trucks.TryGetValue(guest.Home, out var guestHome) || guestHome.Driver != guest.Player) return;
        bool inTruck = guest.Mode == Mode.Riding && guest.Current == self.Home && guest.Seat == 1;
        if (p.Button == ActionKind.Deny && Now - p.AcceptedAt >= 350)
        {
            bool declined = !p.Granted && !inTruck;
            Mark("people-driver-decline", declined, declined ?
                "Board prompt denial acknowledged, requester outside passenger seat after 350 ms" :
                "Passenger seat granted despite acknowledged denial");
            invitation = null;
        }
        else if (p.Button == ActionKind.Approve && p.Granted && inTruck && InSeat(guest))
        {
            Mark("people-driver-approve", true, "Matched prompt, approval and board grant, both seated rigs visible");
            invitation = null;
        }
    }

    private bool Body(int player, bool seated, Vec root)
    {
        if (!hands.TryGetValue(player, out var hand) || !Valid(hand.World) ||
            !walker.TryGetHuman(player, out var rig) || rig.Player != player || rig.Seated != seated ||
            rig.Pieces.Length < 20 || !Valid(rig.Hand) || Distance(hand.World, rig.Hand) > .02f) return false;
        var pelvis = rig.Pieces[0].Center;
        var target = Point(root) + (seated ? Vector3.Zero : .925f * Vector3.UnitY);
        return Vector3.Distance(pelvis, target) <= .09f &&
            Vector3.Distance(pelvis, Point(rig.Hand)) is > .1f and < 1.3f;
    }

    private bool InSeat(CrewState s)
    {
        if (!seats.TryGetValue((s.Current,s.Seat), out var seat) || !Valid(seat.World) ||
            !Valid(seat.EulerDegrees) || !trucks.TryGetValue(s.Current, out var view) ||
            (view.Driver == s.Player) != (s.Seat == 0)) return false;
        var angles = Point(seat.EulerDegrees) * (MathF.PI / 180f);
        var rotation = Quaternion.CreateFromYawPitchRoll(angles.Y, angles.X, angles.Z);
        var offset = Vector3.Transform(Point(control.Layout.Seat(s.Seat)), rotation);
        return Vector3.Distance(Point(view.Position) + offset, Point(seat.World)) <= .4f &&
            Body(s.Player,true,seat.World);
    }

    public void Tick(long nowMs)
    {
        if (ended || bus.Current.Epoch != epoch || session.Paused || Now == evaluatedAt) return;
        evaluatedAt = Now;
        Fresh();
        if (!Self(out var s) || !trucks.TryGetValue(s.Home, out var home) || home.Driver != me) return;
        Driver(s);
        bool walking = s.Mode == Mode.Walking;
        bool visible = walking
            ? pose is Pose p && Valid(p.Position) && float.IsFinite(p.Yaw) && Body(me,false,p.Position)
            : InSeat(s);
        if (visible && walking)
        {
            bodyMismatch = 0;
            Mark("people-avatar-hand", true, "Walking rig visible with articulated pelvis and matching hand");
            Walk(pose!.Value);
        }
        else if (walking && pose.HasValue && hands.ContainsKey(me) && walker.TryGetHuman(me,out _))
        {
            if (++bodyMismatch >= 3)
                Mark("people-avatar-hand", false, "Pose, visible rig and hand disagreed on three walking samples");
        }
        else bodyMismatch = 0;
        away = visible && s.Mode != Mode.Driving && control.SuppressDriving;
        if (boarded) Follow(s,home,visible);
        if (attempt is not { } a) return;
        long age = Now - a.At;
        if (age > 12000 || a.From.Home != s.Home) { attempt = null; return; }
        if (a.Safety is { Safe: false } && age >= 350 && SameSeat(s,a.From) && visible && !a.Sent.HasValue)
        {
            Mark("people-blocked-exit", true, "Unsafe check, no exit intent, same occupied seat after 350 ms");
            attempt = null;
            return;
        }
        if (!a.Accepted || !a.Transition || a.Sent is not Intent i || !visible) return;
        if (i.Kind == ActionKind.Exit && walking && s.Current == a.From.Current &&
            a.Safety is { Safe: true } e && Distance(s.Position,e.Ground) <= .8f &&
            Distance(pose!.Value.Position,s.Position) <= 1.2f && control.SuppressDriving)
        {
            Mark(a.From.Mode == Mode.Riding ? "people-dismount" : "people-exit", true,
                "Safe check and accepted exit, walker at approved ground with driving gated");
            attempt = null;
        }
        else if (i.Kind == ActionKind.Board && i.Seat == 1 && s.Mode == Mode.Riding &&
            s.Current == i.Truck && s.Home != s.Current && s.Seat == 1 && control.SuppressDriving &&
            MathF.Abs(home.SpeedMps) <= .5f)
        {
            Mark("people-board", true, "Approved passenger seated in other truck, home parked and driving gate active");
            boarded = true;
            baselineSamples = session.Samples;
            attempt = null;
        }
        else if (s.Mode == Mode.Driving && i.Truck == s.Home && i.Seat == 0 &&
            i.Kind is ActionKind.ReturnHome or ActionKind.Board && !control.SuppressDriving)
        {
            Mark(i.Kind == ActionKind.ReturnHome ? "people-recover" : "people-return", true,
                "Home driver seat and visible seated rig, driving gate released");
            attempt = null;
        }
    }

    private void Follow(CrewState s, TruckView home, bool visible)
    {
        if (!control.SuppressDriving)
        {
            Mark("people-passenger-suppression", false, "Passenger driving gate released while riding");
            return;
        }
        if (!visible || MathF.Abs(home.SpeedMps) > .5f || !float.IsFinite(home.SpeedMps))
        {
            followAt = -1;
            baselineSamples = session.Samples;
            return;
        }
        if (session.Samples - baselineSamples >= 3)
            Mark("people-passenger-suppression", true, "Driving gate held across 3 new input samples with home parked");
        var truck = trucks[s.Current];
        var seat = seats[(s.Current,s.Seat)].World;
        long dt = Now - followAt;
        float speed = MathF.Abs(truck.SpeedMps);
        float travel = Distance(truck.Position, priorTruck);
        if (followAt < 0 || dt > 250 || !(speed <= 60) || travel > .75f + dt * .001f * (speed + 4))
        {
            origin = truck.Position;
            followStart = Now;
            followFrames = 0;
        }
        else if (dt > 0 && speed >= .2f && travel >= .01f && Distance(seat, priorSeat) >= .01f)
            followFrames++;
        priorTruck = truck.Position;
        priorSeat = seat;
        followAt = Now;
        if (followFrames >= 5 && Now - followStart >= 400 && Distance(origin, truck.Position) >= 5)
            Mark("people-passenger-follow", true, "Seat and pelvis tracked moving truck for at least 5 m over 5 moving frames");
    }

    private void Walk(Pose p)
    {
        var here = p.Position with { Y = 0 };
        long dt = Now - latest;
        if (latest < 0 || dt > 250 || p.SpeedMps is not (> .1f and <= 4.3f) ||
            Distance(here,previous) > .15f + .005f * dt)
        {
            first = Now;
            start = here;
            steps = 0;
        }
        else if (dt > 0 && Distance(previous,here) > .001f) steps++;
        latest = Now;
        previous = here;
        if (steps >= 5 && Now - first >= 400 && Distance(here,start) >= 2)
            Mark("people-walk", true, "Walking rig moved at least 2 m across 5 or more distinct steps");
    }

    private void ResetSession(Reset reset)
    {
        if (away && reset.Epoch != epoch && reset.Epoch == bus.Current.Epoch)
        {
            bool cleared = !control.SuppressDriving && control.Prompt == null && !walker.TryGetHuman(me,out _);
            Mark("people-reset", cleared, cleared ? "Away rig, prompt and driving gate cleared on reset" :
                "Away rig, prompt or driving gate survived reset");
        }
        Dispose();
    }

    public void Dispose()
    {
        if (ended) return;
        ended = true;
        foreach (var s in subscriptions) s.Dispose();
        subscriptions.Clear();
    }
}
