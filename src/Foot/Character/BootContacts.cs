using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot;

// One detector for the local, rendered actor. A peer receives the contact
// event, never a second prediction from its interpolated copy of this rig.
internal sealed class BootContacts
{
    private struct Sole
    {
        private bool lifted;
        internal bool Arrived(float above)
        {
            // Hysteresis ignores IK settling and rest-pose breathing. The
            // smallest authored turning step rises 32 mm off its support.
            if (above > .018f) lifted = true;
            if (!lifted || above > .004f) return false;
            lifted = false;
            return true;
        }
    }

    private Sole left, right;
    private Vector3 previous;
    private bool tracking, landing;
    private float quiet;

    internal void Clear()
    {
        left = right = default;
        tracking = landing = false;
        quiet = 0;
    }

    internal bool Sample(HumanRig person, Pose pose, float seconds, ISurfaceProbe surface, out Footstep step)
    {
        step = default;
        if (person.Seated || person.OnLedge || person.Player != pose.Player || surface == null ||
            !FootMath.Valid(pose.Position) || !float.IsFinite(seconds) || seconds > .25f)
        {
            Clear();
            return false;
        }
        if (seconds <= 0) return false;
        var position = Skeleton.V(pose.Position);
        var delta = position - previous;
        previous = position;
        if (!tracking || delta.LengthSquared() > 1)
        {
            Clear();
            tracking = true;
            return false;
        }
        quiet = MathF.Max(0, quiet - seconds);
        if (person.Airborne)
        {
            // A jump is one impact, even if the second boot settles later.
            landing = true;
            left = right = default;
            return false;
        }

        float a = person.SoleGap(true, pose.Position.Y), b = person.SoleGap(false, pose.Position.Y);
        bool l = left.Arrived(a), r = right.Arrived(b);
        bool impact = landing && MathF.Min(a, b) <= .008f;
        if (!impact && (landing || (!l && !r) || quiet > 0)) return false;
        bool lead = impact || (l && r) ? a <= b : l;
        var point = (lead ? person.LeftBoot : person.RightBoot).World;
        if (impact)
        {
            landing = false;
            left = right = default;
        }
        // Only probe the floor at a real contact. A missing support is
        // silence. Unknown material on verified ground gets a neutral tap.
        if (!FootMath.Valid(point) || !surface.TrySurface(point, out var boot) ||
            !FootMath.Valid(boot.Velocity) || !float.IsFinite(boot.Depth)) return false;
        var velocity = delta / seconds - Skeleton.V(boot.Velocity);
        float speed = MathF.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        if (!impact && (speed < .12f || pose.SpeedMps < .12f)) return false;
        float weight = impact ? .90f :
            (.45f + .43f * MathF.Min(1, speed / 5.4f)) * (1 - .44f * person.Crouch);
        if (boot.Kind == GroundKind.ShallowWater)
            weight *= .84f + .60f * Math.Clamp(boot.Depth / .45f, 0, 1);
        step = new(boot.Kind, point, MathF.Min(1, weight), lead, impact);
        quiet = impact ? .12f : .065f;
        return true;
    }
}
