#nullable enable
using System;
using System.Numerics;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Seats;

internal sealed partial class HoodLook
{
    private readonly Type? physics = Live.TypeOf("UnityEngine.Physics");
    private readonly Type? rotation = Live.TypeOf("UnityEngine.Quaternion");
    private readonly Type? query = Live.TypeOf("UnityEngine.QueryTriggerInteraction");
    private object? ignore, contacts;
    private const int MaxContacts = 64;
    private Vector3 hood;

    private static Vector3 Vector(object? v)
    {
        if (!Live.TryPosition(v, out var p)) throw new InvalidOperationException("Missing camera vector");
        return new(p.X, p.Y, p.Z);
    }
    private static object Native(Vector3 v) => Live.Vector(new Vec(v.X, v.Y, v.Z));

    private static Quaternion Orientation(object transform)
    {
        var e = Vector(Live.Get(transform, "eulerAngles")) * (MathF.PI / 180);
        return Quaternion.CreateFromYawPitchRoll(e.Y, e.X, e.Z);
    }

    private static float Limit(object? source, string name, float baseline)
    {
        var value = Live.Get(source, name);
        return value is float f && float.IsFinite(f) && f > 0 ? f : baseline;
    }

    // Use the actual tire centers and radii in vehicle coordinates. World-space
    // axis-aligned bounds widen with yaw and would cause an inspection to drift.
    internal static (float Width, float Door) Measure(object car, bool passenger)
    {
        float width = 0, front = float.NegativeInfinity, rear = float.PositiveInfinity;
        foreach (var state in Live.Elements(Live.Get(car, "wheelState"), 24))
        {
            var wheel = Live.Get(state, "wheelCol");
            if (!Live.Alive(wheel) || !Live.TryPosition(Live.Call(car, "GetWheelLocalPosition", wheel), out var p) ||
                p.X * (passenger ? 1 : -1) is < .3f or > 3 || MathF.Abs(p.Z) > 8) continue;
            // Approximate half tire width from its measured radius.
            width = MathF.Max(width, MathF.Abs(p.X) + Math.Clamp(Limit(wheel, "tireRadius", .42f) * .43f, .10f, .32f));
            front = MathF.Max(front, p.Z);
            rear = MathF.Min(rear, p.Z);
        }
        float door = front > rear ? rear + .58f * (front - rear) : SeatLayout.Standard.Driver.Z;
        return (width > 0 ? width : SeatLayout.Standard.RightDoor.X, door);
    }

    public void Configure(object car, object anchor, object? controller, bool passenger)
    {
        var root = Live.Get(car, "transform");
        var eye = Live.Get(Live.Get(anchor, "transform"), "position");
        hood = Vector(Live.Call(root, "InverseTransformPoint", eye));
        var (width, door) = Measure(car, passenger);
        var offset = Vector(Live.Call(anchor, "GetLookDownOffset", 1f));
        Configure(passenger, width, door, offset, Limit(anchor, "MaxLookYaw", 60), Limit(anchor, "MaxLookPitchUp", 30),
            Limit(anchor, "MaxLookPitchDown", 15), Limit(controller, "mousePixelsForFullLook", 300));
        if (query != null) ignore = Enum.Parse(query, "Ignore");
        // 27598189 exposes SphereCastAll as a throwing interop stub. Its
        // seven-argument NonAlloc overload is a native binding. The result
        // buffer is a managed array in tests and an Il2CppStructArray in game.
        if (physics == null || contacts != null) return;
        foreach (var method in physics.GetMethods())
        {
            if (method.Name != "SphereCastNonAlloc" || !method.IsStatic || method.ReturnType != typeof(int)) continue;
            var parameters = method.GetParameters();
            if (parameters.Length != 7 || parameters[0].ParameterType != Live.TypeOf("UnityEngine.Vector3") ||
                parameters[6].ParameterType != query) continue;
            var array = parameters[3].ParameterType;
            contacts = array.IsArray ? Array.CreateInstance(array.GetElementType()!, MaxContacts) :
                array.GetConstructor(new[] {typeof(long)})?.Invoke(new object[] {(long)MaxContacts});
            if (contacts != null) break;
        }
    }

    private Vector3 Unobstructed(object root, Vector3 from, Vector3 delta)
    {
        float length = delta.Length();
        if (length < .001f || physics == null || ignore == null) return from;
        var direction = delta / length;
        if (contacts == null || Live.Call(physics, "SphereCastNonAlloc", Native(from), .18f,
            Native(direction), contacts, length, ~(1 << 2), ignore) is not int count ||
            count < 0 || count >= MaxContacts) return from;
        // Unsorted hits, truncated buffers and missing colliders must not move
        // the eye through a wall. Ignore only the occupied truck's own body.
        for (int i=0;i<count;i++)
        {
            var hit = contacts is Array array ? array.GetValue(i) : Live.Call(contacts, "get_Item", i);
            var transform = Live.Get(Live.Get(hit, "collider"), "transform");
            if (!Live.Alive(transform)) return from;
            if (Live.Same(transform, root) || Live.Call(transform, "IsChildOf", root) is true) continue;
            float distance = Live.Get(hit, "distance") as float? ?? 0;
            if (!float.IsFinite(distance)) return from;
            length = Math.Clamp(distance - .025f, 0, length);
        }
        return from + direction * length;
    }

    public void Render(object camera, object car, object anchor, float dt)
    {
        var root = Live.Get(car, "transform");
        var origin = Live.Get(anchor, "transform");
        var transform = Live.Get(camera, "transform");
        var position = Vector(Live.Get(origin, "position"));
        var basis = Orientation(root);
        var aim = Rotation(basis, Orientation(origin));
        var local = Offset(hood, dt);
        // Move sideways along the hood before going aft toward the door.
        // A wall that shortened the first leg must also prevent a move into the cab.
        var aft = Vector3.UnitZ * MathF.Min(0, local.Z);
        var across = Vector3.Transform(local - aft, basis);
        var eye = Unobstructed(root, position, across);
        if (aft != default && Vector3.DistanceSquared(eye, position + across) < .00001f)
            eye = Unobstructed(root, eye, Vector3.Transform(aft, basis));
        if (rotation == null || !Live.Set(transform, "position", Native(eye)) ||
            !Live.Set(transform, "rotation", Activator.CreateInstance(rotation, aim.X, aim.Y, aim.Z, aim.W)))
            throw new InvalidOperationException("Mounted camera pose unavailable");
    }
}
