using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Lab;

// Same route in the two independent processes. Only the designated local actor
// supplies input. All decisions, poses and motor grants must arrive via Hill Crew.
internal sealed class DuoTrip
{
    private readonly int me;
    private readonly DuoLink link;
    private readonly Action<string, bool> key;
    private readonly Func<string, bool> pressed;
    private readonly Action<string, bool, string> report;
    private int driver, rider, tick;
    private bool Driving => me == driver;
    private DuoWorld world;
    private DuoRig rig;
    private GameSession session;
    private CrewState? actor;
    private WinchReadback cable;
    private Control grant;
    private bool declined, inhibit;
    private int poses;
    private long pulse;
    private Truck Car => new((uint)(100 + driver), (uint)(100 + driver));
    private HumanRig Human => session.Host?.Module<WalkerModule>().TryGetHuman(rider, out var h) == true ? h : null;
    private SeatModule Seats => session.Host?.Module<SeatModule>();
    private bool OnFoot => actor?.Mode == Mode.Walking && Human is { Seated: false };
    private bool Riding => actor is { Mode: Mode.Riding, Seat: 1 } && actor.Value.Current == Car &&
        Human?.Seated == true && world.Parked != Driving && rig.Steering == Driving;
    private bool Home => actor?.Mode == Mode.Driving && actor.Value.Current == actor.Value.Home &&
        Human?.Seated == true && !world.Parked && rig.Steering;
    private long Now => me * 17003L + tick * 50L;
    internal int Tick => tick;
    internal string Phase { get; private set; } = "startup";

    internal DuoTrip(int me, DuoLink link, Action<string, bool> key, Func<string, bool> pressed,
        Action<string, bool, string> report)
    {
        this.me = me;
        this.link = link;
        this.key = key;
        this.pressed = pressed;
        this.report = report;
    }

    private void Register(CrewBus bus)
    {
        world.Register(bus);
        bus.Register<IHookPort>(rig);
        bus.Register<IWinchPort>(rig);
        actor = null;
        cable = default;
        grant = default;
        bus.On<CrewState>(s => { if (s.Player == rider) actor = s; });
        bus.On<MemberLeft>(s => { if (s.Player == rider) actor = null; });
        bus.On<Decision>(d =>
        {
            if (d.Request.Sender == rider && d.Request.Intent.Kind == ActionKind.Board &&
                !d.Accepted && d.Reason == "Driver declined") declined = true;
        });
        bus.On<Control>(c => { if (c.Truck == Car) grant = c; });
        bus.On<DriveWinch>(m => { if (m.Truck == Car && m.Direction != Direction.Neutral) pulse = Now; });
        bus.On<WinchReadback>(w => { if (w.Truck == Car) cable = w; });
        bus.On<LocalPose>(p => { if (p.Value.Player == rider) poses++; });
        bus.On<RemotePose>(p => { if (p.Value.Player == rider) poses++; });
    }

    private void Check(string what, bool ok)
    {
        Phase = $"d{driver}-{what}";
        report(Phase, ok, $"tick={tick}");
        if (!ok) throw new InvalidOperationException(Phase);
    }

    private void Step()
    {
        ++tick;
        session.Tick(Now);
        if (session.Host != null)
        {
            rig.Sample(session, world.LocalPlayer, Now);
            if (rig.Motor != Direction.Neutral && (!Driving || inhibit || pulse == 0 || Now - pulse >= 400))
                throw new InvalidOperationException("Motor on a non-owner or past expiry");
        }
        link.Exchange(tick);
    }

    // Each MoveNext yields to Unity at least once before sampling a changed key.
    // The 50 ms clocks have different origins. Only step numbers cross the barrier.
    internal IEnumerable<int> Run()
    {
        for (driver = 1; driver <= 2; driver++)
        {
            Phase = $"d{driver}-setup";
            rider = 3 - driver;
            declined = false;
            inhibit = true;
            poses = 0;
            pulse = 0;
            using (world = new DuoWorld(me, driver))
            using (rig = new DuoRig(me, driver, world.Origin))
            {
                using (session = new GameSession(new CrewSettings(), world.Game, _ => true, pressed, _ => { }, Register)
                    { Network = link, MotorBound = true })
                {
                    yield return 0; // Give the owned floor a physics update before testing either door.
                    yield return 0;
                    foreach (int count in Route())
                    {
                        for (int left = count; left > 0; left -= 4)
                        {
                            yield return 0;
                            for (int i = 0; i < Math.Min(left, 4); i++) Step();
                        }
                    }
                }
                // Score the production teardown while the course and rig still retain state.
                Check("cleanup", session.Host == null && world.Restored && !rig.Visible);
            }
            // No stale gameplay packets may survive a change of assignment.
            while (link.TryReceive(out _, out _, out _)) { }
            yield return 0;
        }
    }

    private int Set(int who, string name, bool down, int ticks = 1)
    {
        if (me == who) key(name, down);
        return ticks;
    }

    private IEnumerable<int> Tap(int who, string name)
    {
        yield return Set(who, "leftCtrlKey", true);
        yield return Set(who, name, true);
        yield return Set(who, name, false);
        yield return Set(who, "leftCtrlKey", false, 5);
    }

    private IEnumerable<int> Board()
    {
        foreach (var n in Tap(rider, "jKey")) yield return n;
        if (Driving && Seats?.Prompt?.Request.Intent.Kind != ActionKind.Board)
            throw new InvalidOperationException("Missing board prompt");
        foreach (var n in Tap(driver, "yKey")) yield return n;
    }

    private void Travel(float target)
    {
        if (Driving) world.Move(target);
        float offset = link.Cab(driver, Driving ? world.CabOffset : null);
        if (!Driving) world.Move(offset);
        rig.Move(offset);
    }

    private IEnumerable<int> Route()
    {
        yield return 12;
        Check("linked", session.Host?.Complete == true && session.Host.Module<NetworkModule>().HasHost &&
            session.Samples >= 10 && world.Game.Count == 2 && Home);
        foreach (var n in Tap(rider, "eKey")) yield return n;
        Check("exit", OnFoot && world.Parked != Driving && rig.Steering == Driving);
        foreach (var n in Tap(rider, "jKey")) yield return n;
        Check("request", OnFoot && (Driving ? Seats.Prompt?.Request.Intent.Kind == ActionKind.Board :
            session.Lines().Any(line => line.Contains("Request sent"))));
        foreach (var n in Tap(driver, "nKey")) yield return n;
        Check("decline", OnFoot && (Driving ? Seats.Prompt == null : declined));
        foreach (var n in Board()) yield return n;
        Check("board", Riding);
        float start = Human.Hand.Z;
        for (int i = 1; i <= 12; i++)
        {
            Travel(i * .5f);
            yield return 1;
            if (!Riding) throw new InvalidOperationException("Lost rider");
        }
        Check("travel", MathF.Abs(Human.Hand.Z - start - 6) < .15f);
        Travel(0);
        yield return 7;
        foreach (var n in Tap(rider, "eKey")) yield return n;
        Check("dismount", OnFoot && actor.Value.Current == Car);
        int before = link.Dropped;
        link.DropPoses = true;
        foreach (var n in Tap(rider, "gKey")) yield return n;
        Check("carry", OnFoot && Human.Carrying && rig.Visible && (Driving || link.Dropped > before));
        foreach (var n in Tap(rider, "bKey")) yield return n;
        Check("cancel", OnFoot && !Human.Carrying && !rig.Visible);
        link.DropPoses = false;
        foreach (var n in Tap(rider, "gKey")) yield return n;
        float hand = Human.Hand.Z;
        int prior = poses;
        if (!Driving) world.Forward = 1;
        yield return 26;
        world.Forward = 0;
        yield return 8;
        Check("walk", OnFoot && Human.Carrying && rig.Visible && poses > prior &&
            Human.Hand.Z - hand > 2 && (Driving || session.Host.Module<HookModule>().Preview?.CanClip == true));
        foreach (var n in Tap(rider, "cKey")) yield return n;
        yield return 5;
        Check("clip", !rig.Visible && cable.Attached && cable.Cable != 0 && rig.Attached == Driving &&
            rig.Clips == (Driving ? 1 : 0) && (Driving || rig.Motor == Direction.Neutral));
        foreach (var n in Tap(rider, "rKey")) yield return n;
        Check("permission", grant.Grant == 0 && rig.Motor == Direction.Neutral &&
            (!Driving || Seats.Prompt?.Request.Intent.Kind == ActionKind.RequestControl));
        foreach (var n in Tap(driver, "yKey")) yield return n;
        uint first = grant.Grant;
        Check("consent", grant.Operator == rider && first != 0 && grant.Cable == cable.Cable);
        inhibit = false;
        float original = cable.LengthM;
        yield return Set(rider, "leftBracketKey", true, 14);
        Check("pull", cable.Attached && cable.LengthM < original && rig.Steering == Driving &&
            rig.Motor == (Driving ? Direction.In : Direction.Neutral));
        before = link.Dropped;
        link.Mute = true;
        yield return 10;
        Check("cutoff", rig.Motor == Direction.Neutral && cable.Attached && rig.Detaches == 0 &&
            (!Driving || (pulse > 0 && Now - pulse >= 400)));
        inhibit = true;
        yield return 10;
        link.Mute = false;
        yield return 14;
        Check("reconcile", grant.Grant == 0 && link.Dropped > before && rig.Motor == Direction.Neutral);
        foreach (var n in Tap(rider, "rKey")) yield return n;
        foreach (var n in Tap(driver, "yKey")) yield return n;
        Check("inhibit", grant.Operator == rider && grant.Grant != 0 && grant.Grant != first &&
            rig.Motor == Direction.Neutral && cable.Attached);
        yield return Set(rider, "leftBracketKey", false, 5);
        inhibit = false;
        yield return Set(rider, "leftBracketKey", true, 7);
        Check("resume", grant.Grant != 0 && rig.Motor == (Driving ? Direction.In : Direction.Neutral));
        yield return Set(rider, "leftBracketKey", false, 7);
        Check("stop", rig.Motor == Direction.Neutral && cable.Attached && rig.Detaches == 0);
        float shortLine = cable.LengthM;
        yield return Set(rider, "rightBracketKey", true, 13);
        Check("payout", cable.LengthM > shortLine && rig.Motor == (Driving ? Direction.Out : Direction.Neutral));
        yield return Set(rider, "rightBracketKey", false, 6);
        foreach (var n in Tap(rider, "xKey")) yield return n;
        Check("detach", !cable.Attached && !rig.Attached && rig.Motor == Direction.Neutral &&
            rig.Detaches == (Driving ? 1 : 0));
        foreach (var n in Tap(rider, "homeKey")) yield return n;
        Check("home", Home);
        foreach (var n in Tap(rider, "eKey")) yield return n;
        foreach (var n in Board()) yield return n;
        Check("reboard", Riding);
        link.Mute = true;
        yield return 110;
        Check("silence", !world.Parked && rig.Steering && (me == 1 ? (Driving ? Human == null : Home) : session.Host?.Module<NetworkModule>().HasHost != true));
        link.Mute = false;
        yield return 48;
        Check("rejoin", Home && session.Host.Module<NetworkModule>().HasHost);
        foreach (var n in Tap(rider, "eKey")) yield return n;
        foreach (var n in Board()) yield return n;
        Check("fresh-seat", Riding);
    }
}
