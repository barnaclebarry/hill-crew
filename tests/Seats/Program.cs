#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Seats;
using HillCrew.V1;

internal static partial class Spec
{
    private static readonly Truck T1 = new(101, 1), T2 = new(102, 1);
    private static readonly CrewState Drive = new(2, Mode.Driving, T2, T2, 0, new(4, 0, 0));
    private static readonly CrewState Walk = new(2, Mode.Walking, T2, default, -1, new(1, 0, 0));
    private static readonly CrewState Ride = new(2, Mode.Riding, T2, T1, 1, new(1, 0, 0));
    private static int checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        checks++;
    }

    private static void Main()
    {
        Controls();
        Journeys();
        Requests();
        LifeCycle();
        Projection();
        ParkingGate();
        ImpactViewTests();
        Console.WriteLine($"Seats offline PASS ({checks} checks)");
    }

    private static void Controls()
    {
        foreach (var initial in Enum.GetValues<ParkingBrake>())
        {
            var port = new FakePort { Brake = initial };
            var reports = new List<string>();
            using var controls = new SeatControls(port, reports.Add);
            Check(controls.Apply(Drive) && port.Calls.Count == 0, "Default driving remains stock");
            Check(controls.Apply(Walk) && controls.HasLease, "Exit T2");
            Check(port.Brake == ParkingBrake.ExternallyEngaged && !port.CanDrive, "T2 braked and input gated");
            var walkCamera = new CameraTarget(new(10, 2, 3), 50);
            Check(controls.MoveCamera(walkCamera) && Equals(port.Target, walkCamera), "Use walker view");
            Check(controls.Apply(Ride) && Equals(port.Target, T1), "P2 follows T1");
            int calls = port.Calls.Count;
            Check(controls.Apply(Ride) && controls.MoveCamera(walkCamera) && calls == port.Calls.Count,
                "Duplicates and stale walker targets leave passenger camera alone");
            Check(!controls.Apply(Ride with { Seat = 2 }) && controls.Mode == Mode.Riding, "Reject missing seat");
            Check(!controls.Apply(Ride with { Current = T2 }) && Equals(port.Target, T1), "No self-boarding");
            Guid menu = Guid.NewGuid();
            port.Maps.Add(menu);
            Check(controls.Apply(Walk with { Position = new(1000, 0, 4) }) &&
                Equals(port.Target, new CameraTarget(new(1000, 1.5f, 4), 0)), "Dismount at destination");
            Check(controls.Apply(Drive) && controls.Restore() && !controls.HasLease, "Return home once");
            Check(port.Maps.SetEquals(new[] { port.Baseline, menu }) && port.CanDrive,
                "Pop only our own token with another map on top");
            Check(port.Brake == initial && Equals(port.Target, "chase") && reports.Count == 0,
                "Exact brake and camera restored");
            Check(port.Calls.FindAll(c => c == "park").Count == 1 && port.OnlyHome,
                "Park once, never touch T1");
        }

        foreach (string fail in new[] { "read", "capture", "push", "missing", "park", "truck", "walker" })
        {
            var port = new FakePort { Fail = fail };
            var reports = new List<string>();
            using var controls = new SeatControls(port, reports.Add);
            Check(!controls.Apply(fail == "walker" ? Walk : Ride), "Failure expected on " + fail);
            Check(reports.Count == 1 && !controls.HasLease && controls.Mode == Mode.Driving &&
                port.Brake == ParkingBrake.Engaged && port.CanDrive && Equals(port.Target, "chase"),
                "Rollback after " + fail);
        }

        foreach (string fail in new[] { "camera", "pop", "brake" })
        {
            var port = new FakePort();
            var reports = new List<string>();
            var controls = new SeatControls(port, reports.Add);
            Check(controls.Apply(Ride), "Direct camera probe");
            port.Fail = fail;
            controls.Dispose();
            int calls = port.Calls.Count;
            controls.Dispose();
            Check(reports.Count == 1 && port.Calls.Contains("camera") && port.Calls.Contains("pop") &&
                port.Calls.Contains("brake") && calls == port.Calls.Count && !controls.Apply(Walk),
                "Independent cleanup and idempotent unload on failure of " + fail);
        }
    }

    private sealed class FakePort : ISeatPort
    {
        public readonly Guid Baseline = Guid.NewGuid();
        public readonly HashSet<Guid> Maps = new();
        public readonly List<string> Calls = new();
        public string? Fail;
        public ParkingBrake Brake = ParkingBrake.Engaged;
        public object Target = "chase";
        public Truck Home = T2;
        public bool OnlyHome = true;
        public bool CanDrive => !Maps.Contains(token);
        private readonly Guid token = Guid.NewGuid();
        public FakePort() => Maps.Add(Baseline);

        private void Hit(string call)
        {
            Calls.Add(call);
            if (Fail == call) throw new InvalidOperationException(call);
        }
        public object CaptureCamera() { Hit("capture"); return Target; }
        public ParkingBrake ReadBrake(Truck home) { OnlyHome &= home == Home; Hit("read"); return Brake; }
        public Guid PushOrbitMap()
        {
            Hit("push");
            if (Fail == "missing") return Guid.Empty;
            Maps.Add(token);
            Brake = ParkingBrake.AutoHandbrake;
            return token;
        }
        public void Park(Truck home)
        {
            OnlyHome &= home == Home;
            Brake = ParkingBrake.ExternallyEngaged;
            Hit("park");
        }
        public void FollowTruck(Truck occupied) { Target = occupied; Hit("truck"); }
        public void FollowWalker(CameraTarget target) { Target = target; Hit("walker"); }
        public void RestoreCamera(object saved) { Hit("camera"); Target = saved; }
        public void PopMap(Guid id)
        {
            Hit("pop");
            if (!Maps.Remove(id)) throw new InvalidOperationException("Wrong map");
            Brake = ParkingBrake.Disengaged;
        }
        public void RestoreBrake(Truck home, ParkingBrake original)
        {
            OnlyHome &= home == Home;
            Hit("brake");
            Brake = original;
        }
    }
}
