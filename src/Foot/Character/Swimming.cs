using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    public WaterMotion Water { get; private set; }
    public float SurfaceY { get; private set; }
    public float Immersion { get; private set; }
    internal float Stroke { get; private set; }
    internal bool Sculling { get; private set; }
    internal bool FreeRight => !Carrying && raised <= .01f && reaching <= 0;
    private float floating, propulsion, wading, waterHeight;
    private Quaternion swimFacing;
    private Link swimmer;
    private float FloatWeight => Smooth(floating) * (1 - MountWeight);

    private void EnterWater(Pose pose, bool airborne, float dt)
    {
        var water = pose.Water;
        float depth = pose.SurfaceY - pose.Position.Y;
        if (airborne || !float.IsFinite(depth) || depth is <= 0 or > 1.65f ||
            water is not (WaterMotion.Wading or WaterMotion.Swimming)) water = WaterMotion.Dry;
        bool swimming = water == WaterMotion.Swimming;
        bool fresh = !started || Seated;
        SurfaceY = water == WaterMotion.Dry ? 0 : pose.SurfaceY;
        Immersion = water == WaterMotion.Dry ? 0 : depth;
        Water = water;
        var direction = V(pose.SwimDirection) with { Y = 0 };
        bool moving = swimming && direction.LengthSquared() is > .1f and < 1.45f;
        if (swimming)
        {
            waterHeight = depth;
            Stroke = float.IsFinite(pose.Stroke) ? pose.Stroke - MathF.Floor(pose.Stroke) : 0;
        }
        float emerge = airborne ? 0 : .22f;
        float reach = swimming ? 1 : 0;
        floating = fresh || emerge == 0 ? reach : Math.Clamp(floating + (swimming ? dt : -dt) / emerge, 0, 1);
        var facing = Turn(yaw:pose.Yaw);
        Sculling = !moving;
        // A backward or sideways swim uses a shorter pull. Keep the
        // shoulders facing the view when the other hand has equipment.
        float drive = 0;
        if (moving)
        {
            var travel = Vector3.Transform(Vector3.Normalize(direction), Quaternion.Conjugate(facing));
            drive = .67f + .33f * travel.Z;
            float bank = pose.Carrying || raised > 0 ? 9 : 31;
            facing = Turn(yaw:pose.Yaw + bank * travel.X);
        }
        propulsion = fresh ? drive : Ease(propulsion, drive, 9, dt);
        swimFacing = fresh || floating == 0 ? facing :
            Quaternion.Slerp(swimFacing, facing, 1 - MathF.Exp(-12 * dt));
        float high = water == WaterMotion.Wading ? Smooth((depth - .07f) / .58f) : 0;
        wading = fresh ? high : Ease(wading, high, 13, dt);
        if (wading < .001f) wading = 0;
    }

    private void WaterLeg(int side, ref Link ankle)
    {
        float t = MathF.Tau * (Stroke + (side < 0 ? 0 : .5f));
        // Tread with alternating bent knees. Lengthen and quicken the
        // flutter kick behind the body while travelling.
        float kick = MathF.Sin(3 * t);
        var tread = new Vector3(side * (.15f + .075f * MathF.Cos(t)),
            -.53f + .105f * MathF.Sin(t), -.14f - .105f * MathF.Cos(t));
        var flutter = new Vector3(side * .125f, -.17f + .120f * kick, -.756f - .026f * MathF.Cos(3 * t));
        var target = Vector3.Lerp(tread, flutter, propulsion);
        var point = Bone(Joint.Pelvis).Point(target);
        point.Y = MathF.Max(point.Y, swimmer.P.Y + .13f);
        var rotation = swimmer.Q * Turn(36 + propulsion * (75 + 17 * kick), side * 12);
        ankle = new(Vector3.Lerp(ankle.P, point, FloatWeight), Quaternion.Slerp(ankle.Q, rotation, FloatWeight));
    }

    private void SwimPosture(Link root, ref Link pelvis, ref float lean, ref float roll, ref float twist)
    {
        float blend = FloatWeight;
        if (blend == 0) return;
        swimmer = new(root.P, swimFacing);
        float t = MathF.Tau * Stroke;
        float bob = MathF.Sin(2 * t) * .017f;
        var hips = swimmer.At(0, waterHeight - .457f + .181f * propulsion + bob,
            -.088f - .218f * propulsion);
        pelvis = Put(Joint.Pelvis, new(Vector3.Lerp(pelvis.P, hips.P, blend),
            Quaternion.Slerp(pelvis.Q, hips.Q, blend)));
        lean += (12 + propulsion * 49 - lean) * blend;
        roll += ((2 + propulsion * 7) * MathF.Sin(t) - roll) * blend;
        twist += (13 * MathF.Cos(t) * propulsion - twist) * blend;
    }

    private void WaterReach(int side, ref Vector3 grip, ref Quaternion rotation)
    {
        float blend = FloatWeight;
        if (blend == 0) return;
        float t = MathF.Tau * (Stroke + (side < 0 ? 0 : .5f));
        float sweep = MathF.Sin(t), reach = MathF.Cos(t);
        // At phase zero the extended hand enters the surface. Follow the
        // catch with a deep pull, then recover above water on the outside.
        var stroke = new Vector3(side * (.216f - .014f * sweep + .100f * (1 - reach)),
            -.163f * sweep - .049f * (1 - reach), .147f + .385f * reach + .129f * MathF.Max(0, -sweep));
        var scull = new Vector3(side * (.305f + .139f * sweep),
            -.076f * (1 - reach), .23f + .194f * reach);
        var target = Vector3.Lerp(scull, stroke, propulsion) + Vector3.UnitY * waterHeight;
        var palm = swimmer.Q * Turn(yaw:side * (16 - 25 * reach)) *
            Turn(roll:side * 90) * Turn(-90 + 24 * sweep);
        grip = Vector3.Lerp(grip, swimmer.Point(target), blend);
        rotation = Quaternion.Slerp(rotation, palm, blend);
    }

    private void ResetWater()
    {
        Water = WaterMotion.Dry;
        SurfaceY = Immersion = floating = propulsion = wading = Stroke = 0;
    }
}
