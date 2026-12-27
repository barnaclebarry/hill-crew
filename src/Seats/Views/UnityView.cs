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
    private readonly Type? mouseType = Live.TypeOf("UnityEngine.InputSystem.Mouse") ??
        Live.TypeOf("Il2CppUnityEngine.InputSystem.Mouse");
    private readonly Type? physics = Live.TypeOf("UnityEngine.Physics");
    private readonly Type? hitType = Live.TypeOf("UnityEngine.RaycastHit");
    private readonly Type? query = Live.TypeOf("UnityEngine.QueryTriggerInteraction");
    private Vec eye;
    private bool paused;
    private object? cursor;
    private bool visible;
    private object? lens;
    private float fov, near;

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

    private void Grab(bool active)
    {
        if (active)
        {
            var current = Live.Get(cursorType, "lockState");
            if (current is not Enum mode || !Enum.TryParse(mode.GetType(), "Locked", out var locked)) return;
            if (cursor == null)
            {
                cursor = mode;
                visible = Live.Get(cursorType, "visible") is true;
            }
            if (!Equals(mode, locked)) Live.Set(cursorType, "lockState", locked);
            if (Live.Get(cursorType, "visible") is true) Live.Set(cursorType, "visible", false);
        }
        else if (cursor != null)
        {
            Live.Set(cursorType, "lockState", cursor);
            Live.Set(cursorType, "visible", visible);
            cursor = null;
        }
    }

    private void ReadView(ViewInput input)
    {
        if (!followingWalker) return;
        paused = input.Ui || !input.Focused;
        walk.Read(input, paused ? default : ReadPointer());
        Grab(walk.Grab);
        bus.Emit(walk.Heading);
        if (paused) RestoreLens();
    }

    private float Clearance(Vector3 start, Vector3 direction, float length)
    {
        if (physics == null || hitType == null || query == null) return 0;
        object[] args = { Live.Vector(ToVec(start)), .18f, Live.Vector(ToVec(direction)),
            Activator.CreateInstance(hitType)!, length, ~(1 << 2), Enum.Parse(query, "Ignore") };
        // The walker alone lives on Ignore Raycast. Include other trucks and solid scenery.
        if (!Live.Invoke(physics, "SphereCast", out var found, args)) return 0;
        return found is false ? length : MathF.Max(0, (Live.Get(args[3], "distance") as float? ?? 0) - .025f);
    }

    private void Render(RenderView _)
    {
        if (!followingWalker || paused) return;
        var camera = Live.Get(cameraType, "main");
        if (!Live.Alive(camera)) return;
        if (!Live.Same(lens, camera))
        {
            RestoreLens();
            lens = camera;
            fov = Live.Get(camera, "fieldOfView") as float? ?? 0;
            near = Live.Get(camera, "nearClipPlane") as float? ?? 0;
        }
        var pose = walk.Place(eye, bus.Current.DeltaSeconds, Clearance);
        SetPose(ReadTransform(camera), ToVec(pose.Position), new Vec(pose.Pitch, pose.Yaw, 0));
        if (fov > 0) Live.Set(camera, "fieldOfView", 68f);
        if (near > 0) Live.Set(camera, "nearClipPlane", .045f);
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
        try { Grab(false); }
        finally { RestoreLens(); }
        paused = false;
    }
}
