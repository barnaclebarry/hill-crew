#nullable enable
using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Seats;

// Mouse deltas are counts accumulated since the previous update, not rates.
internal readonly record struct Pointer(float X, float Y, float Wheel, bool Left, bool Right)
{
    public bool Pressed => Left || Right;
    public bool Valid => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Wheel);
}

internal readonly record struct ViewPose(Vector3 Position, float Yaw, float Pitch, ImpactLens? Impact = null);

internal sealed class WalkingView
{
    // Keep mouse sensitivity independent of frame time and wheel notches independent of Windows units.
    internal const float DegreesPerPixel = .14f;
    private Vector3 pivot;
    private bool fresh, picking, waitLeft;
    private float length;
    private bool placed;
    private float fallBlend, lastLevel;
    private bool wasFallen;
    private float stance, origin, target, transition, duration = .22f;
    public float Distance { get; private set; } = 4.25f;
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }
    public bool FirstPerson { get; private set; }
    public bool Grab { get; private set; }
    public LocalView Heading { get; private set; }

    public void Exit(float truckYaw)
    {
        FirstPerson = true;
        Pitch = 0;
        Yaw = truckYaw;
        fresh = Grab = picking = waitLeft = false;
        placed = false;
        fallBlend = 0;
        wasFallen = false;
        length = 0;
        Heading = new(Yaw, true, true);
    }

    public void Read(ViewInput input, Pointer pointer)
    {
        bool available = input.Focused && !input.Ui && pointer.Valid;
        if (available && input.Toggle)
        {
            FirstPerson = !FirstPerson;
            fresh = Grab = false;
            length = 0;
        }
        bool previous = Grab;
        bool reserved = input.Picking || picking;
        picking = input.Picking;
        waitLeft = pointer.Left && (reserved || waitLeft);
        bool drag = pointer.Right || (pointer.Left && !waitLeft);
        Grab = available && (FirstPerson || (fresh && drag));
        if (available && fresh)
        {
            if (Grab && previous)
            {
                Yaw = MathF.IEEERemainder(Yaw + pointer.X * DegreesPerPixel, 360);
                Pitch = Math.Clamp(Pitch - pointer.Y * DegreesPerPixel, -82, 85);
            }
            if (!FirstPerson && !reserved)
            {
                float ticks = MathF.Abs(pointer.Wheel) > 10 ? pointer.Wheel / 120 : pointer.Wheel;
                Distance = Math.Clamp(Distance - ticks * .55f, 1.25f, 9);
            }
        }
        // A held drag carried across a menu, a blur or a mode switch needs a release.
        fresh = available && (fresh || !pointer.Pressed);
        // For a temporary follow view expose the actual on-screen body mode.
        // The preferred mode, zoom and user-controlled heading stay intact.
        bool eye = FirstPerson && (fallBlend == 0 || length < .5f);
        Heading = new(Yaw, eye, Grab && (FirstPerson || pointer.Right), Pitch);
    }

    private static float Smooth(float fraction)
    {
        float t = Math.Clamp(fraction, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private Vector3 Forward => Vector3.Transform(Vector3.UnitZ,
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw * (MathF.PI / 180)));

    // Slide forward when looking over the jacket. The angle and reticle
    // remain under mouse control, even if a nearby wall shortens the slide.
    public float Advance(Vector3 point, Func<Vector3, Vector3, float, float> clearance)
    {
        float desired = FirstPerson && fallBlend == 0 ? FirstPersonEye.Forward(Pitch) : 0;
        return desired > 0 ? Math.Clamp(clearance(point, Forward, desired), 0, desired) : 0;
    }

    public ViewPose Place(Vec eye, float seconds, Func<Vector3, Vector3, float, float> clearance,
        bool crouched = false, Func<Vector3, Vector3, float, float>? headroom = null, float? waterline = null,
        bool bedSeated = false, bool fallen = false)
    {
        float dt = Math.Clamp(seconds, 0, .15f);
        float getUp = waterline.HasValue ? .25f : .60f;
        bool wasFollowing = fallBlend > 0;
        fallBlend = Math.Clamp(fallBlend + (fallen ? dt / .22f : -dt / getUp), 0, 1);
        float follow = Smooth(fallBlend);
        ViewPose Final(Vector3 position, float angle)
        {
            if (!wasFollowing && follow == 0) return new(position, Yaw, angle);
            Vec? eye = FirstPerson && follow > 0 ? new(position.X, position.Y, position.Z) : null;
            return new(position, Yaw, angle, new ImpactLens(eye));
        }
        bool rising = wasFallen && !fallen;
        bool changingBody = placed && wasFallen != fallen;
        wasFallen = fallen;
        // CameraTarget is the accepted eye at the current feet. Smooth only
        // the change in height, leaving terrain motion and jumping untouched.
        const float seated = .77f;
        float next = fallen ? .70f : bedSeated ? seated : crouched ? 1.06f : 1.55f;
        if (!placed) { stance = origin = target = next; placed = true; }
        if (target != next)
        {
            duration = rising ? getUp : fallen ? .22f : bedSeated || target == seated ? .40f : .22f;
            // A seated hip and a standing hip start at different heights.
            // Match the previous vertical pivot on either side of the switch.
            origin = changingBody ? next + Math.Clamp(lastLevel - eye.Y, -.86f, .86f) : stance;
            target = next; transition = 0;
        }
        transition = Math.Min(duration, transition + dt);
        stance = origin + (target - origin) * Smooth(transition / duration);
        var point = new Vector3(eye.X, eye.Y, eye.Z);
        float rise = stance - target;
        headroom ??= clearance;
        if (rise > 0) rise = Math.Clamp(headroom(point, Vector3.UnitY, rise), 0, rise);
        // A crouched wader can rise into a swim in one frame. Limit any residual
        // smoothing to the dry side of the measured surface, never above the
        // clear eye. Clip the *destination* before casting to keep walls solid.
        float floor = waterline is float surface && float.IsFinite(surface) ?
            MathF.Min(eye.Y, surface + .12f) : float.NegativeInfinity;
        point.Y = MathF.Max(point.Y + rise, floor);
        lastLevel = point.Y;
        if (FirstPerson && follow == 0)
        {
            length = 0;
            return Final(point + Forward * Advance(point, headroom), Pitch);
        }
        // CameraTarget follows the pelvis in world space. Never copy a joint's
        // roll, pitch or spin. Keep the same obstruction ray throughout get-up.
        float pitch = Pitch + (Math.Clamp(Pitch, 12, 35) - Pitch) * follow;
        float distance = FirstPerson ? 3.25f * follow : Distance;
        point.Y = MathF.Max(point.Y - .15f * (FirstPerson ? follow : 1), floor);
        // Follow a moving pivot. Cast from the *actual* upper body to the desired eye,
        // so a smoothed pivot can never drift through a corner and bypass a wall.
        pivot = length == 0 || Vector3.DistanceSquared(pivot, point) > 4 ? point :
            Vector3.Lerp(pivot, point, 1 - MathF.Exp(-19 * dt));
        const float rad = MathF.PI / 180;
        var facing = Quaternion.CreateFromYawPitchRoll(Yaw * rad, pitch * rad, 0);
        var path = pivot - Vector3.Transform(Vector3.UnitZ, facing) * distance - point;
        path.Y = MathF.Max(path.Y, floor - point.Y);
        float wanted = path.Length();
        if (wanted < .001f) return Final(point, pitch);
        var direction = path / wanted;
        float limit = Math.Clamp(clearance(point, direction, wanted), 0, wanted);
        // Shorten immediately, recover exponentially without changing the user's zoom.
        length = MathF.Min(limit, length + (wanted - length) * (1 - MathF.Exp(-9 * dt)));
        return Final(point + direction * length, pitch);
    }
}
