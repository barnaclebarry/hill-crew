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

internal static class RigTests
{
    public static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
        }

        foreach (int driver in new[] { 1, 2 })
        {
            int rider = 3 - driver;
            Vec origin = new(-24, 11, 15);
            var truck = driver == 1 ? new Truck(101, 101) : new Truck(102, 102);
            var home = driver == 2 ? new Truck(101, 101) : new Truck(102, 102);
            using var rig = new DuoRig(driver, driver, origin);
            using var observer = new DuoRig(rider, driver, origin);
            var socket = rig.Sockets(rider).Single();
            Check(socket.Truck == truck && socket.World == new Vec(-22.9f,11.95f,15.4f), "socket");
            Check(rig.Anchors(rider, socket with { Index = 2 }).Count == 0, "foreign socket");
            var anchor = rig.Anchors(rider, socket).Single();
            var target = anchor.At(1);
            Check(target.World == new Vec(-22.3f,12.05f,18.3f) &&
                (driver == 1 ? target.Kind == TargetKind.Tree && target.ObjectId == 0 :
                    target.Kind == TargetKind.Portable && target.ObjectId == 202), "anchor");
            rig.Move(3);
            rig.Move(6);
            var moved = rig.Sockets(rider).Single();
            Check(moved.World.Z == 21.4f && rig.Anchors(rider, moved).Single().World.Z == 24.3f &&
                !rig.TryClip(truck, target), "absolute offset and stale target");
            rig.Move(0);
            var line = HookPoints.Preview(new(rider, anchor.World), socket, rig.Anchors(rider, socket));
            observer.Show(line);
            Check(line.CanClip && observer.Visible && GameObject.All.Count(o => !o.Dead) == 1 &&
                GameObject.All.Any(o => !o.Dead && o.Name.Contains("carried line")), "one carried line without a duplicate marker");
            observer.Hide(rider);
            Check(!observer.Visible && GameObject.All.All(o => o.Dead), "hide");
            observer.Show(line);

            Check(observer.TryRead(home, out var free) && !free.Attached && !observer.TryRead(truck, out _) &&
                !observer.TryClip(home, target) && !observer.TryClip(truck, target) && !rig.TryClip(home, target) &&
                !rig.TryClip(truck, target with { Socket = 2 }) &&
                !rig.TryClip(truck, target with { ObjectId = 99 }), "ownership and target guards");
            Check(rig.TryClip(truck, target) && !rig.TryClip(truck, target) && rig.Clips == 1, "single clip");
            Check(rig.TryRead(truck, out var attached) && attached.Attached && attached.LengthM == 3, "clip readback");
            Check(!observer.TryDetach(truck, attached.Cable) && !rig.TryDetach(home, attached.Cable) &&
                !rig.TryDetach(truck, attached.Cable + 1), "detach guards");
            observer.Dispose();
            Check(GameObject.All.All(o => o.Dead), "dispose");

            // Isolate the filter and motor from transport. Inject the same local bus events
            // for a remote stroke, then measure only the effective projected output.
            var player = new { RawEncoded = driver };
            var owner = new FusionPlayer
            {
                Object = new { InputAuthority = player, HasInputAuthority = true, Id = truck.NetworkId }
            };
            OverlandNetworkRunner.Instance = new
            {
                NetworkRunner = new { LocalPlayer = player, GameMode = "Single", IsRunning = true },
                SpawnedCharacters = new[] { owner }
            };
            using var session = new GameSession(new(), new(), _ => true, _ => false, Console.WriteLine, bus =>
            {
                bus.Register<IHookPort>(rig);
                bus.Register<IWinchPort>(rig);
                bus.Register<IFootGround>(new FlatGround());
                bus.Register<ISeatPort>(new Seats());
            }) { MotorBound = true };
            session.Tick(1000);
            var bus = session.Host.Bus;
            rig.Sample(session, owner, 1000);
            Check(rig.Steering && rig.Motor == Direction.Neutral, "fresh neutral");
            bus.Emit(new Control(truck, attached.Cable, 8, rider));
            bus.Emit(new DriveWinch(truck, attached.Cable, 8, Direction.In, 1400));
            rig.Sample(session, owner, 1050);
            Check(rig.Steering && rig.Motor == Direction.In && rig.Length == 2.9f, "pull");
            bus.Emit(new DriveWinch(truck, attached.Cable, 8, Direction.Neutral, 1100));
            rig.Sample(session, owner, 1100);
            Check(rig.Motor == Direction.Neutral && rig.Length == 2.9f, "stop");
            bus.Emit(new DriveWinch(truck, attached.Cable, 8, Direction.Out, 1550));
            rig.Sample(session, owner, 1125);
            Check(rig.Motor == Direction.Neutral && rig.Length == 2.9f, "a late pulse cannot reverse a stopped motor");
            bus.Emit(new Control(truck, attached.Cable, 9, rider));
            bus.Emit(new DriveWinch(truck, attached.Cable, 9, Direction.Out, 1550));
            rig.Sample(session, owner, 1150);
            Check(rig.Motor == Direction.Out && rig.TryRead(truck, out var reel) && reel.LengthM == 3, "pay");
            bus.Emit(new CrewState(driver, Mode.Walking, truck, default, -1, origin));
            rig.Sample(session, owner, 1200);
            Check(!rig.Steering, "walking axes");
            Check(rig.TryDetach(truck, attached.Cable) && rig.Detaches == 1 &&
                rig.TryRead(truck, out var empty) && !empty.Attached && empty.LengthM == 0, "detach readback");
            session.End();
            session.Tick(1250);
            rig.Sample(session, owner, 1250);
            Check(rig.Steering && rig.Motor == Direction.Neutral && bus != session.Host.Bus &&
                session.Host.Bus.GetService(typeof(IWinchPort)) == rig, "reconnect and neutral input");
            Check(rig.TryClip(truck, target) && !rig.TryDetach(truck, attached.Cable), "old cable rejected");
            Console.WriteLine($"PASS owner {driver}, rider {rider}, {anchor.Kind}");
        }
    }
}
