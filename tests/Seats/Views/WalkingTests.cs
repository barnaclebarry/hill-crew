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
        public static CursorLockMode lockState = CursorLockMode.Confined;
        public static bool visible = true;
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
        mouse.delta.Value = new(522, 520, 0);
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.eulerAngles == new Vector3(7, 14, 0), "No jump on UI close");
        mouse.delta.Value = default;
    }

    private static void ViewTests()
    {
        foreach (int rate in new[] { 30, 60, 120 })
        {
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
