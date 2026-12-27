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
    private readonly List<object> roots = new();
    private CrewBus bus;
    private SeatModule seats;
    private object port, walk, lens, peer, wall, cab, floor, sideWall, left, right;
    private Anchor anchor;
    private int start = -1, next;
    private float fov, near, arm, shortArm, firstClear, leftGround, rightGround;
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
        var pose = Live.Call(walk, "Place", eye, Dt, (Func<Vector3, Vector3, float, float>)Clearance);
        var p = (Vector3)Live.Get(pose, "Position");
        var angles = new Vec((float)Live.Get(pose, "Pitch"), (float)Live.Get(pose, "Yaw"), 0);
        Check(Live.Invoke(port.GetType(), "SetPose", out _, Live.Get(lens, "transform"), new Vec(p.X, p.Y, p.Z), angles));
        Check(Vector3.Distance(Vector(Read(lens, "forward")), Vector3.UnitZ) < .001f);
        arm = eye.Z - Read(lens).Z;
    }

    private float Ground(object camera, int side)
    {
        var p = Read(camera);
        var ray = Read(camera, "forward");
        Check(ray.Y < -.99f && side * (p.X - Cab.X) > 1.25f);
        object[] args = { Live.Vector(p), Live.Vector(ray), Activator.CreateInstance(Unity("RaycastHit")),
            4f, ~(1 << 2), Enum.Parse(Unity("QueryTriggerInteraction"), "Ignore") };
        Check(Live.Call(Unity("Physics"), "Raycast", args) is true && Live.Same(Live.Get(args[2], "collider"), floor));
        Check(Live.TryPosition(Live.Get(args[2], "point"), out var hit));
        Check(side * (hit.X - Cab.X) is > 1.25f and < 1.6f && MathF.Abs(hit.Y - Cab.Y) < .01f);
        return hit.X - Cab.X;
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
                    float limit = Read(peer).X - Cab.X;
                    Check(limit is > .7f and < .9f && MathF.Abs(Ground(lens, -1) - leftGround) < .01f);
                    Pass($"Synthetic hood floor rays {Mm(leftGround)}/{Mm(rightGround)} mm, passenger barrier {Mm(limit)} mm");
                    phase = "release";
                    seats.Dispose();
                    Check(MathF.Abs((float)Live.Get(lens, "fieldOfView") - fov) < .001f &&
                        MathF.Abs((float)Live.Get(lens, "nearClipPlane") - near) < .001f);
                    Dispose();
                }
            }
            if (n < 77) return false;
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
            if (next < Ids.Length) report(Ids[next++], false, $"f={frame} phase={phase} fault={fault} call={call} arm={Mm(arm)} mm");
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
