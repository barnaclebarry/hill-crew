using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Net;
using HillCrew.V1;

internal static class Program
{
    private static int assertions;
    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
        assertions++;
    }

    private static void Main()
    {
        using (var f = new Fixture())
        {
            f.Step(3);
            Require(f.Events.Count == 0, "Idle state is not evidence.");
            f.Press(ActionKind.Exit);
            f.Step(2);
            f.Pass("exit");
            f.Pass("avatar-hand");
            f.Step(20);
            f.Absent("walk");
            f.Axes = new(0,1,0);
            f.Step(25);
            f.Pass("walk");
            f.Press(ActionKind.ReturnHome);
            f.Step(2);
            f.Pass("recover");
            f.End();
            f.Absent("reset");
        }
        using (var f = new Fixture())
        {
            f.Car.Speed = 4;
            f.Step(10);
            f.Absent("blocked-exit");
            f.Press(ActionKind.Exit);
            f.Step(10);
            f.Pass("blocked-exit");
            f.Absent("exit");
            f.Car.Speed = 0;
            f.Step(3);
            f.Press(ActionKind.Exit);
            f.Step(3);
            f.Pass("exit");
            f.End();
            f.Pass("reset");
        }
        using (var f = new Fixture())
        {
            f.Press(ActionKind.Exit);
            f.Step(1);
            f.Press(ActionKind.Board);
            f.Step(2);
            f.Pass("return");
            f.Absent("recover");
        }
        using (var f = new Fixture())
        {
            f.Checker.Dispose();
            f.Press(ActionKind.Exit);
            f.Step(5);
            f.End();
            Require(f.Events.Count == 0, "Disposed observer must stay silent.");
        }
        Convoy();
        Contradictions();
        Console.WriteLine($"{assertions} offline assertions");
    }

    private static void Contradictions()
    {
        using (var f = new Fixture())
        {
            f.Press(ActionKind.Exit);
            f.Step(2);
            f.Pass("avatar-hand");
            f.Step(2, b => b.Emit(new Hand(1,new Vec(0,100,0))));
            f.Pass("avatar-hand");
            f.Step(4, b => b.Emit(new Hand(1,new Vec(float.NaN,0,0))));
            f.Step(2);
            Require(f.Events.Where(e => e.Id == "people-avatar-hand").Select(e => e.Ok)
                .SequenceEqual(new[] {true,false}), "One sticky downgrade for repeated bad hand evidence");
        }
        using (var f = new Fixture())
        {
            f.Car.Speed = 3;
            f.Step(3);
            f.Press(ActionKind.Exit);
            f.Bus.Emit(new Intent(ActionKind.Exit,new Truck(101,101),0));
            f.Step(10);
            Require(f.Events.Contains(("people-blocked-exit",false)), "Unsafe submitted intent must fail");
            f.Absent("exit");
        }
        using (var f = new Fixture())
        {
            // A stale packet, an unsolicited state and a genuine seated rig do not prove boarding.
            var other = new Truck(102,102);
            var home = new Truck(101,101);
            f.Bus.Emit(new Decision(new Request(99,1,12,new Intent(ActionKind.Board,other,1)),true,"PRIVATE"));
            f.Bus.Emit(new TruckView(other,2,default,0));
            f.Bus.Emit(new CrewState(1,Mode.Riding,home,other,1,default));
            f.Step(6,b => b.Emit(new TruckView(other,2,default,0)));
            f.Absent("board");
            f.Absent("passenger-follow");
            f.Absent("passenger-suppression");
        }
    }

    private static void Convoy()
    {
        var link = new Link();
        using var driver = new Fixture(1,link);
        using var rider = new Fixture(2,link.Other!);
        void Pump(int count)
        {
            for (int n=0;n<count;n++)
            {
                driver.Step(1);
                rider.Step(1);
            }
        }
        Pump(10);
        rider.Press(ActionKind.Exit);
        Pump(6);
        rider.Pass("exit");
        rider.Axes = new(-1,0,0);
        Pump(10);
        rider.Axes = default;
        Pump(5);
        rider.Press(ActionKind.Board);
        Pump(4);
        driver.Press(ActionKind.Deny);
        Pump(10);
        driver.Pass("driver-decline");
        rider.Absent("board");
        driver.Absent("driver-approve");
        for (int i = 0; i < 4; i++) rider.SampleInput();
        rider.Press(ActionKind.Board);
        Pump(4);
        var prompt = driver.Session.Host.Module<HillCrew.Seats.SeatModule>().Prompt!.Value;
        var stale = prompt.Request with { Epoch = 99, Sequence = 10000 };
        driver.Bus.Emit(new Decision(stale,true,"PRIVATE"));
        rider.Bus.Emit(new Decision(stale,true,"PRIVATE"));
        Pump(2);
        driver.Absent("driver-approve");
        rider.Absent("board");
        driver.Press(ActionKind.Approve);
        Pump(5);
        driver.Pass("driver-approve");
        rider.Pass("board");
        rider.Absent("passenger-follow");
        rider.Absent("passenger-suppression");
        driver.Truck(1).Speed = rider.Truck(1).Speed = 5;
        driver.Truck(1).Z = rider.Truck(1).Z = 20;
        Pump(3);
        rider.Absent("passenger-follow");
        for (int n=0;n<25;n++)
        {
            rider.Truck(1).Z = driver.Truck(1).Z += .25f;
            driver.Step(1);
            rider.Step(1, b => b.Emit(new SeatPose(new Truck(101,101),1,default,default)));
        }
        rider.Absent("passenger-follow");
        rider.Absent("passenger-suppression");
        for (int n=0;n<24;n++)
        {
            rider.Truck(1).Z = driver.Truck(1).Z += .25f;
            rider.SampleInput();
            Pump(1);
        }
        rider.Pass("passenger-follow");
        rider.Pass("passenger-suppression");
        driver.Absent("passenger-suppression");
        rider.Press(ActionKind.Exit);
        Pump(10);
        rider.Pass("blocked-exit");
        rider.Absent("dismount");
        rider.Truck(1).Speed = driver.Truck(1).Speed = 0;
        Pump(6);
        rider.Press(ActionKind.Exit);
        Pump(6);
        rider.Pass("dismount");
        rider.Press(ActionKind.ReturnHome);
        Pump(6);
        rider.Pass("recover");
    }

    private struct Sample { public float Steering, Throttle; }

    // Two real network modules and an in-memory queue, without native networking.
    private sealed class Link : INetworkTransport
    {
        public readonly Link? Other;
        private readonly Queue<(byte[] Packet, bool Pose)> inbox = new();
        private readonly int remote;
        public Link(Link? parent=null)
        {
            remote = parent == null ? 2 : 1;
            Other = parent ?? new Link(this);
        }
        public int HostId => 1;
        public IReadOnlyCollection<int> Peers => new[] {remote};
        public void Send(int peer,byte[] packet,bool pose)
        {
            if (peer != remote) throw new Exception("Unexpected recipient");
            Other!.inbox.Enqueue((packet,pose));
        }
        public bool TryReceive(out int peer,out byte[] packet,out bool pose)
        {
            peer = remote;
            bool found = inbox.TryDequeue(out var msg);
            (packet,pose) = msg;
            return found;
        }
    }

    private sealed class Scene
    {
        public static Scene Instance { get; set; } = null!;
        public object NetworkRunner { get; }
        public Scene(int me, bool single)
        {
            NetworkRunner = new { IsRunning = true, IsSinglePlayer = single, IsServer = me == 1,
                LocalPlayer = new { RawEncoded = me } };
            SpawnedCharacters[1] = new(1);
            if (!single) SpawnedCharacters[2] = new(2);
        }
        public Dictionary<int, Car> SpawnedCharacters { get; } = new();
    }

    private readonly record struct XYZ(float x, float y, float z);

    private sealed class Car
    {
        public object Object { get; }
        public float Speed, Z;
        public readonly float X;
        public Car(int owner)
        {
            X = owner == 1 ? 0 : 4;
            Object = new { HasInputAuthority = true, InputAuthority = new { RawEncoded = owner }, Id = (uint)(100+owner) };
        }
        public object vehicleBase => this;
        public object transform => this;
        public XYZ position => new(X,0,Z);
        public object rigidbody => this;
        public XYZ linearVelocity => new(0,0,Speed);
    }

    private sealed class Fixture : IDisposable, IWalkingInput
    {
        public readonly ILiveCheck Checker = new PeopleCheck();
        public readonly GameSession Session;
        public readonly CrewBus Bus;
        private readonly Scene scene;
        public readonly Car Car;
        public Car Truck(int owner) => scene.SpawnedCharacters[owner];
        public WalkAxes Axes;
        public readonly List<(string Id, bool Ok)> Events = new();
        private long clock;
        public WalkAxes ReadAxes() => Axes;

        public Fixture(int me = 1, Link? link = null)
        {
            Scene.Instance = scene = new(me, link == null);
            Car = Truck(me);
            var game = new GameWorld(typeof(Scene), typeof(Car), null, null);
            Session = new GameSession(new CrewSettings(),game,_ => true,_ => false,_ => {},
                b => b.Register<IWalkingInput>(this));
            Session.Network = link;
            Session.Tick(0);
            Bus = Session.Host.Bus;
            Checker.Bind(Session,Bus, (id,ok,note) =>
            {
                Require(Regex.IsMatch(id,"^people-[a-z0-9-]+$") && id.Length <= 48 &&
                    note.Length is > 0 and <= 160 && !note.Contains("PRIVATE"), "Unsafe report");
                Events.Add((id,ok));
                Console.WriteLine($"{id} {ok} {note}");
            });
        }

        public void Press(ActionKind kind)
        {
            Bus.Emit(new Input(kind,true));
            Bus.Emit(new Input(kind,false));
        }

        public void SampleInput()
        {
            object sample = new Sample { Steering = 1, Throttle = 1 };
            if (!Session.Filter(Car,sample,Bus.Current.NowMs) ||
                sample is not Sample { Steering: 0, Throttle: 0 }) throw new Exception("Fixture input failed");
        }

        public void Step(int frames, Action<CrewBus>? inject = null)
        {
            for (int i = 0; i < frames; i++)
            {
                Scene.Instance = scene;
                Session.Tick(clock += 50);
                inject?.Invoke(Bus);
                Checker.Tick(clock);
                Checker.Tick(clock); // duplicate lab poll cannot count as another observation
            }
        }

        public void Pass(string id) => Require(Events.Count(e => e.Id == "people-" + id) == 1 &&
            Events.Contains(("people-" + id,true)), "Expected one pass for " + id);
        public void Absent(string id) => Require(Events.All(e => e.Id != "people-" + id), "Unexpected " + id);
        public void End() => Session.End();
        public void Dispose() { Checker.Dispose(); Session.Dispose(); }
    }
}
