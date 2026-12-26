using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Net;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;

namespace UnityEngine
{
    public class BoxCollider : Collider
    {
        public Vector3 size { get; set; }
        public static float Top
        {
            get
            {
                var box = GameObject.All.Where(o => o.active && !o.Dead)
                    .SelectMany(o => o.Components).OfType<BoxCollider>().Single();
                return box.owner.transform.position.y + box.size.y / 2;
            }
        }
    }
}

internal static class WorldTests
{
    private sealed class Offline : INetworkTransport
    {
        public int HostId => 1;
        public IReadOnlyCollection<int> Peers => new[] { 1, 2 };
        public void Send(int peer, byte[] packet, bool pose) { }
        public bool TryReceive(out int peer, out byte[] packet, out bool pose)
        {
            peer = 0;
            packet = null;
            pose = false;
            return false;
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Truck Id(int user) => new((uint)(100 + user), (uint)(100 + user));

    private static void Trial(int me, int driver)
    {
        using var course = new DuoWorld(me, driver);
        var game = course.Game;
        var ground = course.Origin;
        Check(GameObject.All.Count(o => o.Kept && !o.Dead) == 3 && BoxCollider.Top == ground.Y, "persistent roots");
        using (var session = new GameSession(new CrewSettings(), game, _ => true, _ => false,
            _ => { }, course.Register) { Network = new Offline() })
        {
            for (int n = 0; n < 2; n++)
            {
                session.Tick(100);
                session.Tick(625);
                Check(session.Host?.Complete == true && !session.Solo && session.Host.Bus.Current.IsHost == (me == 1),
                    "host identity after restart");
                Check(game.Count == 2 && game.LocalTruck == Id(me) && game.LocalPlayer == course.LocalPlayer &&
                    session.Filter(course.LocalPlayer, 0, 625), "local authority");
                session.End();
            }
        }

        // Supply crew snapshots locally to test both peers without a second transport.
        using var bus = new CrewBus(new Frame(1, me, me == 1, 0, 0));
        course.Register(bus);
        using var walker = new WalkerModule();
        using var seats = new SeatModule();
        walker.Bind(bus);
        seats.Bind(bus);
        var trucks = new Dictionary<int, TruckView>();
        bus.On<TruckView>(v => trucks[v.Driver] = v);
        Check(game.TryWorld(out var world) && game.Refresh(world, 0), "discovery");
        void Tick() => bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 50, DeltaSeconds = .05f }, game.Publish);
        Tick();
        int rider = 3 - driver;
        Check(trucks[driver] == new TruckView(Id(driver), driver, ground with { Y = ground.Y + .5f }, 0) &&
            trucks[rider] == new TruckView(Id(rider), rider, ground with { X = ground.X + 3.1f, Y = ground.Y + .5f }, 0),
            "parked truck identities and layout");

        ExitCheck exit = default;
        bus.On<ExitCheck>(e => exit = e);
        bus.Emit(new CrewState(rider, Mode.Riding, Id(rider), Id(driver), 1, ground));
        Tick();
        Check(course.Parked == (me == rider), "only local passenger parks");
        float Pelvis() => GameObject.All.Single(o => !o.Dead && o.Name == "HillCrew.Human." + rider)
            .transform.Children[0].transform.position.z;
        float start = Pelvis();
        foreach (float offset in new[] { 6f, 6f, 0f })
        {
            course.Move(offset);
            Tick();
            Check(MathF.Abs(Pelvis() - start - offset) < .001f && trucks[rider].Position.Z == ground.Z, "absolute cab motion");
        }
        if (me == rider)
        {
            Check(exit.Safe && exit.Ground.Y == ground.Y, "passenger exit");
            course.Forward = 1;
            bus.Emit(new CrewState(rider, Mode.Walking, Id(rider), Id(driver), -1, exit.Ground));
            for (int i = 0; i < 12; ++i) Tick();
            var body = GameObject.All.Single(o => !o.Dead && o.Name == "HillCrew.LocalWalker");
            Check(body.transform.position.z - exit.Ground.Z > 1 && course.Parked, "controller advanced");
        }
        bus.Restart(bus.Current with { Epoch = 2 }, "test");
        Check(!course.Parked && GameObject.All.All(o => o.Dead || o.Kept), "reset controls and avatars");
    }

    public static void Run()
    {
        for (int me = 1; me <= 2; ++me)
        for (int driver = 1; driver <= 2; ++driver)
        {
            Trial(me, driver);
            Check(GameObject.All.All(o => o.Dead), "course cleanup");
            Console.WriteLine($"PASS P{me}, P{driver} driving | projections, session restart, travel and cleanup (simulated Unity)");
        }
    }
}
