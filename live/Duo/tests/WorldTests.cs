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
    // The managed course contains axis-aligned boxes. Cast against those
    // actual dimensions, including the finite ends of the door sightline.
    public static partial class Physics
    {
        // Managed preflight of the optional Duo layout. Resolve actual box
        // tops for floor rays and sphere-to-box overlap for the low curbs.
        // No corresponding physics override is compiled into the lab DLL.
        private static IEnumerable<BoxCollider> Solids()=>GameObject.All.Where(o=>o.active && !o.Dead && o.layer==0)
            .SelectMany(o=>o.Components.OfType<BoxCollider>()).Where(b=>!b.Dead && b.enabled);

        internal static void UseTestCurbs()
        {
            Exterior=(from,direction,length)=>
            {
                if (direction.y!=-1) return null;
                float nearest=length;
                RaycastHit? result=null;
                foreach(var box in Solids())
                {
                    var p=box.owner.transform.position;
                    float y=p.y+box.size.y*.5f;
                    if (MathF.Abs(p.x-from.x)>box.size.x*.5f || MathF.Abs(p.z-from.z)>box.size.z*.5f ||
                        from.y<y || from.y-y>nearest) continue;
                    nearest=from.y-y;
                    result=new RaycastHit(new Vector3(from.x,y,from.z),new Vector3(0,1,0),null,box);
                }
                return result;
            };
            OverlapBank=(from,radius)=>
            {
                foreach(var box in Solids())
                {
                    var p=box.owner.transform.position;
                    float dx=MathF.Max(0,MathF.Abs(from.x-p.x)-box.size.x*.5f);
                    float dz=MathF.Max(0,MathF.Abs(from.z-p.z)-box.size.z*.5f);
                    float dy=MathF.Max(0,from.y-p.y-box.size.y*.5f);
                    if(dx*dx+dy*dy+dz*dz<=radius*radius) return true;
                }
                return false;
            };
        }

        public static bool Linecast(Vector3 from, Vector3 to, out RaycastHit hit,
            int mask, QueryTriggerInteraction triggers)
        {
            hit = default;
            float nearest = float.PositiveInfinity;
            foreach (var item in GameObject.All)
            {
                if (item.Dead || !item.active || (mask & (1 << item.layer)) == 0) continue;
                foreach (var box in item.Components.OfType<BoxCollider>())
                {
                    if (box.Dead || !box.enabled) continue;
                    float start = 0, end = 1;
                    bool Clip(float a, float b, float center, float size)
                    {
                        float lo = center - size / 2, hi = center + size / 2;
                        if (a == b) return a >= lo && a <= hi;
                        float u = (lo - a) / (b - a), v = (hi - a) / (b - a);
                        start = MathF.Max(start, MathF.Min(u, v));
                        end = MathF.Min(end, MathF.Max(u, v));
                        return start <= end;
                    }
                    var p = item.transform.position;
                    if (!Clip(from.x,to.x,p.x,box.size.x) || !Clip(from.y,to.y,p.y,box.size.y) ||
                        !Clip(from.z,to.z,p.z,box.size.z) || start >= nearest) continue;
                    nearest = start;
                    float At(float a,float b) => a + (b - a) * start;
                    hit = new RaycastHit(new Vector3(At(from.x,to.x),At(from.y,to.y),At(from.z,to.z)),
                        default, null, box);
                }
            }
            return float.IsFinite(nearest);
        }
    }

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

    private static void CheckDoorRay(Vec ground, object cab)
    {
        var eye = ground with { X=ground.X+2.1f, Y=ground.Y+1.55f };
        var door = ground with { X=ground.X+1.1f, Y=ground.Y+1.50f, Z=ground.Z+.25f };
        bool Clear() => Live.Call(Live.TypeOf("HillCrew.Host.InteractionTarget"),"DoorClear",eye,door,cab) is true;
        Check(Clear(), "door above floor");
        var wall = new GameObject("Duo test wall");
        try
        {
            var box = (BoxCollider)wall.AddComponent(typeof(BoxCollider));
            box.size = new Vector3(.10f,2,1);
            wall.transform.position = new Vector3(ground.X+1.6f,ground.Y+1,ground.Z);
            Check(!Clear(), "wall between walker and door");
            wall.layer = 2;
            Check(Clear(), "ignore-raycast geometry");
            wall.layer = 0;
            wall.transform.position = new Vector3(ground.X+.5f,ground.Y+1,ground.Z);
            Check(Clear(), "wall beyond door");
        }
        finally { UnityEngine.Object.Destroy(wall); }
    }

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
        CheckDoorRay(ground,bus.FindTruck(Id(driver)));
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
