using System;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;
using Il2Cpp;
using UnityEngine;

internal static class PlayRigTests
{
    private static readonly Vec Origin = new(-317, 640, 411);
    private static Truck Car(int player) => new((uint)(100 + player), (uint)(100 + player));
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("Play rig " + label);
    }

    public static void Run()
    {
        Pickup();
        Check(GameObject.All.All(o => o.Dead), "line cleanup");
        foreach (var me in new[] { 1, 2 }) Owner(me);
        Console.WriteLine("PASS interactive sockets, P2 exit and P1 hook, fixed targets, two owners and filtered spools");
    }

    private static void Pickup()
    {
        using var rig = new PlayRig(2, Origin);
        var start = Origin with { X = Origin.X + 3.1f };
        var exit = ExitSolver.Find(new(Car(2), 2, start, 0), 0, new(start, 0), new FlatGround(), out _);
        Check(exit.Safe, "driver exit");
        var human = new HumanRig(2);
        human.Walk(new(2, exit.Ground, 0, 0, false), .05f);
        var hand = new Hand(2, human.Hand);
        Check(HookPoints.Pickup(hand, rig.Sockets(2), out var first) == HookProblem.None &&
            first.Truck == Car(1) && first.World == rig.Socket(1), "P2 reaches P1 after exit");
        var line = HookPoints.Preview(hand, first, rig.Anchors(2, first));
        Check(!line.CanClip, "must carry hook to tree");
        rig.Show(line);
        Check(rig.HeldBy(1) == 2 && !rig.Sockets(1)[0].CanTake, "reserved socket");
        for (int i = 1; i <= 26; ++i)
        {
            var feet = exit.Ground with { Z = exit.Ground.Z + i * .1075f };
            human.Walk(new(2, feet, 0, 2.15f, true), .05f);
            hand = new Hand(2, human.Hand);
            Check(HookPoints.Carry(hand, Car(1), 1, rig.Sockets(2), out var source) == HookProblem.None,
                "same socket while walking");
            line = HookPoints.Preview(hand, source, rig.Anchors(2, source));
            rig.Show(line);
        }
        Check(line.CanClip && line.Target == rig.Targets[0].At(1), "forward walk to first tree");
        var other = rig.Sockets(1)[1];
        Check(HookPoints.Pickup(new(1, other.World), rig.Sockets(1), out var second) == HookProblem.None &&
            second.Truck == Car(2), "P1 can take P2 hook");
        rig.Show(HookPoints.Preview(new(1, second.World), second, rig.Anchors(1, second)));
        rig.Hide(1);
        Check(rig.HeldBy(2) == 0 && rig.HeldBy(1) == 2, "separate carry state");
        rig.Hide(2);
        rig.Observe(new(Car(1), 7, true, 2, 0, false, false));
        rig.Move(1, 1, -1, 90);
        var rotated = rig.Socket(1);
        Check(!rig.Sockets(1)[0].CanTake && Math.Abs(rotated.X - Origin.X - 1.4f) < .001f &&
            Math.Abs(rotated.Z - Origin.Z + 2.1f) < .001f &&
            rig.Anchors(1, first).Count == 0 && rig.Targets[0].At(1) == line.Target,
            "rotate socket without dragging anchor or allowing remote attachment pickup");
        rig.Observe(new(Car(1), 0, false, 0, 0, false, false));
        Check(rig.Sockets(1)[0].CanTake && rig.HeldBy(1) == 0, "remote release");
        rig.Show(HookPoints.Preview(new(2, rotated), rig.Sockets(1)[0], rig.Targets));
    }

    private static void Owner(int me)
    {
        using var rig = new PlayRig(me, Origin);
        var local = Car(me);
        var remote = Car(3 - me);
        var target = rig.Targets[me - 1].At(1);
        Check((me == 1 ? target.Kind == TargetKind.Tree : target.Kind == TargetKind.Portable) &&
            !rig.TryRead(remote, out _) && !rig.TryClip(remote, target) &&
            !rig.TryClip(local, target with { ObjectId = 77 }) && !rig.TryClip(local, target with { Socket = 2 }),
            "validate target and owner");
        rig.Move(me, -14, -14, 0);
        Check(!rig.TryClip(local, target), "recheck range on driver approval");
        rig.Move(me, 0, 0, 0);
        Check(rig.TryClip(local, target) && !rig.TryClip(local, target) && rig.Anchor == me, "clip once");
        Check(rig.TryRead(local, out var current) && current.Attached && current.Cable != 0 &&
            current.LengthM == rig.Length && !rig.TryDetach(remote, current.Cable), "owner readback");
        var identity = new { RawEncoded = me };
        var owner = new FusionPlayer
        {
            Object = new { InputAuthority = identity, HasInputAuthority = true, Id = local.NetworkId }
        };
        OverlandNetworkRunner.Instance = new
        {
            NetworkRunner = new { LocalPlayer = identity, GameMode = "Single", IsRunning = true },
            SpawnedCharacters = new[] { owner }
        };
        using var session = new GameSession(new(), new(), _ => true, _ => false, _ => { }, bus =>
        {
            bus.Register<IHookPort>(rig);
            bus.Register<IWinchPort>(rig);
            bus.Register<IFootGround>(new FlatGround());
            bus.Register<ISeatPort>(new Seats());
        }) { MotorBound = true };
        session.Tick(1000);
        var crew = session.Host.Bus;
        rig.Sample(session, owner, 1000);
        crew.Emit(new Control(local, current.Cable, 8, 3 - me));
        crew.Emit(new DriveWinch(local, current.Cable, 8, Direction.In, 1400));
        rig.Sample(session, owner, 1050);
        float shortLine = rig.Length;
        Check(rig.Steering && rig.Motor == Direction.In && shortLine < current.LengthM &&
            rig.TryRead(local, out var pulled) && pulled.NormalizedTension > 0, "filtered pull");
        session.Tick(1300);
        session.Tick(1400);
        rig.Sample(session, owner, 1400);
        Check(rig.Motor == Direction.Neutral && rig.Length == shortLine, "expired pulse");
        crew.Emit(new Control(local, current.Cable, 9, 3 - me));
        crew.Emit(new DriveWinch(local, current.Cable, 9, Direction.Out, 1700));
        // Simulate a fresh owner sample after restoring the command channel.
        session.Tick(1450);
        rig.Sample(session, owner, 1450);
        Check(rig.Motor == Direction.Out && rig.Length > shortLine, "filtered payout");
        Check(rig.TryDetach(local, current.Cable) && rig.Length == 0 && rig.Anchor == 0 &&
            rig.Motor == Direction.Neutral && rig.TryClip(local, target) &&
            !rig.TryDetach(local, current.Cable), "old cable cannot detach new one");
    }
}
