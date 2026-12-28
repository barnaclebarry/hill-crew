#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

internal static partial class Spec
{
    private static readonly CrewState Driver = new(1, Mode.Driving, T1, T1, 0, default);
    private static readonly TruckView Truck1 = new(T1, 1, default, 0), Truck2 = new(T2, 2, Drive.Position, 0);

    private sealed class Peer : IDisposable
    {
        public readonly SeatModule Module = new();
        public readonly CrewBus Bus;
        public readonly FakePort Port = new();
        public readonly List<Intent> Out = new();
        public readonly List<SeatPose> Seats = new();
        public readonly List<string> Log = new();

        public Peer(int me, ISeatVisual? visual = null)
        {
            Port.Home = me == 1 ? T1 : T2;
            Bus = new(new Frame(3, me, me == 1, 0, .02f), (_, line) => Log.Add(line));
            Bus.Register<ISeatPort>(Port);
            if (visual != null) Bus.Register(visual);
            Bus.Track(T1, new object());
            Bus.Track(T2, new object());
            Module.Bind(Bus);
            Bus.On<Intent>(Out.Add);
            Bus.On<SeatPose>(Seats.Add);
            Bus.Emit(Truck1);
            Bus.Emit(Truck2);
            Bus.Emit(Driver);
            Bus.Emit(Drive);
        }

        public void Press(ActionKind k)
        {
            Bus.Emit(new Input(k, true));
            Bus.Emit(new Input(k, false));
        }

        public void Tick(long ms)
        {
            Seats.Clear();
            Bus.Advance(Bus.Current with { NowMs = ms });
        }

        public void Dispose()
        {
            Module.Dispose();
            Bus.Dispose();
        }
    }

    private static void Journeys()
    {
        CapacityTests();
        for (int run = 0; run < 2; run++)
        {
            using var guest = new Peer(2);
            using var host = new Peer(1);
            var port = guest.Port;
            void Both<T>(T value) { host.Bus.Emit(value); guest.Bus.Emit(value); }

            Both(Walk);
            var camera = new CameraTarget(new(1, 1.6f, 0), 35);
            guest.Bus.Emit(camera);
            Check(guest.Module.SuppressDriving && Equals(port.Target, camera), "Walking target applied");
            guest.Press(ActionKind.Board);
            Check(guest.Out.Single() == new Intent(ActionKind.Board, T1, 1), "One board per press");
            var ask = new Request(3, 2, 11, guest.Out.Single());
            guest.Bus.Emit(new Decision(ask, false, "Passenger seat unavailable"));
            Check(guest.Log.Contains("Passenger seat unavailable") && Equals(port.Target, camera), "A filled seat preserves the walker");
            guest.Press(ActionKind.Board);
            var retry = ask with { Sequence = 12 };
            Both(new Decision(retry, true, ""));
            Check(host.Out.Count == 0 && guest.Out.Count == 2, "Only the passenger presses a key");
            Check(Equals(port.Target, camera), "Wait for authoritative seat");
            Both(Ride);
            Both(Ride);
            Check(guest.Module.SuppressDriving && !host.Module.SuppressDriving &&
                Equals(port.Target, T1) && !port.CanDrive && port.Brake == ParkingBrake.ExternallyEngaged &&
                host.Port.Calls.Count == 0, "Only driver drives, passenger parks T2");
            host.Bus.Emit(new CameraTarget(new(100, 0, 0), 90));
            guest.Bus.Emit(camera);
            Check(Equals(port.Target, T1) && Equals(host.Port.Target, "chase"), "Independent camera targets");
            foreach (int distance in new[] { 50, 250, 1000 })
            {
                float x = distance + 4;
                Both(Truck1 with { Position = new(x, 0, 0), SpeedMps = 6 });
                guest.Tick(distance);
                host.Tick(distance);
                var seat = guest.Seats.Single(s => s.Truck == T1 && s.Seat == 1);
                Check(host.Seats.Contains(seat) && seat.World == new Vec(x + .43f, .84f, .25f),
                    "Two observers see moving passenger at " + distance);
                Check(guest.Log.Count(x => x.StartsWith($"Crossed {distance} m")) == 1 &&
                    !host.Log.Any(x => x.StartsWith("Crossed")), "Distance evidence on passenger only");
            }
            guest.Tick(1010);
            Check(guest.Log.Count(x => x.StartsWith("Crossed")) == 3, "No repeated distance reports");
            Both(Truck1 with { Position = new(1004, 0, 0) });
            Both(new ExitCheck(T1, 1, false, default));
            guest.Bus.Emit(new Decision(new Request(3, 2, 13, new Intent(ActionKind.Exit, T1, 1)), false, "Blocked"));
            Check(guest.Module.CanExit == false && Equals(port.Target, T1) && !port.CanDrive, "Blocked exit stays seated");
            var ground = new Vec(1005.1f, 0, .25f);
            Both(new ExitCheck(T1, 1, true, ground));
            Check(guest.Module.CanExit == true && Equals(port.Target, T1), "Check alone cannot dismount");
            Both(Walk with { Current = T1, Position = ground });
            guest.Tick(1040);
            Check(!guest.Seats.Any(s => s.Seat == 1) && Equals(port.Target,
                new CameraTarget(ground with { Y = 1.5f }, 0)), "Leave passenger pose at destination");
            Both(Drive);
            Check(!guest.Module.SuppressDriving && port.CanDrive && port.OnlyHome &&
                port.Brake == ParkingBrake.Engaged && Equals(port.Target, "chase"), "Recover T2");
            Console.WriteLine($"Trip {run + 1} PASS. " + string.Join(" ", guest.Log.Where(s => s.StartsWith("Crossed"))));
        }
    }

    private sealed class Visual : ISeatVisual
    {
        public bool TryTransform(Truck truck, out Vec world, out Vec angles)
        {
            world = default;
            angles = new(0, 90, 0);
            return truck == T1;
        }
    }

    private static void Requests()
    {
        using var host = new Peer(1);
        foreach (var kind in new[]{ ActionKind.Board, ActionKind.Clip, ActionKind.Plant, ActionKind.RequestControl })
        {
            var old = new Pending(5, new Request(3,2,1,new Intent(kind, T1)));
            host.Bus.Emit(old);
            host.Press(ActionKind.Approve);
            host.Press(ActionKind.Deny);
            host.Tick(1);
            Check(host.Out.Count == 0 && !host.Module.SuppressDriving,
                $"Retired invitation and buttons are inert for {kind}");
        }
        using (var parked = new Peer(2))
        {
            parked.Bus.Emit(Walk);
            parked.Bus.Emit(new CrewState(1,Mode.Walking,T1,T1,-1,default));
            parked.Press(ActionKind.Board);
            Check(parked.Out.Single() == new Intent(ActionKind.Board,T1,1), "Board a parked truck while driver is out");
        }

        using (var between = new Peer(2))
        {
            between.Bus.Emit(Walk with { Position = new(1.15f, 0, .25f) });
            between.Bus.Emit(Truck2 with { Position = new(3.1f, 0, 0) });
            between.Bus.Emit(Truck1 with { SpeedMps = .8f });
            between.Press(ActionKind.Board);
            between.Bus.Emit(Truck1);
            between.Bus.Emit(Ride with { Player = 3, Home = new Truck(103, 1) });
            between.Press(ActionKind.Board);
            Check(between.Out.Count == 0, "A moving or occupied door cannot redirect a walker into the other truck");
            between.Bus.Emit(new LocalPose(new Pose(2, new(2f, 0, .25f), 0, 0, false)));
            between.Press(ActionKind.Board);
            Check(between.Out.Single() == new Intent(ActionKind.Board, T2, 0), "Step to the other door and board it directly");
        }

        using var guest = new Peer(2, new Visual());
        guest.Bus.Emit(Walk);
        guest.Bus.Emit(new LocalPose(new Pose(2, new(0, 0, 2), 0, 0, false)));
        guest.Press(ActionKind.Board);
        Check(guest.Out.Count == 0, "Wrong side of rotated cab");
        guest.Bus.Emit(new LocalPose(new Pose(2, new(.25f, 0, -1.1f), 0, 0, false)));
        guest.Bus.Emit(Truck1 with { SpeedMps = -.51f });
        guest.Press(ActionKind.Board);
        guest.Bus.Emit(Truck1);
        guest.Bus.Emit(Ride with { Player = 3, Home = new Truck(103, 1) });
        guest.Press(ActionKind.Board);
        Check(guest.Out.Count == 0, "Moving or occupied passenger seat");
        guest.Bus.Emit(Walk with { Player = 3, Home = new Truck(103, 1) });
        guest.Press(ActionKind.Board);
        Check(guest.Out.Single() == new Intent(ActionKind.Board, T1, 1), "Nearest rotated door");
        guest.Bus.Emit(Ride);
        guest.Tick(20);
        var seat = guest.Seats.Single(s => s.Seat == 1);
        Check(MathF.Abs(seat.World.X - .25f) < .001f && MathF.Abs(seat.World.Z + .43f) < .001f &&
            seat.EulerDegrees.Y == 90, "Rotate seat with interpolated cab");

        using var other = new Peer(2);
        other.Bus.Emit(Walk with { Position = new(3.1f, 0, 0) });
        other.Press(ActionKind.Board);
        Check(other.Out.Single() == new Intent(ActionKind.Board, T2, 0), "Board own driver seat at left door");
        other.Bus.Emit(Drive);
        other.Bus.Emit(Truck2 with { Position = new(2.5f, 0, 0), SpeedMps = .6f });
        other.Press(ActionKind.Board);
        Check(other.Out.Count == 1, "No moving driver transfer");
        other.Bus.Emit(Truck2 with { Position = new(2.5f, 0, 0) });
        other.Press(ActionKind.Board);
        Check(other.Out.Last() == new Intent(ActionKind.Board, T1, 1), "Parked adjacent camera probe");
    }

    private static void LifeCycle()
    {
        using var p = new Peer(2);
        p.Bus.Emit(Ride);
        p.Bus.Forget(T1);
        p.Tick(20);
        p.Tick(40);
        Check(p.Out.Single() == new Intent(ActionKind.ReturnHome, T2) && p.Port.CanDrive && p.Port.OnlyHome,
            "Lost driver releases local resources and requests recovery once");
        p.Bus.Emit(Drive);
        p.Bus.Emit(Walk);
        p.Bus.Restart(new Frame(4, 2, false, 0, .02f), "Portal");
        Check(p.Port.CanDrive && !p.Module.SuppressDriving && Equals(p.Port.Target, "chase"),
            "Reset restores local stack before host drops truck handles");
        p.Press(ActionKind.Board);
        p.Tick(20);
        Check(p.Seats.Count == 0 && p.Out.Count == 1, "No stale seat or input after reset");

        using var replaced = new Peer(2);
        replaced.Bus.Emit(Ride);
        replaced.Bus.Emit(Truck2 with { Truck = new Truck(102, 2) });
        Check(replaced.Port.CanDrive && replaced.Port.OnlyHome && !replaced.Module.SuppressDriving,
            "Garage replacement retires original lease");

        using var failed = new Peer(2);
        failed.Port.Fail = "truck";
        failed.Bus.Emit(Ride);
        failed.Bus.Emit(Ride);
        Check(failed.Port.CanDrive && Equals(failed.Port.Target, "chase") && failed.Out.Count == 1,
            "Failed retarget rolls back and requests host recovery once");
        failed.Bus.Emit(Drive);
        failed.Port.Fail = null;
        failed.Bus.Emit(Walk);
        failed.Port.Fail = "walker";
        failed.Bus.Emit(new CameraTarget(default, 10));
        Check(failed.Port.CanDrive && failed.Out.Count == 2, "Lost walker target rolls back");
        failed.Bus.Emit(Drive);
        failed.Port.Fail = null;
        failed.Bus.Emit(Ride);
        failed.Module.Dispose();
        failed.Bus.Emit(Walk);
        Check(failed.Port.CanDrive && failed.Port.OnlyHome && Equals(failed.Port.Target, "chase"),
            "Unload unsubscribes and restores controls");
    }
}
