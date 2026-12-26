using System;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.Play;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;
using Piece = HillCrew.Play.Piece;

namespace HillCrew.Lab;

// The desktop supplies controls and projects observations. Only the two players
// run CrewHost and make gameplay decisions. Each owns exactly one cab and reel.
internal sealed class PlaySession : IDisposable
{
    private readonly string run;
    private readonly int me;
    private readonly DuoLink link;
    private readonly CrewState[] actors = new CrewState[2];
    private readonly int[] operators = new int[2];
    private readonly CabUpdate[] cabs = new CabUpdate[2];
    private DuoWorld world;
    private PlayRig rig;
    private GameSession session;
    private Pad pad;
    private bool resetHeld;
    private int tick, round, start;
    private Vec Origin => world.Origin;

    internal PlaySession(string id, int player, DuoLink link)
    {
        run = id;
        me = player;
        this.link = link;
        Begin();
    }

    private void Begin()
    {
        round++;
        start = tick;
        Array.Clear(actors);
        Array.Clear(operators);
        world = new DuoWorld(me, 1, true);
        try
        {
            rig = new PlayRig(me, Origin);
            session = new GameSession(new CrewSettings(), world.Game, _ => true, name => pad.Pressed(name),
                _ => { }, Register) { Network = link, MotorBound = true };
        }
        catch { Dispose(); throw; }
    }

    private void Register(CrewBus bus)
    {
        world.Register(bus);
        bus.Register<IHookPort>(rig);
        bus.Register<IWinchPort>(rig);
        bus.On<WinchReadback>(rig.Observe);
        bus.On<CrewState>(s => actors[s.Player - 1] = s);
        bus.On<MemberLeft>(s => actors[s.Player - 1] = default);
        bus.On<Control>(c => operators[checked((int)c.Truck.NetworkId) - 101] = c.Grant == 0 ? 0 : c.Operator);
    }

    internal Panel Step(Pad input)
    {
        ++tick;
        bool reset = input.Has(Button.Reset) && !resetHeld;
        resetHeld = input.Has(Button.Reset);
        pad = tick - start < 5 ? default : input;
        int forward = pad.Axis(Button.W, Button.S), right = pad.Axis(Button.D, Button.A);
        world.Walk(right, forward, pad.Yaw, pad.Has(Button.Shift));
        bool canDrive = rig.Steering && actors[me - 1] is { Player: > 0, Mode: Mode.Driving };
        world.Drive(canDrive ? forward : 0, canDrive ? right : 0, .05f);
        for (int player = 1; player <= 2; ++player)
        {
            var cab = world.GetCab(player);
            rig.Move(player, cab.X, cab.Z, cab.Yaw);
        }
        long now = me * 17003L + tick * 50L;
        session.Tick(now);
        if (session.Host != null) rig.Sample(session, world.LocalPlayer, now);
        link.Exchange(tick);
        var owner = new CabUpdate(world.GetCab(me), rig.Anchor, rig.Length, (int)rig.Motor, reset);
        var peer = link.Cars(owner, rig.Targets.Count);
        if (reset || peer.Reset)
        {
            Release();
            while (link.TryReceive(out _, out _, out _)) { }
            Begin();
            return null;
        }
        world.SetPeer(peer.Cab);
        rig.Move(3 - me, peer.Cab.X, peer.Cab.Z, peer.Cab.Yaw);
        cabs[me - 1] = owner;
        cabs[2 - me] = peer;
        if (tick - start < 6 || session.Host?.Complete != true ||
            !session.Host.Module<NetworkModule>().HasHost || actors.Any(a => a.Player == 0)) return null;
        return Snapshot();
    }

    private Spot At(Vec p) => new(p.X - Origin.X, p.Y - Origin.Y, p.Z - Origin.Z);

    private Person Body(int id)
    {
        var state = actors[id - 1];
        if (!session.Host.Module<WalkerModule>().TryGetHuman(id, out var human) || human.Pieces.Length == 0)
            return null;
        var pieces = new Piece[human.Pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            var item = human.Pieces[i];
            var center = item.Center;
            var size = item.Size;
            var q = item.Rotation;
            pieces[i] = new Piece(item.Shape == Shape.Round, At(new Vec(center.X, center.Y, center.Z)),
                new Spot(size.X, size.Y, size.Z), q.X, q.Y, q.Z, q.W, item.Rgb);
        }
        var waist = pieces[0];
        var qy = waist.Qy;
        float yaw = MathF.Atan2(2*(waist.Qw*qy+waist.Qx*waist.Qz),
            1-2*(qy*qy+waist.Qx*waist.Qx)) * 180/MathF.PI;
        var where = state.Mode == Mode.Walking ? waist.Center with { Y = 0 } : waist.Center;
        return new Person((int)state.Mode, (int)state.Current.NetworkId - 100, where, yaw, At(human.Hand), pieces);
    }

    private Panel Snapshot()
    {
        var people = new[] { Body(1), Body(2) };
        if (people.Any(p => p == null)) return null;
        var trucks = new Cab[2];
        for (int n = 0; n < 2; n++)
        {
            var c = cabs[n];
            var cab = c.Cab;
            trucks[n] = new Cab(cab.X, cab.Z, cab.Yaw, cab.Speed, At(rig.Socket(n + 1)),
                rig.HeldBy(n + 1), c.Anchor, c.Length);
        }
        var targets = rig.Targets.Select(p => new Pin(p.Kind == TargetKind.Portable, At(p.World))).ToArray();
        var view = new ViewFrame(me, trucks, people, targets);
        var hooks = session.Host.Module<HookModule>();
        var prompt = session.Host.Module<SeatModule>().Prompt;
        int take = hooks.Pickup is { } point ? (int)point.Truck.NetworkId - 100 : 0;
        return new Panel(run, tick, round, link.Sent, link.Received, view, session.Lines().ToArray(),
            prompt?.Request.Intent.Kind.ToString() ?? "", take, hooks.Preview?.CanClip == true,
            (int[])operators.Clone(), new[] { cabs[0].Motor, cabs[1].Motor });
    }

    private void Release()
    {
        try { session?.Dispose(); }
        finally
        {
            session = null;
            try { rig?.Dispose(); }
            finally { rig = null; world?.Dispose(); world = null; }
        }
    }

    public void Dispose() => Release();
}
