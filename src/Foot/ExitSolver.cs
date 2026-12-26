using System;
using HillCrew.V1;

namespace HillCrew.Foot
{
    // Y up, +Z forward. Chassis Y is the sill reference, not the roof.
    public readonly record struct ExitLayout(Vec Chassis, float Yaw, float DoorDistance = 1.65f,
        float RearDistance = 2.8f, float DoorForward = .18f);
    public readonly record struct Floor(float Height, float NormalY, float WaterDepth = 0f);
    public enum ExitSide { None, Left, Right, Rear }

    public interface IFootGround
    {
        bool TryFloor(Vec near, out Floor floor);
        // Reject obstacles over the whole standing capsule, including vehicle wheels.
        bool CanStand(Vec feet, float radius, float height);
    }

    public static class ExitSolver
    {
        public const float Radius = .30f;
        public const float Height = 1.82f;
        public const float SpeedLimit = .35f;
        public const float MaxStep = .32f;
        public const float MaxWaterDepth = .42f;
        public const float SlopeLimitDegrees = 42f;
        private static readonly float MinUp = MathF.Cos(SlopeLimitDegrees * MathF.PI / 180f);

        public static bool Walkable(Floor floor) =>
            float.IsFinite(floor.Height) && floor.NormalY >= MinUp && floor.NormalY <= 1.001f &&
            floor.WaterDepth >= 0 && floor.WaterDepth <= MaxWaterDepth;

        public static ExitCheck Find(TruckView truck, int seat, ExitLayout layout,
            IFootGround ground, out ExitSide chosen)
        {
            chosen = ExitSide.None;
            var blocked = new ExitCheck(truck.Truck, seat, false, default);
            if (truck.Truck.Generation == 0 || seat < 0 || seat > 3 ||
                !(MathF.Abs(truck.SpeedMps) <= SpeedLimit) || !FootMath.Valid(truck.Position) ||
                !FootMath.Valid(layout.Chassis) || !float.IsFinite(layout.Yaw) ||
                !(layout.DoorDistance >= 1 && layout.DoorDistance <= 3) ||
                !(layout.RearDistance >= 1 && layout.RearDistance <= 4) ||
                !(MathF.Abs(layout.DoorForward) <= 2)) return blocked;

            var first = seat % 2 == 0 ? ExitSide.Left : ExitSide.Right;
            for (int i = 0; i < 3; ++i)
            {
                var side = i switch
                {
                    0 => first,
                    1 => first == ExitSide.Left ? ExitSide.Right : ExitSide.Left,
                    _ => ExitSide.Rear
                };
                float x = side == ExitSide.Rear ? 0 : side == ExitSide.Left ? -layout.DoorDistance : layout.DoorDistance;
                float z = side == ExitSide.Rear ? -layout.RearDistance : layout.DoorForward;
                var point = FootMath.Offset(layout.Chassis, layout.Yaw, x, 0, z);
                if (!ground.TryFloor(point, out var floor) || !Walkable(floor)) continue;
                float drop = point.Y - floor.Height;
                if (drop > 1.45f || drop < -.42f) continue;
                var feet = point with { Y = floor.Height };
                if (!Supported(ground, feet) || !ground.CanStand(feet, Radius, Height)) continue;
                chosen = side;
                return new ExitCheck(truck.Truck, seat, true, feet);
            }
            return blocked;
        }

        // A single centre ray could place the player on a narrow stump or a cliff edge.
        internal static bool Supported(IFootGround ground, Vec feet)
        {
            const float pad = Radius * .78f;
            for (int i = 0; i < 4; i++)
            {
                var edge = feet with { X = feet.X + (i == 0 ? pad : i == 1 ? -pad : 0),
                    Z = feet.Z + (i == 2 ? pad : i == 3 ? -pad : 0) };
                if (!ground.TryFloor(edge, out var floor) || !Walkable(floor) ||
                    MathF.Abs(feet.Y - floor.Height) > MaxStep) return false;
            }
            return true;
        }
    }

    internal static class FootMath
    {
        public static float Delta(float dt) => float.IsFinite(dt) ? Math.Clamp(dt,0,.1f) : 0;
        public static float Angle(float a, float b, float t) =>
            MathF.IEEERemainder(a % 360 + MathF.IEEERemainder(b % 360 - a % 360,360)*t,360);
        public static float DistanceSquared(Vec a, Vec b)
        {
            var x=a.X-b.X;
            var y=a.Y-b.Y;
            var z=a.Z-b.Z;
            return x*x+y*y+z*z;
        }
        public static bool Valid(Vec v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        public static Vec Offset(Vec v, float yaw, float right, float up, float forward)
        {
            float theta = yaw * MathF.PI / 180;
            float s = MathF.Sin(theta), c = MathF.Cos(theta);
            return new(v.X + c * right + s * forward, v.Y + up, v.Z + c * forward - s * right);
        }
    }
}
