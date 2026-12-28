#nullable enable
using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Seats;

// 27598189 stock reference: the trial hood permits 60 degrees to the side and
// only 15 down, with ~.19 m lift. Use the actual vehicle's values at runtime.
internal sealed partial class HoodLook
{
    private bool fresh;
    private int side;
    private float sensitivity, inward, up, down, edge, door;
    private Vector3 lift;
    private float lean;
    private Vector3? rear;
    public bool Moved { get; private set; }
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }

    internal void Configure(bool passenger, float halfWidth, float doorZ, Vector3 offset,
        float yaw, float pitchUp, float pitchDown, float pixels)
    {
        side = passenger ? 1 : -1;
        rear = null;
        edge = side * (halfWidth + .25f);
        door = doorZ;
        lift = offset;
        sensitivity = Math.Clamp(yaw / pixels, .08f, .35f);
        inward = Math.Clamp(yaw, 45, 90);
        up = Math.Clamp(pitchUp, 30, 80);
        down = Math.Clamp(pitchDown, 5, 45);
        Reset();
    }

    // The native hood remains the optical reference. Reach the measured
    // rear window by the same collision-checked side, then aft sweep.
    internal void RearWindow(CabinSeat slot)
    {
        side=slot.LocalDoor.X<0 ? -1 : 1;
        door=slot.LocalDoor.Z;
        edge=side*MathF.Max(MathF.Abs(edge),MathF.Abs(slot.LocalDoor.X)+.25f);
        rear=new Vector3(edge,slot.LocalView.Y,slot.LocalView.Z);
    }

    internal void Reset()
    {
        Yaw = Pitch = lean = 0;
        fresh = Moved = false;
    }

    public void Read(bool active, Pointer pointer)
    {
        bool canAim = active && pointer.Valid;
        if (canAim && fresh && (pointer.X != 0 || pointer.Y != 0))
        {
            // The opposite side retains the truck's ordinary inward look limit.
            Yaw = side * Math.Clamp(side * (Yaw + pointer.X * sensitivity), -inward, 177);
            Pitch = Math.Clamp(Pitch - pointer.Y * sensitivity, -up, 87);
            Moved = true;
        }
        fresh = canAim;
    }

    private static float Ease(float value, float start, float finish)
    {
        float x = Math.Clamp((value - start) / (finish - start), 0, 1);
        return x * x * (3 - 2 * x);
    }

    private float Outward => MathF.Max(Ease(Yaw * side, inward * .36f, 87), Ease(Pitch, down, 68));

    internal Vector3 Offset(Vector3 hood, float dt)
    {
        float nose = Ease(Pitch, 0, down);
        float outwards = Outward;
        lean += (outwards - lean) * (1 - MathF.Exp(-15 * Math.Clamp(dt, 0, .15f)));
        if (MathF.Abs(lean - outwards) < .0005f) lean = outwards;
        var result = hood + lift * MathF.Max(nose, lean);
        if(rear is Vector3 window)
        {
            result.X=window.X;
            result.Y=MathF.Max(result.Y,window.Y);
            result.Z=window.Z;
        }
        result.X += (edge - result.X) * lean;
        // Keep the shift ahead of the windscreen until the eye clears the pillar.
        result.Z += (door - result.Z) * Ease(lean, .86f, 1);
        return result - hood;
    }

    internal Quaternion Rotation(Quaternion truck, Quaternion anchor)
    {
        // A pitched hood reverses its elevation and adds roll when looking back.
        // Keep the native forward view, then inspect against the truck's own axes.
        var basis = Quaternion.Slerp(anchor, truck, Outward);
        return Quaternion.Normalize(basis *
            Quaternion.CreateFromYawPitchRoll(Yaw * MathF.PI / 180, Pitch * MathF.PI / 180, 0));
    }
}
