using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private float pressure;
    private Vector3 panel, basePoint, panelForward, across, leadFoot, rearFoot;
    private Quaternion panelFacing;
    private Link unbracedChest;
    internal float PushWeight => Smooth(pressure);
    internal RigContact LeftPalm => Bone(Joint.WristL).At(.036f, -.069f, 0).Contact;
    internal RigContact RightPalm => Bone(Joint.WristR).At(-.036f, -.069f, 0).Contact;

    internal void SetPush(Pose pose, Shove? action, float seconds)
    {
        bool held = false;
        if (!pose.Carrying && action is { Active:true } push && FootMath.Valid(push.Contact) &&
            FootMath.Valid(push.Direction) && FootMath.Valid(pose.Position))
        {
            var v = V(push.Direction) with { Y = 0 };
            var offset = V(push.Contact) - V(pose.Position);
            if (v.LengthSquared() is > .64f and < 1.21f && offset.LengthSquared() < 4.25f)
            {
                held = true;
                panelForward = Vector3.Normalize(v);
                panelFacing = Turn(yaw:MathF.Atan2(panelForward.X, panelForward.Z) / Rad);
                across = Vector3.Cross(Vector3.UnitY, panelForward);
                panel = V(push.Contact);
                basePoint = V(pose.Position);
            }
        }
        pressure = Math.Clamp(pressure + FootMath.Delta(seconds) * (held ? 1f : -1f) / .15f, 0, 1);
    }

    private void BraceBody(ref Link pelvis, ref float lean, ref float roll, ref float twist, float inhale)
    {
        if (Seated || Airborne || Carrying || OnLedge) pressure = 0;
        if (pressure == 0) return;
        // Keep the original shoulder for authoritative hand reach. Only
        // the visual pose leans over the boots to load the truck panel.
        unbracedChest = pelvis.At(0,.103f,0,lean*.45f,twist*.34f,roll*.55f)
            .At(0,.178f+.0035f*inhale,0,lean*.55f+.54f*inhale,twist*.66f,roll*.45f);
        float w = PushWeight;
        float distance = Vector3.Dot(panel - basePoint, panelForward);
        float heightAtPanel = panel.Y - basePoint.Y;
        float squat = MathF.Max(Crouch, Math.Clamp((1.18f - heightAtPanel) / .78f, 0, 1));
        float forward = 16 + 23 * squat + Math.Clamp((distance - .65f) * 19, -9, 9);
        float hips = .893f - squat * .475f;
        float pitch = forward * Rad;
        // With the palms flat, the wrist is 69 mm below the palm centre.
        // Estimate the reach left after the height change, then bias weight
        // onto the front leg. Never scale either arm or reposition the actor.
        float shoulder = hips + .103f + .178f * MathF.Cos(.45f * pitch) + .145f * MathF.Cos(pitch);
        float reach = MathF.Sqrt(MathF.Max(.05f, .572f * .572f - MathF.Pow(shoulder - heightAtPanel + .069f, 2)));
        float extension = .178f * MathF.Sin(.45f * pitch) + .145f * MathF.Sin(pitch);
        float shift = Math.Clamp(distance - extension - reach, -.21f, .37f);
        var target = basePoint + panelForward * shift + Vector3.UnitY * (hips + .002f * inhale);
        // Absorb small truck movement in the torso while both soles are
        // planted. Beyond the remaining knee travel, follow the new base.
        Vector3 Plant(Vector3 previous, Vector3 next) =>
            pressure == 1 ? next + Limit(Vector3.Zero, previous - next, .060f) : next;
        rearFoot = Plant(rearFoot, basePoint + panelForward * (shift - .235f) - across * .164f);
        leadFoot = Plant(leadFoot, basePoint + panelForward * MathF.Min(shift + .107f, distance - .22f) + across * .164f);
        pelvis = Put(Joint.Pelvis, new(Vector3.Lerp(pelvis.P, target, w), Quaternion.Slerp(pelvis.Q, panelFacing, w)));
        lean += (forward - lean) * w;
        twist *= 1 - w;
        roll *= 1 - w;
    }

    private void BraceLeg(int s, ref Link pelvis, ref Link foot)
    {
        if (pressure == 0) return;
        pelvis = Bone(Joint.Pelvis);
        var target = (s < 0 ? rearFoot : leadFoot) with { Y = basePoint.Y + .10f + (s < 0 ? groundL : groundR) };
        // Plant the rear boot first. On a quick release the unfinished
        // step reverses in place without sliding both soles on the floor.
        float blend = Smooth((pressure - (s < 0 ? 0 : .27f)) / .73f);
        float lift = .039f * 4 * blend * (1 - blend);
        foot = new(Vector3.Lerp(foot.P, target, blend) + Vector3.UnitY * lift,
            Quaternion.Slerp(foot.Q, panelFacing * Turn(yaw:s * 9), blend));
    }

    private void BraceHand(int s, ref Vector3 grip, ref Quaternion rotation)
    {
        if (pressure == 0) return;
        var target = panel + across * (s * .178f);
        grip = Vector3.Lerp(grip, target, PushWeight);
        rotation = Quaternion.Slerp(rotation, panelFacing * Turn(9) * Turn(yaw:-s*90, roll:180), PushWeight);
    }
}
