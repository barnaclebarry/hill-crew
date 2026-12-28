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
    private bool tracking, landing, swimming;
    private float quiet, stroke;

    internal void Clear()
    {
        left = right = default;
        tracking = landing = swimming = false;
        quiet = stroke = 0;
    }

    internal bool Sample(HumanRig person, Pose pose, float seconds, ISurfaceProbe surface, out Footstep step)
    {
        step = default;
        if (person.Seated || person.OnLedge || person.BedWeight > 0 || person.Player != pose.Player ||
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
            swimming = person.Water == WaterMotion.Swimming;
            stroke = person.Stroke;
            return false;
        }
        quiet = MathF.Max(0, quiet - seconds);
        if (person.Water == WaterMotion.Swimming)
        {
            // Open water may have no bottom. Only the confirmed transition
            // splashes, never the first pose of a late join or a warp.
            left = right = default;
            landing = false;
            float last = stroke;
            stroke = person.Stroke;
            if (!swimming)
            {
                if (quiet > 0) return false;
                swimming = true;
                quiet = .18f;
                step = new(GroundKind.ShallowWater, pose.Position with { Y = person.SurfaceY }, 1, true, false);
                return true;
            }
            bool pullLeft = stroke < last;
            float advance = stroke - last + (pullLeft ? 1 : 0);
            if (quiet > 0 || advance is <= 0 or > .25f ||
                !pullLeft && (last >= .5f || stroke < .5f || !person.FreeRight)) return false;
            var palm = (pullLeft ? person.LeftPalm : person.RightPalm).World;
            quiet = .18f;
            step = new(GroundKind.ShallowWater, palm with { Y = person.SurfaceY },
                person.Sculling ? .34f : .68f, pullLeft, false);
            return true;
        }
        swimming = false;
        if (surface == null) return false;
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
        bool wade = person.Water == WaterMotion.Wading;
        var medium = wade ? GroundKind.ShallowWater : boot.Kind;
        if (medium == GroundKind.ShallowWater)
            weight *= .84f + .60f * Math.Clamp((wade ? person.Immersion : boot.Depth) / .45f, 0, 1);
        if (wade) point = point with { Y = person.SurfaceY };
        step = new(medium, point, MathF.Min(1, weight), lead, impact);
        quiet = impact ? .12f : .065f;
        return true;
    }
}
