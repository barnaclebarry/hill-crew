using System;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;

internal static class DriveTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException("Manual course: " + what);
    }

    private static void Bounds()
    {
        using var course = new DuoWorld(1, 1, manual: true);
        Check(course.GetCab(1) == default && course.GetCab(2) == new CabPose(3.1f, 0, 0, 0), "starting cabs");
        course.SetPeer(new CabPose(0, 7, 0, 0));
        for (int i = 0; i < 40; i++) course.Drive(1, 0, .05f);
        Check(course.GetCab(1) is { Z: > 2.7f and <= 3, Speed: 0 }, "truck contact stops forward travel");
        course.SetPeer(new CabPose(0, 6.6f, 0, 0));
        course.Drive(1, 0, .05f);
        Check(course.GetCab(1).Speed == 0, "late peer update prevents further overlap");
        course.Drive(-1, 0, .05f);
        Check(course.GetCab(1).Speed < 0, "can back away even after a late peer update");
        course.SetPeer(new CabPose(12, 7, 90, 0));
        for (int i = 0; i < 100; i++) course.Drive(-1, 0, .1f);
        var edge = course.GetCab(1);
        Check(edge.Valid && edge is { Z: < -13.7f, Speed: 0 }, "course limit");
        foreach (var pose in new[] { edge with { Z = -14.01f }, edge with { X = float.NaN },
            edge with { Speed = float.PositiveInfinity }, edge with { Yaw = 360 } })
        {
            try { course.SetPeer(pose); throw new InvalidOperationException("Invalid peer pose accepted"); }
            catch (ArgumentOutOfRangeException) { }
        }
        Check(course.GetCab(2) == new CabPose(12, 7, 90, 0), "rejected update leaves peer intact");
        course.Drive(1, 0, .05f);
        course.Drive(float.NaN, 0, .05f);
        Check(course.GetCab(1) is { Valid: true, Speed: 0 }, "invalid input stops");
    }

    private static void Travel(int me)
    {
        using var course = new DuoWorld(me, 1, manual: true);
        using var bus = new CrewBus(new Frame(1, me, me == 1, 0, 0));
        course.Register(bus);
        using var walker = new WalkerModule();
        using var seats = new SeatModule();
        walker.Bind(bus);
        seats.Bind(bus);
        int peer = 3 - me;
        var ground = course.Origin;
        var trucks = new TruckView[3];
        ExitCheck exit = default;
        SeatPose seat = default;
        Pose walk = default;
        bus.On<TruckView>(v => trucks[v.Driver] = v);
        bus.On<SeatPose>(s => seat = s);
        bus.On<ExitCheck>(e => exit = e);
        bus.On<LocalPose>(p => walk = p.Value);
        Check(course.Game.TryWorld(out var world) && course.Game.Refresh(world, 0), "game projection");
        void Tick() => bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 50, DeltaSeconds = .05f }, course.Game.Publish);
        Tick();
        Truck mine = trucks[me].Truck, other = trucks[peer].Truck;
        var original = course.GetCab(peer);
        bus.Emit(new CrewState(me, Mode.Driving, mine, mine, 0, ground));
        for (int i = 0; i < 8; ++i)
        {
            course.Drive(1, me == 1 ? -1 : 1, .05f);
            Tick();
        }
        var cab = course.GetCab(me);
        Check(cab.Z > 1 && (me == 1 ? cab.X < 0 : cab.X > 3.1f) &&
            MathF.Abs(trucks[me].SpeedMps - cab.Speed) < .001f &&
            seat.EulerDegrees.Y == cab.Yaw && !exit.Safe && course.GetCab(peer) == original, "local steering and speed");
        course.Drive(-1, 0, .05f);
        Tick();
        Check(trucks[me].SpeedMps > 2 && !exit.Safe, "reverse blocks exit");
        course.Drive(0, 0, .05f);
        Tick();
        Tick();
        Check(trucks[me].SpeedMps == 0 && exit.Safe, "released pedal permits exit");
        var parked = course.GetCab(me);
        bus.Emit(new CrewState(me, Mode.Riding, mine, other, 1, ground));
        course.Drive(1, 1, .05f);
        var remote = new CabPose(-5, 2, 90, -2);
        course.SetPeer(remote);
        Tick();
        Tick();
        Check(course.Parked && course.GetCab(me) == parked && trucks[peer].SpeedMps == 2 && !exit.Safe,
            "passenger cannot drive home vehicle or exit moving peer");
        Check(seat.Truck == other && seat.Seat == 1 && seat.EulerDegrees.Y == 90 &&
            MathF.Abs(seat.World.X - ground.X + 4.75f) < .001f &&
            MathF.Abs(seat.World.Z - ground.Z - 1.57f) < .001f, "rotated passenger position");
        course.SetPeer(remote with { Speed = 0 });
        Tick();
        Tick();
        Check(exit.Safe && exit.Truck == other, "peer stopped");
        bus.Emit(new CrewState(me, Mode.Walking, mine, other, -1, exit.Ground));
        course.Walk(0, 1, 90, true);
        for (int i = 0; i < 10; i++) Tick();
        Check(walk.Position.X > exit.Ground.X + 2 && MathF.Abs(walk.Position.Z - exit.Ground.Z) < .001f,
            "camera-relative jog");
        course.Walk(1, 0, 0, true);
        for (int i = 0; i < 130; i++) Tick();
        Check(walk.Position.X - ground.X is > 17.4f and <= 17.5f && walk.SpeedMps == 0, "walker stops at course edge");
        course.Walk(-1, 0, 0, false);
        Tick();
        Check(walk.SpeedMps is > 2 and < 2.3f, "walker can turn back");
        bus.Emit(new CrewState(me, Mode.Driving, mine, mine, 0, ground));
        course.Drive(1, 0, .05f);
        Check(!course.Parked && course.GetCab(me).Speed > 0, "home controls restored");
    }

    public static void Run()
    {
        Bounds();
        Travel(1);
        Travel(2);
        Check(GameObject.All.All(o => o.Dead), "course cleanup");
        Console.WriteLine("PASS interactive driving, peer rotation, parked controls, exits, walking and bounds (simulated Unity)");
    }
}
