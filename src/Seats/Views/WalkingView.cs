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

internal readonly record struct ViewPose(Vector3 Position, float Yaw, float Pitch);

internal sealed class WalkingView
{
    // Keep mouse sensitivity independent of frame time and wheel notches independent of Windows units.
    internal const float DegreesPerPixel = .14f;
    private Vector3 pivot;
    private bool fresh, picking, waitLeft;
    private float length;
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
        Heading = new(Yaw, FirstPerson, Grab && (FirstPerson || pointer.Right), Pitch);
    }

    public ViewPose Place(Vec eye, float seconds, Func<Vector3, Vector3, float, float> clearance)
    {
        var point = new Vector3(eye.X, eye.Y, eye.Z);
        if (FirstPerson) return new(point, Yaw, Pitch);
        point.Y -= .15f;
        float dt = Math.Clamp(seconds, 0, .15f);
        // Follow a moving pivot. Cast from the *actual* upper body to the desired eye,
        // so a smoothed pivot can never drift through a corner and bypass a wall.
        pivot = length == 0 || Vector3.DistanceSquared(pivot, point) > 4 ? point :
            Vector3.Lerp(pivot, point, 1 - MathF.Exp(-19 * dt));
        const float rad = MathF.PI / 180;
        var facing = Quaternion.CreateFromYawPitchRoll(Yaw * rad, Pitch * rad, 0);
        var path = pivot - Vector3.Transform(Vector3.UnitZ, facing) * Distance - point;
        float wanted = path.Length();
        if (wanted < .001f) return new(point, Yaw, Pitch);
        var direction = path / wanted;
        float limit = Math.Clamp(clearance(point, direction, wanted), 0, wanted);
        // Shorten immediately, recover exponentially without changing the user's zoom.
        length = MathF.Min(limit, length + (wanted - length) * (1 - MathF.Exp(-9 * dt)));
        return new(point + direction * length, Yaw, Pitch);
    }
}
