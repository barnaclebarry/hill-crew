using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

// Unity transforms and physics, synthetic vehicle and mouse samples. Never emit
// a local seat transition, read an input device, tag a main camera or render a
// scene. Both lens components stay disabled on private inactive roots.
internal sealed class ViewEngine : IEngineCase
{
    private static readonly string[] Ids = { "engine-view-eye", "engine-view-wall",
        "engine-view-recovery", "engine-view-hood", "engine-view-cleanup" };
    private static readonly Vec Eye = new(-271, 704, 560);
    private static readonly Vec Cab = new(-250, 704, 560);
    private static readonly ViewInput Play = new(true, false, false) { AllowCursor = false };
    private const float Dt = 1f / 30;
    private const float Rad = MathF.PI / 180, WallFace = 1.27f, WallEnd = 1.4f;
    private static readonly Quaternion Road = Quaternion.CreateFromYawPitchRoll(-32 * Rad, -13 * Rad, 8 * Rad);
    private static readonly Vector3 HoodPoint = new(0, 1.45f, .75f);
    private readonly List<object> roots = new();
    private CrewBus bus;
    private SeatModule seats;
    private object port, walk, lens, peer, wall, cab, floor, sideWall, left, right;
    private Anchor anchor;
    private int start = -1, next;
    private float fov, near, arm, shortArm, firstClear, leftGround, rightGround;
    private float flatLimit, maxDrift, sideGap = 1, aftGap = 1;
    private bool released, cleanupFailed;
    private string phase = "setup";

    // The native 27598189 trial hood's measured offset. This fixture must not
    // instantiate or bind an actual vehicle or a game camera controller.
    private sealed class Anchor
    {
        internal object transform;
        public object GetLookDownOffset(float amount) =>
            Live.Vector(new(0, .19283628f * amount, .22981334f * amount));
    }

    private static Type Unity(string name) => Live.TypeOf("UnityEngine." + name) ?? throw new MissingMemberException();
    private static Type Model(string name) => typeof(SeatModule).Assembly.GetType("HillCrew.Seats." + name, true);
    private static object Motion(float x = 0, float y = 0) =>
        Activator.CreateInstance(Model("Pointer"), x, y, 0f, false, false);
    private static void Check(bool ok) { if (!ok) throw new InvalidOperationException(); }
    private static int Mm(float n) => (int)MathF.Round(Math.Clamp(n * 1000, -9999, 9999));
    private static Vector3 Vector(Vec v) => new(v.X, v.Y, v.Z);
    private static Vec Read(object item, string member = "position")
    {
        Check(Live.TryPosition(Live.Get(Live.Get(item, "transform"), member), out var value));
        return value;
    }

    private object Root(string name, Vec position)
    {
        var go = Activator.CreateInstance(Unity("GameObject"), "HillCrew.Lab.View." + name);
        roots.Add(go);
        Check(Live.Alive(go) && Live.Invoke(Unity("Object"), "DontDestroyOnLoad", out _, go) &&
            Live.Invoke(go, "SetActive", out _, false) &&
            Live.Set(Live.Get(go, "transform"), "position", Live.Vector(position)));
        return go;
    }

    private static object Add(object root, string name)
    {
        var type = Unity(name);
        var native = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", type) ?? type;
        var added = Live.Call(root, "AddComponent", native);
        var item = type.IsInstanceOfType(added) ? added : Live.Component(root, type);
        Check(Live.Alive(item));
        return item;
    }

    private object Lens(string name)
    {
        var camera = Add(Root(name, Eye), "Camera");
        Check(Live.Set(camera, "enabled", false) && Live.Get(camera, "isActiveAndEnabled") is false);
        return camera;
    }

    private object Box(string name, Vec position, Vec size, bool active = true)
    {
        var go = Root(name, position);
        var box = Add(go, "BoxCollider");
        Check(Live.Set(box, "size", Live.Vector(size)) && Live.Get(box, "isTrigger") is false &&
            Live.Invoke(go, "SetActive", out _, active));
        return box;
    }

    private object Hood(bool passenger)
    {
        var model = Activator.CreateInstance(Model("HoodLook"), true);
        Check(Live.Invoke(model, "Configure", out _, cab, anchor, null, passenger) &&
            Live.Invoke(model, "Read", out _, true, Motion()));
        return model;
    }

    private void Setup()
    {
        bus = new CrewBus(new Frame(1, 31, false, 0, Dt));
        seats = new SeatModule();
        seats.Bind(bus);
        port = Live.Get(seats, "runtime");
        walk = Live.Get(port, "walk");
        phase = "owned-lenses";
        lens = Lens("Walker");
        peer = Lens("Passenger");
        fov = (float)Live.Get(lens, "fieldOfView");
        near = (float)Live.Get(lens, "nearClipPlane");
        Check(Live.Invoke(port, "SaveLens", out _, lens) && Live.Set(lens, "fieldOfView", 68f) &&
            Live.Set(lens, "nearClipPlane", .045f) && Live.Invoke(walk, "Exit", out _, 0f) &&
            MathF.Abs((float)Live.Get(lens, "fieldOfView") - 68) < .001f &&
            MathF.Abs((float)Live.Get(lens, "nearClipPlane") - .045f) < .001f);
        phase = "owned-course";
        wall = Box("Wall", Eye with { Z = Eye.Z - 1.05f }, new(3, 3, .2f));
        floor = Box("Ground", Cab with { Y = Cab.Y - .2f }, new(8, .4f, 8));
        sideWall = Box("Barrier", Cab with { X = Cab.X + 1.1f, Y = Cab.Y + 1.5f }, new(.2f, 3, 4), false);
        cab = Root("Cab", Cab);
        var hood = Root("Hood", Cab with { Y = Cab.Y + 1.45f, Z = Cab.Z + .75f });
        anchor = new Anchor { transform = Live.Get(hood, "transform") };
        phase = "hood-binding";
        left = Hood(false);
        right = Hood(true);
    }

    private float Clearance(Vector3 origin, Vector3 direction, float length) =>
        (float)Live.Call(port, "Clearance", origin, direction, length);

    private void Walk(Vec eye, bool toggle)
    {
        // Call the production solver, collision adapter and pose writer separately
        // so the engine case never follows the normal Camera.main lookup.
        Check(Live.Invoke(walk, "Read", out _, Play with { Toggle = toggle }, Motion()));
        // The standing case uses the production defaults for optional stances.
        // Keep the real headroom cast and fail if a required argument is added.
        var place = walk.GetType().GetMethod("Place") ?? throw new MissingMethodException();
        var parameters = place.GetParameters();
        var args = new object[parameters.Length];
        args[0] = eye;
        args[1] = Dt;
        args[2] = (Func<Vector3, Vector3, float, float>)Clearance;
        for (int i=3; i<args.Length; i++)
        {
            Check(parameters[i].HasDefaultValue);
            args[i] = parameters[i].Name=="headroom" ? args[2] : parameters[i].DefaultValue;
        }
        var pose = place.Invoke(walk,args);
        var p = (Vector3)Live.Get(pose, "Position");
        var angles = new Vec((float)Live.Get(pose, "Pitch"), (float)Live.Get(pose, "Yaw"), 0);
        Check(Live.Invoke(port.GetType(), "SetPose", out _, Live.Get(lens, "transform"), new Vec(p.X, p.Y, p.Z), angles));
        Check(Vector3.Distance(Vector(Read(lens, "forward")), Vector3.UnitZ) < .001f);
        arm = eye.Z - Read(lens).Z;
    }

    private static Vec Hit(Vec p, Vec ray, object expected)
    {
        object[] args = { Live.Vector(p), Live.Vector(ray), Activator.CreateInstance(Unity("RaycastHit")),
            4f, ~(1 << 2), Enum.Parse(Unity("QueryTriggerInteraction"), "Ignore") };
        Check(Live.Call(Unity("Physics"), "Raycast", args) is true && Live.Same(Live.Get(args[2], "collider"), expected));
        Check(Live.TryPosition(Live.Get(args[2], "point"), out var hit));
        return hit;
    }

    private float Ground(object camera, int side)
    {
        var p = Read(camera);
        var ray = Read(camera, "forward");
        Check(ray.Y < -.99f && side * (p.X - Cab.X) > 1.25f);
        var hit = Hit(p, ray, floor);
        Check(side * (hit.X - Cab.X) is > 1.25f and < 1.6f && MathF.Abs(hit.Y - Cab.Y) < .01f);
        return hit.X - Cab.X;
    }

    private static Vector3 RoadPoint(Vector3 p) => Vector(Cab) + Vector3.Transform(p, Road);

    private static void Place(object item, Vector3 position, Quaternion rotation)
    {
        var tr = Live.Get(item, "transform");
        var q = Activator.CreateInstance(Unity("Quaternion"), rotation.X, rotation.Y, rotation.Z, rotation.W);
        Check(Live.Set(tr, "position", Live.Vector(new(position.X, position.Y, position.Z))) &&
            Live.Set(tr, "rotation", q));
    }

    private void Ramp()
    {
        // Reuse the flat course. Re-enable the colliders in place, then leave
        // three updates before querying. Do not force a global physics sync.
        var ground = Live.Get(floor, "gameObject");
        var barrier = Live.Get(sideWall, "gameObject");
        Check(Live.Invoke(ground, "SetActive", out _, false) && Live.Invoke(barrier, "SetActive", out _, false));
        Place(ground, RoadPoint(new(0, -.2f, 0)), Road);
        Place(barrier, RoadPoint(new(WallFace + .1f, 1.5f, WallEnd / 2)), Road);
        Check(Live.Set(sideWall, "size", Live.Vector(new(.2f, 3, WallEnd))) &&
            Live.Invoke(ground, "SetActive", out _, true) && Live.Invoke(barrier, "SetActive", out _, true));
    }

    private static bool Down(int step, int side) =>
        step < 10 || step is >= 35 and < 58 or >= 66 || side < 0 && step is >= 20 and < 28;

    private void Aim(int step, int side, object look, object camera)
    {
        // One mouse delta per change, no re-aiming between steps. Alternate
        // 172 degrees aft and 83 down with a horizontal view straight out.
        int change = Down(step, side) == Down(step - 1, side) ? 0 : Down(step, side) ? 1 : -1;
        Check(Live.Invoke(look, "Read", out _, true, Motion(side * 410 * change, -415 * change)) &&
            Live.Invoke(look, "Render", out _, camera, cab, anchor, Dt));
    }

    private void Sightline(int step, int side, object camera, Vector3 origin, Quaternion inverse)
    {
        Vector3 Local(Vec point) => Vector3.Transform(Vector(point) - origin, inverse);
        var eye = Read(camera);
        var ray = Read(camera, "forward");
        var p = Local(eye);
        var aim = Vector3.Transform(Vector(ray), inverse);
        bool down = Down(step, side);
        float yaw = side * (down ? 172 : 90) * Rad, pitch = down ? 83 * Rad : 0;
        var expected = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var across = Vector3.Transform(Vector(Read(camera, "right")), inverse);
        Check(Vector3.Distance(aim, expected) < .002f &&
            Vector3.Distance(across, new(MathF.Cos(yaw), 0, -MathF.Sin(yaw))) < .002f &&
            Live.Call(Unity("Physics"), "CheckSphere",
            Live.Vector(eye), .18f, ~(1 << 2), Enum.Parse(Unity("QueryTriggerInteraction"), "Ignore")) is false);
        // The driver's side stays clear throughout. Verify both seats before
        // and after the wall, allowing for glancing hits at its two corners.
        if (side < 0 || step <= 18 || step >= 63)
        {
            maxDrift = MathF.Max(maxDrift, Vector3.Distance(p, new(side * 1.35f, 1.6428363f, .25f)));
            Check(maxDrift < .004f);
            if (down)
            {
                var hit = Local(Hit(eye, ray, floor));
                Check(MathF.Abs(hit.X - (side < 0 ? leftGround : rightGround)) < .005f &&
                    MathF.Abs(hit.Y) < .005f && MathF.Abs(hit.Z - .05f) < .01f);
            }
        }
        else if (step is >= 29 and <= 44)
        {
            // A short first leg must keep the eye forward of the cab.
            float gap = WallFace - Vector3.Transform(Vector(eye) - Vector(Cab), Quaternion.Conjugate(Road)).X;
            sideGap = MathF.Min(sideGap, gap);
            Check(gap is > .19f and < .22f && MathF.Abs(p.Z - HoodPoint.Z) < .005f);
            if (!down) Check(Vector3.Distance(Vector(eye), Vector(Hit(eye, ray, sideWall))) is > .19f and < .22f);
        }
        else if (step is >= 54 and <= 60)
        {
            // Past the end, the lateral path clears first. The aft leg still
            // has to stop at the far end of the same physical barrier.
            float gap = Vector3.Transform(Vector(eye) - Vector(Cab), Quaternion.Conjugate(Road)).Z - WallEnd;
            aftGap = MathF.Min(aftGap, gap);
            Check(gap is > .19f and < .22f && MathF.Abs(p.X - 1.35f) < .005f);
        }
    }

    private void Drive(int step)
    {
        // Kinematic bicycle arc on the stationary incline, 2.5 m wheelbase
        // and fixed 7 degree steering at 1.8 m/s. Only the private rig moves.
        float radius = 2.5f / MathF.Tan(7 * Rad);
        float turn = (step - 38) * 1.8f * Dt / radius;
        var origin = RoadPoint(new(radius * (1 - MathF.Cos(turn)), 0, radius * MathF.Sin(turn)));
        var rotation = Road * Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);
        var hood = origin + Vector3.Transform(HoodPoint, rotation);
        phase = "curve-poses";
        Place(cab, origin, rotation);
        Place(anchor, hood, rotation);
        Aim(step, -1, left, lens);
        Aim(step, 1, right, peer);
        Check(Vector3.Distance(Vector(Read(cab)), origin) < .001f &&
            Vector3.Distance(Vector(Read(anchor)), hood) < .001f &&
            Vector3.Distance(Vector(Read(cab, "forward")), Vector3.Transform(Vector3.UnitZ, rotation)) < .001f);
        phase = "curve-left";
        Sightline(step, -1, lens, origin, Quaternion.Conjugate(rotation));
        phase = "curve-right";
        Sightline(step, 1, peer, origin, Quaternion.Conjugate(rotation));
    }

    private void Inspect(int n)
    {
        if (n == 47) Check(Live.Invoke(left, "Read", out _, true, Motion(-860, -415)));
        if (n == 52) Check(Live.Invoke(right, "Read", out _, true, Motion(860, -415)));
        phase = "driver-render";
        Check(Live.Invoke(left, "Render", out _, lens, cab, anchor, Dt));
        phase = "passenger-render";
        Check(Live.Invoke(right, "Render", out _, peer, cab, anchor, Dt));
        if (n == 51)
        {
            phase = "independent-hood";
            Check(Read(lens, "forward").Y < -.99f && Read(peer, "forward").Z > .999f &&
                MathF.Abs(Read(peer).X - Cab.X) < .005f);
        }
        if (n == 71)
        {
            phase = "left-ground";
            leftGround = Ground(lens, -1);
            phase = "right-ground";
            rightGround = Ground(peer, 1);
            Check(Live.Invoke(Live.Get(sideWall, "gameObject"), "SetActive", out _, true));
        }
    }

    public bool Step(int frame, Action<string, bool, string> report)
    {
        void Pass(string detail) => report(Ids[next++], true, detail);
        try
        {
            if (start < 0) { start = frame; Setup(); return false; }
            int n = frame - start;
            if (n < 3) return false;
            if (n < 8)
            {
                phase = "eye";
                var target = Eye with { X = Eye.X + (n % 2 == 0 ? -.3f : .3f), Z = Eye.Z + (n % 3 - 1) * .2f };
                Walk(target, false);
                Check(Vector3.Distance(Vector(Read(lens)), Vector(target)) < .002f);
                if (n == 7) Pass("Owned Unity eye held level through forward, reverse and lateral offsets");
            }
            else if (n <= 14)
            {
                phase = "boom-wall";
                Walk(Eye, n == 8);
                // 950 mm to the near face less 180 mm radius and 25 mm clearance.
                Check(MathF.Abs(arm - .745f) < .025f);
                if (n == 14)
                {
                    shortArm = arm;
                    Check(Live.Invoke(Live.Get(wall, "gameObject"), "SetActive", out _, false));
                    Pass($"Solid wall shortened follow arm to {Mm(arm)} mm");
                }
            }
            else if (n is >= 17 and <= 46)
            {
                phase = "boom-clear";
                float prior = arm;
                Walk(Eye, false);
                if (n == 17) firstClear = arm;
                Check(arm >= prior && arm <= 4.251f && firstClear > shortArm && firstClear < 2);
                if (n == 46)
                {
                    Check(MathF.Abs(arm - 4.25f) < .003f);
                    Pass($"First clear {Mm(firstClear)} mm then {Mm(arm)} mm after 30 steps");
                }
            }
            else if (n is >= 47 and <= 74)
            {
                phase = "paired-hood";
                Inspect(n);
                if (n == 74)
                {
                    phase = "right-wall";
                    flatLimit = Read(peer).X - Cab.X;
                    Check(flatLimit is > .7f and < .9f && MathF.Abs(Ground(lens, -1) - leftGround) < .01f);
                    phase = "ramp";
                    Ramp();
                }
            }
            else if (n is >= 78 and <= 154)
            {
                Drive(n - 78);
                if (n == 154)
                {
                    Pass($"Synthetic rays {Mm(leftGround)}/{Mm(rightGround)} mm, barrier {Mm(flatLimit)} mm, " +
                        $"77 steps 13 deg pitch 8 bank 7 steer, drift {Mm(maxDrift)} mm, side/aft gap {Mm(sideGap)}/{Mm(aftGap)} mm");
                    phase = "release";
                    seats.Dispose();
                    Check(MathF.Abs((float)Live.Get(lens, "fieldOfView") - fov) < .001f &&
                        MathF.Abs((float)Live.Get(lens, "nearClipPlane") - near) < .001f);
                    Dispose();
                }
            }
            if (n < 157) return false;
            phase = "cleanup";
            Check(!cleanupFailed && roots.Count == 7 && roots.TrueForAll(root => !Live.Alive(root)));
            Pass("Original lens settings restored and all seven private roots destroyed");
            return true;
        }
        catch (Exception error)
        {
            string fault = error.GetBaseException() switch
            {
                MissingMemberException => "projection", InvalidCastException => "cast",
                InvalidOperationException => "assertion", NullReferenceException => "missing",
                _ => error.GetBaseException().GetType().Name
            };
            // Keep failures diagnosable without exporting game names or paths.
            var frames = new System.Diagnostics.StackTrace(error.GetBaseException(), false);
            string call = "";
            foreach (var entry in frames.GetFrames())
            {
                var method = entry.GetMethod();
                if (method?.DeclaringType?.Assembly != typeof(SeatModule).Assembly) continue;
                call = method.Name;
                if (call is "Invoke" or "Get" or "Call" or "Set") continue;
                break;
            }
            if (next < Ids.Length) report(Ids[next++], false,
                $"f={frame} phase={phase} fault={fault} call={call} arm={Mm(arm)} drift={Mm(maxDrift)} gap={Mm(sideGap)}/{Mm(aftGap)} mm");
            while (next < Ids.Length) report(Ids[next++], false, "View prerequisite failed");
            Dispose();
            return true;
        }
    }

    public void Dispose()
    {
        if (released) return;
        released = true;
        try { seats?.Dispose(); } catch (Exception) { cleanupFailed = true; }
        try { bus?.Dispose(); } catch (Exception) { cleanupFailed = true; }
        foreach (var root in roots)
        {
            try
            {
                if (!Live.Alive(root)) continue;
                Check(Live.Invoke(root, "SetActive", out _, false) &&
                    (Live.Invoke(Unity("Object"), "Destroy", out _, root) ||
                     Live.Invoke(Unity("Object"), "Destroy", out _, root, 0f)));
            }
            catch (Exception) { cleanupFailed = true; }
        }
    }
}
