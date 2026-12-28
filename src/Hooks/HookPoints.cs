#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Hooks;

// Index is the one-based CarWinchPoints slot, never its position in a filtered list.
public readonly record struct HookSocket(Truck Truck, int Index, Vec World, float MaxRange,
    bool Available = true, bool CanTake = true)
{
    public bool CanSelect { get; init; } = true;
    public Target Pickup => new(Index, TargetKind.None, World);
}

// ObjectId is required for portable anchors. A tree is identified only by its in-scene position.
public readonly record struct HookAnchor(TargetKind Kind, Vec World, uint ObjectId = 0,
    bool Clear = true, bool InNativeRange = true)
{
    public Truck Destination { get; init; } = default;
    public int DestinationSocket { get; init; } = 0;
    public Vec DestinationLocal { get; init; } = default;
    public Target At(int socket) => new(socket, Kind, World, ObjectId)
    {
        Destination = Destination, DestinationSocket = DestinationSocket, DestinationLocal = DestinationLocal
    };
}

public enum HookProblem
{
    None, MissingSocket, NoAnchor, InvalidPoint, Obstructed, OutOfReach,
    BeyondCable, Ambiguous
}

// No physics, game object or net state. The line always ends at the hand, even over a valid tree.
public readonly record struct HookLine(Hand Hand, HookSocket Socket, Target Target, HookProblem Problem)
{
    public Vec? PlantSpot { get; init; } = null;
    public bool CanClip => Problem == HookProblem.None && Target.Kind is
        TargetKind.Tree or TargetKind.World or TargetKind.Portable or TargetKind.Vehicle;
    public float RemainingMetres => MathF.Max(0, Socket.MaxRange - HookPoints.Distance(Socket.World, Hand.World));

    // The renderer can reuse its vertex buffer. Low slack as the player approaches the range limit.
    public void Sample(Span<Vec> vertices)
    {
        if (vertices.Length < 2) throw new ArgumentException("Need at least two line vertices", nameof(vertices));
        var a = Socket.World;
        var b = Hand.World;
        float sag = MathF.Min(0.65f, MathF.Min(HookPoints.Distance(a, b) * 0.08f, RemainingMetres * 0.4f));
        vertices[0] = a;
        vertices[^1] = b;
        for (int i = 1; i < vertices.Length - 1; i++)
        {
            float t = (float)i / (vertices.Length - 1);
            vertices[i] = new Vec(a.X + t * (b.X - a.X),
                a.Y + t * (b.Y - a.Y) - sag * 4 * t * (1 - t), a.Z + t * (b.Z - a.Z));
        }
    }
}

public static class HookPoints
{
    // Walking interaction distance and cross-peer matching tolerance, respectively.
    // The game decides whether a selected stock point is in winching range.
    public const float HandReach = 1.5f;
    public const float MatchTolerance = 0.2f;

    internal static bool Valid(Vec v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    internal static float Distance(Vec a, Vec b)
    {
        float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
        return MathF.Sqrt(x*x + y*y + z*z);
    }

    internal static bool Usable(HookSocket s) => s.Available && s.Truck.Generation != 0 &&
        s.Index is > 0 and <= 128 && float.IsFinite(s.MaxRange) && s.MaxRange > 0 && Valid(s.World);

    public static HookProblem Pickup(Hand hand, IReadOnlyList<HookSocket> sockets, out HookSocket socket)
    {
        socket = default;
        if (!Valid(hand.World)) return HookProblem.InvalidPoint;
        float nearest = float.PositiveInfinity;
        var problem = HookProblem.MissingSocket;
        for (int i = 0; i < sockets.Count; ++i)
        {
            var s = sockets[i];
            if (!Usable(s) || !s.CanTake) continue;
            float distance = Distance(hand.World, s.World);
            if (distance > HandReach || distance > s.MaxRange || distance > nearest) continue;
            if (distance == nearest) { problem = HookProblem.Ambiguous; continue; }
            nearest = distance;
            socket = s;
            problem = HookProblem.None;
        }
        return problem;
    }

    // Keep the picked socket even when another vehicle or a nearer point comes into reach.
    public static HookProblem Carry(Hand hand, Truck truck, int index, IReadOnlyList<HookSocket> sockets,
        out HookSocket socket)
    {
        socket = default;
        if (!Valid(hand.World)) return HookProblem.InvalidPoint;
        bool found = false;
        for (int i = 0; i < sockets.Count; ++i)
        {
            var s = sockets[i];
            if (s.Truck != truck || s.Index != index || !Usable(s)) continue;
            if (found) return HookProblem.Ambiguous;
            found = true;
            socket = s;
        }
        if (!found) return HookProblem.MissingSocket;
        return Distance(socket.World, hand.World) > socket.MaxRange ? HookProblem.BeyondCable : HookProblem.None;
    }

    internal static bool Identified(Truck source, Target t)
    {
        if (t.Kind == TargetKind.Vehicle)
            return t.ObjectId == 0 && t.Destination.NetworkId != 0 && t.Destination.NetworkId != source.NetworkId &&
                t.Destination.Generation != 0 && t.DestinationSocket is > 0 and <= 128 && Valid(t.DestinationLocal);
        if (t.Destination != default || t.DestinationSocket != 0 || t.DestinationLocal != default) return false;
        return (t.Kind is TargetKind.Tree or TargetKind.World && t.ObjectId == 0) ||
            (t.Kind == TargetKind.Portable && t.ObjectId != 0);
    }

    // Both point transforms are passed through ToLocal. Stock compressed
    // readback rounds each component to a millimetre.
    internal const float LocalTolerance = .002f;
    // Parked selection uses both identities and the original slot location.
    // Under load the rendered socket can drift over 15 mm on the guest.
    internal const float VehicleTolerance = .01f;

    internal static bool SameVehicle(Target actual, Target shown) =>
        actual.Kind == TargetKind.Vehicle && shown.Kind == actual.Kind && actual.Socket == shown.Socket &&
        actual.ObjectId == 0 && shown.ObjectId == 0 && actual.Destination == shown.Destination &&
        actual.DestinationSocket == shown.DestinationSocket && Valid(actual.World) && Valid(shown.World) &&
        Distance(actual.DestinationLocal, shown.DestinationLocal) <= VehicleTolerance;

    internal static HookProblem Validate(Hand? hand, HookSocket socket, HookAnchor anchor)
    {
        if (!Usable(socket) || !Identified(socket.Truck, anchor.At(socket.Index)) ||
            hand.HasValue && !Valid(hand.Value.World) || !Valid(anchor.World)) return HookProblem.InvalidPoint;
        if (!anchor.InNativeRange || Distance(socket.World, anchor.World) > socket.MaxRange ||
            hand.HasValue && Distance(socket.World, hand.Value.World) > socket.MaxRange) return HookProblem.BeyondCable;
        if (!anchor.Clear) return HookProblem.Obstructed;
        return hand.HasValue && Distance(hand.Value.World, anchor.World) > HandReach
            ? HookProblem.OutOfReach : HookProblem.None;
    }

    // Local preview chooses the nearest reachable stock target to the hand.
    public static HookLine Preview(Hand hand, HookSocket socket, IReadOnlyList<HookAnchor> anchors)
    {
        float nearest = float.PositiveInfinity;
        float rejected = float.PositiveInfinity;
        var problem = HookProblem.NoAnchor;
        Target target = default;
        for (int i = 0; i < anchors.Count; ++i)
        {
            var a = anchors[i];
            float distance = Distance(hand.World, a.World);
            var error = Validate(hand, socket, a);
            if (error != HookProblem.None)
            {
                if (float.IsPositiveInfinity(nearest) && (distance < rejected || problem == HookProblem.NoAnchor))
                {
                    rejected = distance;
                    problem = error;
                }
                continue;
            }
            if (distance > nearest) continue;
            if (distance == nearest) { problem = HookProblem.Ambiguous; continue; }
            nearest = distance;
            target = a.At(socket.Index);
            problem = HookProblem.None;
        }
        if (problem == HookProblem.None)
            problem = Resolve(hand, socket, target, anchors, out _);
        return new HookLine(hand, socket, problem == HookProblem.None ? target : default, problem);
    }

    // Repeat against the authority's own anchor list. Do not silently fall back to a different tree.
    public static HookProblem Resolve(Hand hand, HookSocket socket, Target target,
        IReadOnlyList<HookAnchor> anchors, out int index) => ResolvePoint(hand, socket, target, anchors, out index);

    // A null hand is the point picker. It still needs a clear socket-to-point path.
    internal static HookProblem ResolvePoint(Hand? hand, HookSocket socket, Target target,
        IReadOnlyList<HookAnchor> anchors, out int index)
    {
        index = -1;
        if (target.Socket != socket.Index || !Identified(socket.Truck, target) ||
            !Valid(target.World)) return HookProblem.InvalidPoint;
        int found = -1;
        for (int i = 0; i < anchors.Count; ++i)
        {
            var a = anchors[i];
            // The stock fixed-end readback contains a position. An overlapping
            // portable and tree cannot be distinguished by that readback either.
            if (!Valid(a.World)) continue;
            if (target.Kind == TargetKind.Vehicle)
            {
                if (!SameVehicle(a.At(socket.Index), target)) continue;
            }
            else if (Distance(target.World, a.World) > MatchTolerance) continue;
            if (found >= 0) return HookProblem.Ambiguous;
            found = i;
        }
        if (found < 0 || anchors[found].Kind != target.Kind || anchors[found].ObjectId != target.ObjectId)
            return HookProblem.NoAnchor;
        if (target.Kind == TargetKind.Vehicle)
        {
            for (int i = 0; i < anchors.Count; ++i)
                if (i != found && Distance(anchors[i].World, anchors[found].World) <= MatchTolerance)
                    return HookProblem.Ambiguous;
        }
        var problem = Validate(hand, socket, anchors[found]);
        if (problem == HookProblem.None) index = found;
        return problem;
    }
}
