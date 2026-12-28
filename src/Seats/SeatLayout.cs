#nullable enable
using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Seats;

/// <summary>Reads the interpolated local truck transform. No transform is sent to another peer.</summary>
public interface ISeatVisual
{
    bool TryTransform(Truck truck, out Vec position, out Vec eulerDegrees);
}

/// <summary>Conservative front pair when cabin landmarks are unavailable. +X right, +Y up, +Z forward in metres.</summary>
public readonly record struct SeatLayout(Vec Driver, Vec Passenger, Vec LeftDoor, Vec RightDoor, float Reach)
{
    public static SeatLayout Standard => new(new(-.43f, .84f, .25f), new(.43f, .84f, .25f),
        new(-1.1f, .15f, .25f), new(1.1f, .15f, .25f), 2f);

    public Vec Seat(int index) => index switch
    {
        0 => Driver, 1 => Passenger, _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal static bool Valid(Vec v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    internal static float Distance(Vec a, Vec b)
        => Vector3.Distance(new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z));

    internal static Vec World(Vec origin, Vec euler, Vec offset)
    {
        const float rad = MathF.PI / 180f;
        var rotation = Quaternion.CreateFromYawPitchRoll(euler.Y * rad, euler.X * rad, euler.Z * rad);
        var world = Vector3.Transform(new Vector3(offset.X, offset.Y, offset.Z), rotation);
        return new(origin.X + world.X, origin.Y + world.Y, origin.Z + world.Z);
    }
}
