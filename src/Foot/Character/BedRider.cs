using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private Link bed;
    private float sitting, fromCrouch, bedPhase, seatStart, stanceStart;
    private bool onFloor;
    internal float BedWeight => Smooth(sitting);

    // The open cargo floor is a measured patch of an existing support.
    // Keep Seated exclusively for hidden occupants of actual cabin seats.
    private void BedStance(Pose pose, bool fresh, float before, float dt)
    {
        bool sit = pose.BedSeated && pose.Crouched && !pose.Carrying &&
            pose.Grip == default && OnDeck && pose.SpeedMps < .05f;
        if (!OnDeck || pose.Carrying || pose.Grip != default)
        {
            sitting = seatStart = 0;
            onFloor = false;
            return;
        }
        if (sit != onFloor)
        {
            bedPhase = 0;
            seatStart = sitting;
            stanceStart = sitting == 0 ? before : fromCrouch;
        }
        onFloor = sit;
        bedPhase = fresh ? 1 : Math.Min(1, bedPhase + dt / .4f);
        // Reversing partway through a sit starts from the current height.
        // The cargo pose has its own transition, separate from Crouch.
        sitting = seatStart + ((sit ? 1 : 0) - seatStart) * bedPhase;
        fromCrouch = sit ? stanceStart : stanceStart + (Crouch - stanceStart) * Smooth(bedPhase);
        if (sitting == 0) return;
        // The bed is not necessarily level. Project the actual local tail
        // direction into its floor, independently of either camera.
        var plane = FromUp(deckUp);
        var forward = Vector3.Transform(-Vector3.UnitZ, Quaternion.Conjugate(plane) * truckRotation);
        bed = new(deckBase, plane * Turn(yaw:MathF.Atan2(forward.X, forward.Z) / Rad));
    }

    private void LowerToBed(Link root, ref Link pelvis, ref float lean, ref float roll, ref float twist)
    {
        if (sitting == 0) return;
        float w = BedWeight;
        // Go directly from the previous stance to the floor. Do not
        // apply a second crouch drop while lowering the hips to the bed.
        if (w < 1)
        {
            float held = onFloor ? 1 : 1 - Smooth(bedPhase);
            var basePose = root.At(0, .893f - .43f * fromCrouch, -.145f * fromCrouch);
            pelvis = pelvis with { P = Vector3.Lerp(pelvis.P, basePose.P, held) };
            lean += (4 + 31 * fromCrouch - lean) * held;
        }
        var target = bed.At(0, .116f, -.023f);
        pelvis = Put(Joint.Pelvis, new(Vector3.Lerp(pelvis.P, target.P, w),
            Quaternion.Slerp(pelvis.Q, target.Q, w)));
        lean += (-4 - lean) * w;
        roll *= 1 - w;
        twist *= 1 - w;
    }

    private void BedLeg(int s, ref Link foot, ref Vector3 pole)
    {
        if (sitting == 0) return;
        // Transfer one heel just before the other. Both sole markers finish
        // at the sampled boot station, 60 cm toward the tailgate.
        float w = Smooth((sitting - (s > 0 ? .13f : 0)) / .87f);
        var toe = bed.At(s * .137f, .10f + .042f * MathF.Sin(MathF.PI * w), .555f, yaw:s * 6);
        foot = new(Vector3.Lerp(foot.P, toe.P, w), Quaternion.Slerp(foot.Q, toe.Q, w));
        var bend = Vector3.Transform(new Vector3(s * .25f, 1, .12f), bed.Q);
        pole = Vector3.Lerp(pole, bend, BedWeight);
    }

    private void BedHand(int s, ref Vector3 grip, ref Quaternion rotation)
    {
        if (sitting == 0) return;
        // Rest the forearms along the knees, leaving the left glove free
        // to follow the flashlight when the player switches it on.
        var target = bed.At(s * .214f, .366f, .494f, -23, -s * 23, s * 7);
        grip = Vector3.Lerp(grip, target.P, BedWeight);
        rotation = Quaternion.Slerp(rotation, target.Q, BedWeight);
    }
}
