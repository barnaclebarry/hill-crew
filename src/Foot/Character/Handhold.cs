using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private GripContact pendingHold, held;
    private Vector3 marker, normal, velocity, previousVelocity, rail, inertial, railOrigin;
    private Quaternion along;
    private float grasp, handSpan, pitchAtHold, handArc, pendingRise;
    private bool dangling;
    internal float GripWeight => Smooth(grasp);
    private float HandWeight => Smooth(handArc);
    internal bool Hanging => dangling && grasp > 0;

    // One verified vehicle point per Walk. Never follow a remembered truck
    // transform after support is lost or a replacement takes its network ID.
    public void SetGrip(GripContact point, Vec world, Vec outward, Vec speed)
    {
        pendingRise = 0;
        pendingHold = default;
        if (point.Truck.Generation == 0 || point.Truck.NetworkId == 0 ||
            point.Part is < GripPart.Door or > GripPart.RoofEdge ||
            !FootMath.Valid(world) || !FootMath.Valid(outward) || !FootMath.Valid(speed) ||
            V(outward).LengthSquared() is < .98f or > 1.02f || MathF.Abs(outward.Y) >= .65f ||
            V(speed).LengthSquared() > 10000) return;
        marker = V(world);
        normal = V(outward);
        velocity = V(speed);
        pendingHold = point;
    }

    // Follow only the measured rise of this hop. The gloves stop short
    // of the rim until the motor accepts it. No grip, body or load here.
    internal void ReachForEdge(GripPoint p,float fraction)
    {
        SetGrip(p.Contact,p.World,p.Normal,p.Velocity);
        // At the surveyed height this leaves about four centimetres to close.
        if (pendingHold.Part==GripPart.RoofEdge && float.IsFinite(fraction))
            pendingRise=Math.Clamp(fraction,0,.92f);
    }

    private void Hold(Pose pose, Link root, bool fresh, float dt)
    {
        var point = pendingHold;
        pendingHold = default;
        float rise = Airborne && pose.Grip==default ? pendingRise : 0;
        pendingRise = 0;
        if (pose.Carrying || pose.BedSeated || Water != WaterMotion.Dry || OnLedge ||
            pose.Grip != default && (point != pose.Grip || pose.Support != default &&
                pose.Support.Truck != point.Truck || pose.Hanging && (pose.Crouched || pose.Support != default)))
        {
            ClearHold();
            return;
        }
        if (pose.Grip == default && rise==0)
        {
            if (grasp == 0 && handArc == 0) return;
            // Let go in body space. A departing truck must not stretch
            // either arm or pull the released rider after the grip ends.
            rail += root.P - railOrigin;
            railOrigin = root.P;
            grasp = Math.Max(0, grasp - dt / .16f);
            handArc = held.Part==GripPart.RoofEdge ? Math.Max(0,handArc-dt/.10f) : grasp;
            if (grasp == 0 && handArc==0) ClearHold();
            return;
        }

        var delta = marker - root.P;
        if (rise==0 && (delta.LengthSquared() > 4 || delta.Y is < .30f or > 1.91f)) { ClearHold(); return; }
        if (held != point)
        {
            previousVelocity = velocity;
            inertial = default;
            grasp = handArc = 0;
        }
        held = point;
        dangling = pose.Hanging;
        along = Turn(yaw:MathF.Atan2(-normal.X, -normal.Z) / Rad);
        handSpan = point.Part == GripPart.Door ? .07f : .17f;
        rail = marker;
        railOrigin = root.P;
        if (rise>0)
        {
            handArc=rise;
            grasp=0;
            return;
        }
        // Keep the hands fixed and let the free lower body lag a turn or
        // brake by a few centimetres. No acceleration is fed back to physics.
        var acceleration = (previousVelocity - velocity) / Math.Max(.01f, dt);
        previousVelocity = velocity;
        var sway = Limit(Vector3.Zero, acceleration with { Y = 0 }, 14);
        inertial = Vector3.Lerp(inertial, sway * .003f, 1 - MathF.Exp(-9 * dt));
        // The owner already reached up. A peer first learns of the grip
        // at contact, so let its hands settle ahead of the swinging boots.
        bool prepared = grasp==0 && handArc>0;
        grasp = fresh ? 1 : Math.Min(1, grasp + dt / .18f);
        handArc = point.Part!=GripPart.RoofEdge ? grasp :
            fresh || prepared ? 1 : Math.Min(1,handArc+dt/.08f);
        pressure = reaching = raised = 0;
    }

    private void HoldPosture(ref Link pelvis, ref float lean, ref float roll, ref float twist)
    {
        if (grasp == 0) return;
        float weight = GripWeight;
        var local = Vector3.Transform(rail - railOrigin, Quaternion.Conjugate(along));
        float low = MathF.Max(Crouch, Smooth((1.20f - local.Y) / .48f) * .43f);
        float height = dangling ? .892f : .876f - .436f * low - .058f * Smooth((.70f - local.Y) / .32f);
        float angle = dangling ? 2 : 6 + 18 * low;
        float shift = dangling ? -.02f : Math.Clamp(local.Z - .52f, -.19f, .125f);
        var hips = new Link(railOrigin, along).Point(local.X * .73f, height, shift);
        if (dangling) hips += inertial;
        pelvis = Put(Joint.Pelvis, new(Vector3.Lerp(pelvis.P, hips, weight),
            Quaternion.Slerp(pelvis.Q, along, weight)));
        lean += (angle - lean) * weight;
        twist *= 1 - weight;
        roll *= 1 - weight;
        pitchAtHold = -59 - 85 * Smooth((local.Y - height - .18f) / .62f);
    }

    private void TuckLeg(int side, ref Link foot)
    {
        if (!Hanging) return;
        var brace = new Link(railOrigin + inertial * 2, along);
        var boot = brace.At(.137f * side, .315f + .052f * side, -.29f + .065f * side, 29, 11 * side);
        foot = new(Vector3.Lerp(foot.P, boot.P, GripWeight), Quaternion.Slerp(foot.Q, boot.Q, GripWeight));
    }

    private void HoldHand(int side, ref Vector3 grip, ref Quaternion facing)
    {
        if (handArc == 0) return;
        var pitch = pitchAtHold;
        var center = rail + Vector3.Transform(new Vector3(handSpan * side, 0, 0), along);
        if (held.Part == GripPart.RoofEdge)
        {
            pitch = -144 + MathF.Asin(normal.Y) / Rad;
            // Lift on the outside of the panel before reaching over its rim.
            center += (normal * .18f + Vector3.UnitY * .14f) * Smooth(4 * handArc * (1-handArc));
        }
        var palm = along * Turn(pitch) * Turn(yaw:-90 * side);
        grip = Vector3.Lerp(grip, center, HandWeight);
        facing = Quaternion.Slerp(facing, palm, HandWeight);
    }

    // A roof is solid behind the edge. Curling all three joints around it
    // like a roll bar would bury the fingertips inside the roof. The pads
    // land on top, about 30 mm above the palm target. Thumb stays outside.
    private void EdgeFingers(int side, int finger, Quaternion wrist,
        ref Quaternion start, ref Quaternion mid, ref Quaternion tip)
    {
        float weight = HandWeight;
        if (finger == 0)
        {
            var wall = along * Turn(MathF.Asin(normal.Y) / Rad);
            Quaternion Across(float x, float y, float z) =>
                Aim(Vector3.Transform(new Vector3(-side * x,y,z), wall),wrist);
            start = Quaternion.Slerp(start, Across(.76f,.12f,.64f), weight);
            mid = Quaternion.Slerp(mid, Across(.97f,.22f,.09f), weight);
            tip = Quaternion.Slerp(tip, Across(.92f,.40f,-.05f), weight);
            return;
        }
        var (a,b,c) = finger switch
        {
            1 => (16,58,65), 2 => (23,61,69), 3 => (18,57,68), _ => (4,40,66)
        };
        Quaternion Curl(Quaternion from,int angle) =>
            Quaternion.Slerp(from, wrist * Turn(roll:-side * angle), weight);
        start = Curl(start,a);
        mid = Curl(mid,b);
        tip = Curl(tip,c);
    }

    private void ClearHold()
    {
        dangling = false;
        held = pendingHold = default;
        grasp = handArc = pendingRise = 0;
    }
}
