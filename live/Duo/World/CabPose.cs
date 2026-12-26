using System;

namespace HillCrew.Lab;

// Metres from the course origin. +Z faces forward, yaw turns clockwise in
// degrees, and reverse speed is negative. Only the local driver integrates.
internal readonly record struct CabPose(float X, float Z, float Yaw, float Speed)
{
    private const float Limit = 14, Forward = 4.5f, Reverse = 2.8f;
    private const float Rad = MathF.PI / 180;

    public bool Valid => MathF.Abs(X) <= Limit && MathF.Abs(Z) <= Limit &&
        Yaw >= 0 && Yaw < 360 && Speed >= -Reverse && Speed <= Forward;

    // Test both oriented rectangles. A heading change counts as movement even
    // when a front corner, rather than the centre, would hit the other truck.
    private float AxisGap(CabPose other)
    {
        const float halfWidth = .95f, halfLength = 2f;
        float dx = other.X - X, dz = other.Z - Z;
        float c = MathF.Cos(Yaw * Rad), s = MathF.Sin(Yaw * Rad);
        float angle = (other.Yaw - Yaw) * Rad;
        float lateral = MathF.Abs(MathF.Sin(angle)), along = 1 + MathF.Abs(MathF.Cos(angle));
        return MathF.Max(MathF.Abs(dx * c - dz * s) - (halfWidth * along + halfLength * lateral),
            MathF.Abs(dx * s + dz * c) - (halfLength * along + halfWidth * lateral));
    }

    private float Clearance(CabPose other) => MathF.Max(AxisGap(other), other.AxisGap(this));

    public CabPose Drive(float throttle, float steer, float delta, CabPose other)
    {
        var stopped = this with { Speed = 0 };
        if (throttle == 0 || !float.IsFinite(throttle) || !float.IsFinite(steer) ||
            !float.IsFinite(delta) || delta <= 0) return stopped;
        delta = MathF.Min(delta, .1f);
        float speed = Math.Clamp(throttle, -1, 1) * (throttle > 0 ? Forward : Reverse);
        float turn = Math.Clamp(steer, -1, 1) * speed * 18 * delta;
        float heading = (Yaw + turn * .5f) * Rad;
        var next = new CabPose(X + speed * delta * MathF.Sin(heading),
            Z + speed * delta * MathF.Cos(heading), (Yaw + turn + 360) % 360, speed);
        if (!next.Valid) return stopped;
        // During a window switch an in-flight peer update can leave a small
        // overlap. Permit motion that reduces it so neither vehicle is stuck.
        float gap = next.Clearance(other);
        return gap >= 0 || gap > Clearance(other) ? next : stopped;
    }
}
