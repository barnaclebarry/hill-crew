#nullable enable
using System;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace UnityEngine
{
    public static class Application
    {
        public static bool isFocused = true;
    }
    public enum CursorLockMode { None, Confined, Locked }
    public static class Cursor
    {
        private static CursorLockMode mode = CursorLockMode.Confined;
        private static bool showing = true;
        public static int Locks, Visibility;
        public static CursorLockMode lockState { get => mode; set { Locks++; mode=value; } }
        public static bool visible { get => showing; set { Visibility++; showing=value; } }
    }

    // Null leaves the frame clock unavailable to tests that do not step it.
    public static class Time
    {
        public static int? frameCount { get; set; }
    }

    public sealed class Camera : Object
    {
        public static Camera main { get; } = new();
        public Transform transform { get; } = new();
        public float fieldOfView = 52;
        public float nearClipPlane = .3f;
    }
}

namespace UnityEngine.InputSystem
{
    public sealed class Mouse
    {
        public static Mouse current { get; } = new();
        public sealed class Control
        {
            public Vector3 Value;
            public Vector3 ReadValue() => Value;
            public bool isPressed { get; set; }
        }
        public Control delta { get; } = new();
        public Control scroll { get; } = new();
        public Control leftButton { get; } = new();
        public Control rightButton { get; } = new();
    }
}

internal static partial class Spec
{
    private static readonly ViewInput Play = new(true, false, false);
    private static void EyeTest(CrewBus bus, CameraFollowUpdater chase)
    {
        // Synthetic reduction of 0.3.0: sending travel yaw 70 turned the chase
        // target by 70 degrees in one update. Repeat without any mouse motion.
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var camera = Camera.main;
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(2, 3, 4) &&
            camera.transform.eulerAngles == default && camera.fieldOfView == 68 &&
            Cursor.lockState == CursorLockMode.Locked && !Cursor.visible, "Eye pass owns only local lens and cursor");
        var locks=Cursor.Locks;
        var changes=Cursor.Visibility;
        var radial=Play with { Focused=false, Radial=true };
        mouse.delta.Value=new(730,590,0);
        bus.Emit(radial);
        bus.Emit(radial);
        bus.Emit(Play with { Picking=true });
        mouse.delta.Value=default;
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.eulerAngles==default && locks==Cursor.Locks && changes==Cursor.Visibility &&
            Cursor.lockState==CursorLockMode.Locked && !Cursor.visible,
            "Eye, wheel, picker and return share one lock and suppress the stale delta");
        mouse.delta.Value = new(100, -50, 0);
        bus.Emit(Play);
        mouse.delta.Value = default;
        foreach (float yaw in new[] { 14, 194, -76, 104, 59, -121, 14 })
        {
            bus.Emit(new CameraTarget(new(3, 4, 5), yaw));
            bus.Emit(Play);
            bus.Emit(new RenderView());
            Check(chase.parent!.eulerAngles.y == 14 && camera.transform.eulerAngles == new Vector3(7, 14, 0),
                "W/S, A/D and diagonal reversal leave render yaw unchanged");
        }
        bus.Emit(Play with { Ui = true });
        camera.transform.position = new(7, 8, 9);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(7, 8, 9) && camera.fieldOfView == 52 &&
            camera.nearClipPlane == .3f && Cursor.visible && Cursor.lockState == CursorLockMode.Confined,
            "UI owns the camera and cursor");
        bus.Emit(Play with { Ui=true });
        Check(Cursor.Locks==locks+1 && Cursor.Visibility==changes+1,
            "native UI restores both fields once, including duplicate pause");
        bus.Emit(Play);
        Cursor.lockState=CursorLockMode.None;
        Cursor.visible=true;
        locks=Cursor.Locks;
        changes=Cursor.Visibility;
        bus.Emit(Play);
        bus.Emit(Play with { Ui=true });
        Check(locks==Cursor.Locks && changes==Cursor.Visibility && Cursor.lockState==CursorLockMode.None &&
            Cursor.visible,"an early native cursor handoff is not overwritten by a repeated sample or exit");
        Cursor.lockState=CursorLockMode.Confined;
        bus.Emit(Play with { AllowCursor=false });
        bus.Emit(radial with { AllowCursor=false });
        Check(Cursor.Locks==locks+1 && changes==Cursor.Visibility && Cursor.visible,
            "scripted views cannot hide or lock the real pointer");
        mouse.delta.Value = new(522, 520, 0);
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.eulerAngles == new Vector3(7, 14, 0), "No jump on UI close");
        mouse.delta.Value = default;
    }

    // Exercise the actual input projection and final camera writer on a fresh walker.
    private static void FollowAdapter(int hz)
    {
        using var bus = new CrewBus(new(3, 2, false, 0, 1f / hz));
        using var seats = new SeatModule();
        seats.Bind(bus);
        bus.Track(T2, new Vehicle());
        bus.Emit(Truck2);
        bus.Emit(Drive);
        bus.Emit(Walk);
        bus.Emit(new CameraTarget(new(0, 1.55f, 0), 0));
        var heading = default(LocalView);
        bus.On<LocalView>(v => heading = v);
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var lens = Camera.main.transform;
        int frame = 0;
        float Step(float dx = 0, bool left = false, bool right = false, float wheel = 0)
        {
            Time.frameCount = ++frame;
            mouse.leftButton.isPressed = left;
            mouse.rightButton.isPressed = right;
            mouse.delta.Value = new(dx, 0, 0);
            mouse.scroll.Value = new(0, wheel, 0);
            bus.Emit(Play with { Toggle = frame == 1, AllowCursor = false });
            bus.Emit(new RenderView());
            var p = lens.position;
            return new V(p.x, p.y - 1.4f, p.z).Length();
        }

        try
        {
            Step();
            // 1,800 pixels over one second turns +252 degrees, wrapping to -108.
            Step(left: true);
            for (int i = 0; i < hz; i++) Step(1800f / hz, left: true);
            Check(!heading.FirstPerson && !heading.Steer && MathF.Abs(heading.Yaw + 108) < .002f &&
                lens.eulerAngles.y == heading.Yaw, $"Left drag orbits across the yaw wrap at {hz} Hz");
            Step();
            Step(right: true);
            for (int i = 0; i < hz; i++) Step(-1800f / hz, right: true);
            Check(heading.Steer && MathF.Abs(heading.Yaw) < .002f && lens.eulerAngles.y == heading.Yaw,
                $"Right drag turns the walker at {hz} Hz");

            float arm = Step(wheel: -120);
            for (int i = 1; i < hz; i++) arm = Step();
            Check(MathF.Abs(arm - 4.8f) < .002f, $"Wheel sets the follow distance at {hz} Hz");
            Physics.FollowHit = new(.77f, new(new()));
            Check(MathF.Abs(Step() - .745f) < .001f, $"Follow arm stops short of a wall at {hz} Hz");
            Physics.FollowHit = null;
            arm = Step();
            var restored = lens.position;
            lens.position = default; // A later stock pass has rewritten the camera.
            bus.Emit(new RenderView());
            Check(arm is > .745f and < 2 && lens.position == restored,
                $"A second render restores the pose without advancing recovery at {hz} Hz");
            for (int i = 1; i < hz; i++) arm = Step();
            Check(MathF.Abs(arm - 4.8f) < .002f, $"Wall recovery retains the wheel setting at {hz} Hz");
        }
        finally
        {
            Time.frameCount = null;
            Physics.FollowHit = null;
            mouse.delta.Value = mouse.scroll.Value = default;
            mouse.leftButton.isPressed = mouse.rightButton.isPressed = false;
        }
    }

    private static void ViewTests()
    {
        foreach (int rate in new[] { 30, 60, 120 })
        {
            FollowAdapter(rate);
            float dt = 1f / rate;
            var view = new WalkingView();
            view.Exit(17);
            view.Read(Play, default);
            static float Clear(V point, V dir, float distance) => distance;
            Vec eye = new(0, 1.55f, 0);
            var turn = new Pointer(600f / rate, 0, 0, false, false);
            for (int f = 0; f < rate; f++) view.Read(Play, turn);
            Check(MathF.Abs(view.Yaw - 101) < .002f, "Rapid mouse turn has the same rate across frame rates");
            view.Read(Play with { Toggle = true }, default);
            var left = turn with { Left = true };
            view.Read(Play, left);
            view.Read(Play, left);
            Check(!view.FirstPerson && !view.Heading.Steer && view.Grab && view.Yaw > 101, "Left drag orbits");
            view.Read(Play, turn with { Right = true });
            Check(view.Heading.Steer, "Right drag steers");
            view.Read(Play, new(0, 0, -120, false, false));
            float yaw = view.Yaw, distance = view.Distance;
            Check(!view.Grab && MathF.Abs(distance - 4.8f) < .001f, "Scroll changes third-person distance");
            var stale = new Pointer(600, 700, 120, true, false);
            view.Read(new(false, false, true), stale);
            view.Read(Play, stale);
            view.Read(Play, stale);
            Check(view.Yaw == yaw && view.Distance == distance && !view.FirstPerson && !view.Grab,
                "Blur blocks toggles, held drags and wheel jumps");
            view.Read(Play, default);
            var picking = Play with { Picking = true };
            view.Read(picking, stale);
            view.Read(picking, stale);
            view.Read(Play, stale with { Wheel = 0 });
            view.Read(Play, stale with { Wheel = 0 });
            Check(!view.Grab && view.Yaw == yaw && view.Distance == distance,
                "Point picker owns left and wheel, including the confirming press");
            var right = turn with { Right = true, Wheel = 120 };
            view.Read(picking, right);
            view.Read(picking, right);
            Check(view.Heading.Steer && view.Yaw > yaw && view.Distance == distance,
                "Right look remains available while the picker owns zoom");
            yaw = view.Yaw;
            view.Read(Play, default);
            for (int f = 0; f < rate * 5; f++)
            {
                eye = (f / rate) switch
                {
                    0 => eye with { Z = eye.Z + dt }, 1 => eye with { Z = eye.Z - dt },
                    2 => eye with { X = eye.X + dt }, 3 => eye with { X = eye.X - dt }, _ => eye
                };
                view.Read(Play, default);
                Check(view.Place(eye, dt, Clear).Yaw == yaw, "No five-second unintended rotation");
            }
            var pivot = new V(eye.X, 1.4f, eye.Z);
            var wall = view.Place(eye, dt, (_, _, _) => .38f);
            Check(V.Distance(pivot, wall.Position) <= .381f, "Shorten immediately at corners");
            var next = view.Place(eye, dt, Clear);
            Check(V.Distance(pivot, next.Position) > .38f && V.Distance(pivot, next.Position) < distance * .5f,
                "Ease away from the corner");
            for (int f = 1; f < rate; f++) next = view.Place(eye, dt, Clear);
            float error = MathF.Abs(V.Distance(pivot, next.Position) - distance);
            Check(error < .002f, "Recover zoom without overshooting");
            view.Read(Play with { Toggle = true }, default);
            view.Read(picking, turn);
            Check(view.Yaw > yaw, "Picker in first person keeps mouse aim");
            view.Read(Play, new(0, 10000, 0, false, false));
            Check(view.Pitch == -82, "Eye pitch cannot invert");
            view.Exit(-61);
            Check(view.FirstPerson && view.Yaw == -61 && view.Pitch == 0 && view.Distance == distance,
                "Each exit levels the horizon and remembers third-person zoom");
            Console.WriteLine($"Synthetic walk {rate} Hz. Five-second drift {next.Yaw - yaw:F4} deg. " +
                $"Zoom error one second after clearing wall {error:F4} m.");
        }
    }
}
