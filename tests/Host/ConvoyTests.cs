using System;
using System.Linq;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests;

internal static partial class Program
{
    static partial void TestRuntime()
    {
        Travel(1);
        Travel(2);
        MoreScenarios();
    }

    static partial void MoreScenarios();

    private sealed class Convoy : IDisposable
    {
        public readonly Peer One, Two, Driver, Rider;
        public long Now;
        public Vec Position;
        public float Speed;
        public Convoy(int driver)
        {
            One = new Peer(1, driver);
            Two = new Peer(2, driver);
            One.Other = Two;
            Two.Other = One;
            Driver = driver == 1 ? One : Two;
            Rider = Driver.Other;
            // The second peer has a different clock origin.
            Advance(10);
        }

        public void Advance(int frames = 4)
        {
            for (int i = 0; i < frames; i++)
            {
                Now += 25;
                One.Step(Now, Position, Speed);
                Two.Step(Now + 3700, Position, Speed);
            }
        }

        public void Walk(float x, float z, int frames)
        {
            Rider.Axes = new(x, z, 0);
            Advance(frames);
            Rider.Axes = default;
            Advance(8);
        }

        public void Assert(bool condition, string what)
        {
            if (!condition)
                throw new Exception($"P{Driver.Me} driver +{Now}ms {what}\nRider feet {Rider.Feet}\n" +
                    string.Join("\n", new[] { One, Two }.Select(p => $"P{p.Me} " + string.Join(" | ", p.Trace.TakeLast(18)))));
            Check(true, $"P{Driver.Me} driving | {what}");
        }

        public void Board(bool deny)
        {
            Rider.Duplicate = true;
            Rider.Tap(ActionKind.Board);
            Advance();
            Assert(Driver.Seats.Prompt?.Request.Intent.Kind == ActionKind.Board, "one driver prompt, duplicated packets");
            Driver.Tap(deny ? ActionKind.Deny : ActionKind.Approve);
            Advance();
            Rider.Duplicate = false;
            if (deny)
            {
                Assert(Rider.Self.Mode == Mode.Walking && Rider.Body && Driver.Seats.Prompt == null, "denial keeps the walker outside");
                return;
            }
            Assert(Rider.Self.Mode == Mode.Riding && Rider.Self.Current == Driver.Home && Rider.Self.Seat == 1 &&
                Driver.People[Rider.Me] == Rider.Self, "passenger reservation agrees");
            Assert(Rider.Parked && !Driver.Parked && Rider.Following == Driver.Home && !Rider.Body &&
                Rider.Seats.SuppressDriving && !Driver.Seats.SuppressDriving, "only the passenger home is parked, driving and camera separated");
            Assert(Driver.Humans[Rider.Me].Seated && Rider.Humans[Rider.Me].Seated, "seat pose on both clients");
        }

        public void Access()
        {
            Rider.Tap(ActionKind.RequestControl);
            Advance();
            Assert(Driver.Seats.Prompt?.Request.Intent.Kind == ActionKind.RequestControl, "driver must approve winch control");
            Driver.Tap(ActionKind.Approve);
            Advance();
            Assert(Rider.Grants[Driver.Home].Operator == Rider.Me && Driver.Grants[Driver.Home] == Rider.Grants[Driver.Home],
                "matching grant and cable at both endpoints");
        }

        public void Dispose() { One.Dispose(); Two.Dispose(); }
    }

    private static void Travel(int driver)
    {
        using var trip = new Convoy(driver);
        var passenger = trip.Rider;
        var vehicle = trip.Driver;
        int rider = passenger.Me;
        trip.Assert(vehicle.Host.Complete && passenger.Host.Complete &&
            vehicle.People.Count == 2 && passenger.People.Count == 2, "two independent five-module endpoints");
        passenger.Tap(ActionKind.Exit);
        trip.Advance(8);
        trip.Assert(passenger.Self.Mode == Mode.Walking && passenger.Body && passenger.LookingAtWalker &&
            passenger.Humans[rider].Pieces.Length >= 10 && !vehicle.Humans[rider].Seated, "articulated walker visible locally and remotely");
        trip.Board(true);
        trip.Board(false);
        trip.Speed = 2;
        trip.Advance();
        passenger.Tap(ActionKind.Exit);
        trip.Advance();
        trip.Assert(passenger.Self.Mode == Mode.Riding && passenger.Parked, "unsafe moving exit refused");
        trip.Speed = 0;
        trip.Advance(8);
        passenger.Tap(ActionKind.Exit);
        trip.Advance(8);
        trip.Assert(passenger.Self.Mode == Mode.Walking && passenger.Self.Current == vehicle.Home, "walk from the occupied truck");
        trip.Walk(0, 1, 25);
        passenger.Tap(ActionKind.TakeHook);
        trip.Advance(10);
        trip.Assert(passenger.Lines.ContainsKey(rider) && vehicle.Lines.ContainsKey(rider) &&
            passenger.Humans[rider].Carrying && vehicle.Humans[rider].Carrying && vehicle.Cable == 0, "carry without force, rope and glove visible on both");
        passenger.Tap(ActionKind.Clip);
        trip.Advance();
        trip.Assert(vehicle.Clips == 0 && passenger.Lines.ContainsKey(rider), "remote tree cannot be clipped from bumper");
        trip.Walk(0, 1, 77);
        trip.Assert(passenger.Lines[rider].CanClip, "walked the line to the tree");
        passenger.Duplicate = true;
        passenger.Tap(ActionKind.Clip);
        trip.Advance(8);
        passenger.Duplicate = false;
        trip.Assert(vehicle.Clips == 1 && passenger.Clips == 0 && passenger.Readings[vehicle.Home].Cable == vehicle.Cable &&
            vehicle.Cable != 0 && passenger.Lines.Count == 0 && vehicle.Lines.Count == 0, "one clip on driver, reliable cable readback retires both previews");
        passenger.Key(ActionKind.ReelIn, true);
        trip.Advance();
        trip.Assert(vehicle.Buttons(vehicle.Bus.Current.NowMs) == default, "cannot operate before consent");
        passenger.Key(ActionKind.ReelIn, false);
        trip.Access();
        passenger.Key(ActionKind.ReelIn, true);
        trip.Advance(30);
        trip.Assert(vehicle.Buttons(vehicle.Bus.Current.NowMs) == new WinchButtons(true, false, false) &&
            vehicle.Drives.Count(d => d.Direction == Direction.In) >= 4, "hold sends repeated pull while driver has steering");
        passenger.Key(ActionKind.ReelIn, false);
        trip.Advance();
        trip.Assert(vehicle.Buttons(vehicle.Bus.Current.NowMs) == default && vehicle.Cable != 0, "release holds the cable");
        passenger.Key(ActionKind.PayOut, true);
        trip.Advance(6);
        trip.Assert(vehicle.Buttons(vehicle.Bus.Current.NowMs) == new WinchButtons(false, true, false), "pay out");
        passenger.Key(ActionKind.PayOut, false);
        trip.Advance();
        passenger.Duplicate = true;
        passenger.Tap(ActionKind.Detach);
        trip.Advance(8);
        passenger.Duplicate = false;
        trip.Assert(vehicle.Detaches == 1 && vehicle.Cable == 0 && !passenger.Readings[vehicle.Home].Attached, "one explicit detach");
        trip.Walk(0, -1, 102);
        trip.Walk(-1, 0, 10);
        trip.Board(false);
        foreach (float distance in new float[] { 50, 250, 1000 })
        {
            trip.Position = new Vec(0, 0, distance);
            trip.Advance();
            trip.Assert(passenger.Self.Mode == Mode.Riding && passenger.Following == vehicle.Home &&
                Math.Abs(passenger.Humans[rider].Hand.Z - distance) < 2 && passenger.Parked,
                $"seat follows {distance} m from home in fixture");
        }
        passenger.Blocked = true;
        trip.Advance(8);
        passenger.Tap(ActionKind.Exit);
        trip.Advance();
        trip.Assert(passenger.Self.Mode == Mode.Riding && !passenger.Body, "blocked door keeps seat");
        passenger.Blocked = false;
        passenger.Tap(ActionKind.Exit);
        trip.Advance(8);
        trip.Assert(passenger.Self.Mode == Mode.Walking && passenger.Feet.Z > 999, "exit at destination");
        passenger.Tap(ActionKind.ReturnHome);
        trip.Advance();
        trip.Assert(passenger.Self.Mode == Mode.Driving && passenger.MapsPushed == 1 && passenger.MapsPopped == 1 &&
            !passenger.Body && !passenger.Parked && passenger.Following == passenger.Home &&
            !passenger.Seats.SuppressDriving, "recover original controls, brake and camera exactly once");
    }
}
