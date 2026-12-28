using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private Vector3 beam;
    private float lampDraw, lampPress, lampPitch, eyeOffset;
    private Link torch;
    internal RigContact LampDisplay => torch.Contact;
    internal RigContact LeftThumbPad { get; private set; }
    internal float LampDock => MathF.Max(GripWeight, MathF.Max(FloatWeight, MathF.Max(PushWeight, MountWeight)));
    private float LampHand => Seated ? 0 : lampDraw * (1 - LampDock);
    internal const float Travel = .003f;
    internal static Vector3 Switch(float press) => new(.004f, .026f - Travel * press, .054f);

    // The peer reconstructs elevation from the approved world aim. First
    // person can use fresh camera pitch and wall clearance between updates.
    internal void SetLamp(Vec direction, float draw, float press, bool eye, float pitch, float? advance)
    {
        var ray = V(direction);
        lampDraw = float.IsFinite(draw + press + pitch) && ray.LengthSquared() is > .8f and < 1.2f ?
            Math.Clamp(draw, 0, 1) : 0;
        if (lampDraw == 0) return;
        beam = Vector3.Normalize(ray);
        lampPress = Math.Clamp(press, 0, 1);
        lampPitch = Math.Clamp(eye ? pitch : -MathF.Asin(Math.Clamp(beam.Y, -1, 1)) / Rad, -82, 85);
        float desired = FirstPersonEye.Forward(lampPitch);
        eyeOffset = advance is float z && float.IsFinite(z) ? Math.Clamp(z, 0, desired) : desired;
    }

    internal static Quaternion AimLamp(Vector3 direction) =>
        Turn(-MathF.Asin(Math.Clamp(direction.Y, -1, 1)) / Rad,
            MathF.Atan2(direction.X, direction.Z) / Rad);

    private void RaiseLamp(Link root, ref Vector3 grip, ref Quaternion rotation)
    {
        float sway = .005f * MathF.Sin(clock * 2.4f) + .009f * gait * MathF.Sin(phase * MathF.Tau);
        float height = 1.55f - .49f * (sitting > 0 ? fromCrouch : Crouch);
        height += (.77f - height) * BedWeight;
        var eyes = root.At(0, height, eyeOffset, lampPitch);
        float factor = 1 - .28f * Math.Clamp(-lampPitch / 70, 0, 1);
        var target = eyes.Point(new Vector3(-.173f + sway * .5f, -.128f + sway, .393f) * factor);
        // In follow view the user can look behind. Move the light out
        // past the left shoulder instead of aiming through their face.
        float back = -Vector3.Transform(beam, Quaternion.Conjugate(root.Q)).Z;
        if (back > 0) target = Vector3.Lerp(target, root.Point(-.45f, height - .09f, -.16f),
            Smooth(back / .75f));
        grip = Vector3.Lerp(grip, target, LampHand);
        rotation = Quaternion.Slerp(rotation, AimLamp(beam), LampHand);
    }

    private void PlaceLamp(Link chest, Vector3 at, Quaternion rotation)
    {
        // The jacket clip leaves both palms free on a bank or pushing a
        // truck. Release back into the same glove without creating a copy.
        float dock = LampDock;
        var mount = Vector3.Lerp(chest.Point(-.125f, .098f, .207f),
            Bone(Joint.Neck).Point(-.159f, .047f, .048f), FloatWeight);
        torch = new(Vector3.Lerp(at, mount, dock),
            Quaternion.Slerp(rotation, AimLamp(beam), dock));
    }

    private void ClickLamp(Vector3 origin, Vector3 lengths, Link wrist, ref Quaternion start,
        ref Quaternion middle, ref Quaternion tip)
    {
        var goal = torch.Point(Switch(lampPress) + Vector3.UnitY * (.008f * (1 - lampPress)));
        var end = Limit(origin, goal, lengths.X + lengths.Y + lengths.Z - .0001f);
        var pole = Vector3.Transform(new Vector3(-.32f, 1, .46f), torch.Q);
        var approach = Vector3.Transform(new Vector3(.14f, -.95f, -.28f), torch.Q);
        var last = PadJoint(origin, end, pole, approach, lengths);
        var next = Bend(origin, last, pole, lengths.X, lengths.Y);
        float blend = Smooth(LampHand);
        start = Quaternion.Slerp(start, Aim(next - origin, wrist.Q), blend);
        middle = Quaternion.Slerp(middle, Aim(last - next, wrist.Q), blend);
        tip = Quaternion.Slerp(tip, Aim(end - last, wrist.Q), blend);
    }
}
