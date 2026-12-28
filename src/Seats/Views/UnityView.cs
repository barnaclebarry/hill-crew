#nullable enable
using System;
using System.Numerics;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Seats;

internal sealed partial class UnitySeatPort
{
    private readonly IDisposable inputEvents, renderEvents;
    private readonly WalkingView walk = new();
    private readonly Type? cameraType = Live.TypeOf("UnityEngine.Camera");
    private readonly Type? cursorType = Live.TypeOf("UnityEngine.Cursor");
    private readonly Type? application = Live.TypeOf("UnityEngine.Application");
    private readonly Type? timeType = Live.TypeOf("UnityEngine.Time");
    private readonly Type? mouseType = Live.TypeOf("UnityEngine.InputSystem.Mouse") ??
        Live.TypeOf("Il2CppUnityEngine.InputSystem.Mouse");
    private readonly Type? physics = Live.TypeOf("UnityEngine.Physics");
    private readonly Type? hitType = Live.TypeOf("UnityEngine.RaycastHit");
    private readonly Type? query = Live.TypeOf("UnityEngine.QueryTriggerInteraction");
    private Vec eye;
    private bool paused;
    private bool mayEnterEye;
    private bool recoveredWalkLock;
    private object? cursor;
    private bool visible;
    private object? lens;
    private float fov, near;
    private int lastRendered = -1;

    internal void UnsubscribeView()
    {
        inputEvents.Dispose();
        renderEvents.Dispose();
    }

    private static Vec ToVec(Vector3 v) => new(v.X, v.Y, v.Z);
    private static void SetPose(object transform, Vec position, Vec angles)
    {
        if (!Live.Set(transform, "position", Live.Vector(position)) ||
            !Live.Set(transform, "eulerAngles", Live.Vector(angles)))
            throw new InvalidOperationException("Cannot move the local camera");
    }

    private Pointer ReadPointer()
    {
        var mouse = Live.Get(mouseType, "current");
        if (!Live.Alive(mouse) || Live.Get(mouse, "enabled") is false) return default;
        var delta = Live.Call(Live.Get(mouse, "delta"), "ReadValue");
        var wheel = Live.Call(Live.Get(mouse, "scroll"), "ReadValue");
        return new(Live.Get(delta, "x") as float? ?? 0, Live.Get(delta, "y") as float? ?? 0,
            Live.Get(wheel, "y") as float? ?? 0,
            Live.Get(Live.Get(mouse, "leftButton"), "isPressed") is true,
            Live.Get(Live.Get(mouse, "rightButton"), "isPressed") is true);
    }

    private void Grab(bool active, bool enteringEye = false)
    {
        if (!active || enteringEye) recoveredWalkLock = false;
        // Take one lease per focused interaction. A native menu or a window
        // switch can change either field first. Do not fight that change.
        if (active == (cursor != null) && !(active && enteringEye)) return;
        var current = Live.Get(cursorType, "lockState");
        var showing = Live.Get(cursorType, "visible");
        if (active)
        {
            if (showing is not bool wasVisible || current is not Enum mode ||
                !Enum.TryParse(mode.GetType(), "Locked", out var locked)) return;
            if (cursor == null)
            {
                cursor = mode;
                visible = wasVisible;
            }
            if (wasVisible) Live.Set(cursorType, "visible", false);
            if (!Equals(mode, locked)) Live.Set(cursorType, "lockState", locked);
        }
        else
        {
            var saved = cursor;
            cursor = null;
            if (current?.ToString() == "Locked" && !Equals(current, saved))
                Live.Set(cursorType, "lockState", saved);
            if (visible && showing is false) Live.Set(cursorType, "visible", true);
        }
    }

    private void ReadView(ViewInput input)
    {
        paused = input.Ui;
        // Leave an unfocused window's camera in place while releasing relative
        // input. A real menu, on the other hand, supplies its own temporary view.
        bool capture = input.AllowCursor && Live.Get(application, "isFocused") is true;
        mayEnterEye = capture && input.Focused && !paused;
        if (input.AllowCursor && !capture) input = input with { Focused = false };
        if (followingWalker)
        {
            walk.Read(input, paused || !input.Focused ? default : ReadPointer());
            // Local UI uses relative deltas, so an eye -> wheel -> picker
            // transition need not release and reacquire a centered pointer.
            bool relative = capture && !paused && (walk.Grab || input.Radial || input.Focused && input.Picking);
            Grab(relative);
            if (relative) RecoverWalkLock();
            var origin = new Vector3(eye.X, eye.Y, eye.Z);
            bus.Emit(walk.Heading with { EyeAdvance = walk.Advance(origin, EyeClearance) });
        }
        else
        {
            try { ReadMount(input, capture); }
            catch (Exception e)
            {
                EndViews();
                bus.Report("Seats", "Mounted camera unavailable. " + e.GetBaseException().Message);
            }
        }
        if (paused) RestoreLens();
    }

    private float Clearance(Vector3 start, Vector3 direction, float length) =>
        Clearance(start, direction, length, .18f);
    private float EyeClearance(Vector3 start, Vector3 direction, float length) =>
        Clearance(start, direction, length, .075f);
    private float Clearance(Vector3 start, Vector3 direction, float length, float radius)
    {
        if (physics == null || hitType == null || query == null) return 0;
        object[] args = { Live.Vector(ToVec(start)), radius, Live.Vector(ToVec(direction)),
            Activator.CreateInstance(hitType)!, length, ~(1 << 2), Enum.Parse(query, "Ignore") };
        // The walker alone lives on Ignore Raycast. Include other trucks and solid scenery.
        if (!Live.Invoke(physics, "SphereCast", out var found, args)) return 0;
        return found is false ? length : MathF.Max(0, (Live.Get(args[3], "distance") as float? ?? 0) - .025f);
    }

    // Unity may confine the mouse between gameplay input and the camera pass.
    // Restore one hidden lock per lease, including that late change. A visible
    // cursor, blur or None belongs to the native UI.
    private void RecoverWalkLock()
    {
        if (recoveredWalkLock || cursor == null ||
            Live.Get(cursorType,"lockState") is not Enum mode || mode.ToString()!="Confined" ||
            Live.Get(cursorType,"visible") is not false || Live.Get(application,"isFocused") is not true ||
            !Enum.TryParse(mode.GetType(),"Locked",out var locked)) return;
        recoveredWalkLock = true;
        Live.Set(cursorType,"lockState",locked);
    }

    private void Render(RenderView state)
    {
        if (paused || (!followingWalker && mount == null)) return;
        if (followingWalker) RecoverWalkLock();
        var camera = Live.Get(cameraType, "main");
        if (!Live.Alive(camera)) return;
        // A late fallback and the game's final Cinemachine callback may both
        // fire. Reapply the final pose but advance the smoothing clock only once.
        float seconds = bus.Current.DeltaSeconds;
        if (Live.Get(timeType, "frameCount") is int frame)
        {
            if (frame == lastRendered) seconds = 0;
            lastRendered = frame;
        }
        if (!followingWalker)
        {
            try { RenderMount(camera!, seconds); }
            catch (Exception e)
            {
                EndViews();
                bus.Report("Seats", "Mounted camera lost. " + e.GetBaseException().Message);
            }
            return;
        }
        SaveLens(camera!);
        var pose = walk.Place(eye, seconds, Clearance, state.Crouched, EyeClearance, state.Waterline, state.BedSeated, state.Fallen);
        SetPose(ReadTransform(camera), ToVec(pose.Position), new Vec(pose.Pitch, pose.Yaw, 0));
        if (pose.Impact is ImpactLens lens) bus.Emit(lens);
        if (fov > 0) Live.Set(camera, "fieldOfView", 68f);
        if (near > 0) Live.Set(camera, "nearClipPlane", .045f);
    }

    private void SaveLens(object camera)
    {
        if (!Live.Same(lens, camera))
        {
            RestoreLens();
            lens = camera;
            fov = Live.Get(camera, "fieldOfView") as float? ?? 0;
            near = Live.Get(camera, "nearClipPlane") as float? ?? 0;
        }
    }

    private void RestoreLens()
    {
        if (Live.Alive(lens))
        {
            if (fov > 0) Live.Set(lens, "fieldOfView", fov);
            if (near > 0) Live.Set(lens, "nearClipPlane", near);
        }
        lens = null;
    }

    private void ReleaseView()
    {
        mount = null;
        try { Grab(false); }
        finally { RestoreLens(); }
    }
}
