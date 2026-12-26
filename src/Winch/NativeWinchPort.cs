#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Winch;

/// <summary>Late-bound projection of the stock winch. Resolve the component again for each operation.
/// A truck generation is never a license to reuse a Transform captured on an earlier frame.</summary>
public sealed class NativeWinchPort : IWinchPort
{
    private const float MatchMetres = 0.2f;
    private readonly Func<Truck, object?> resolve;
    private readonly Func<object, uint?>? portableIdentity;
    private readonly Dictionary<Truck, (uint Id, Vec? Socket, Vec? Anchor)> active = new();
    private uint serial;

    public NativeWinchPort(Func<Truck, object?> resolve, Func<object, uint?>? portableIdentity = null)
    {
        this.resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        this.portableIdentity = portableIdentity;
    }

    internal static IWinchPort? Discover(ICrew crew)
    {
        var type = Live.TypeOf("Il2Cpp.VehicleWinchSystem");
        if (type == null) return null;
        return new NativeWinchPort(truck => Live.VehicleWinch(crew.FindTruck(truck)), Live.StockAnchorId);
    }

    internal void Clear() => active.Clear();

    private static bool Flag(object? value, out bool result)
    {
        result = false;
        if (value == null) return false;
        if (value is not bool)
            value = Live.Get(value, "Value") is bool member ? member : Live.Call(value.GetType(), "op_Implicit", value);
        if (value is not bool flag) return false;
        result = flag;
        return true;
    }

    private static Vec? Endpoint(object? value)
    {
        if (value == null) return null;
        if (Live.TryPosition(value, out var p)) return p;
        // Fusion's Vector3Compressed has implicit conversions to both Vector2 and Vector3.
        if (Live.Get(value, "X") is float x && Live.Get(value, "Y") is float y && Live.Get(value, "Z") is float z)
            return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) ? new Vec(x,y,z) : null;
        object vector = Live.Get(value, "Value") ?? Live.Call(value.GetType(), "op_Implicit", value);
        return Live.TryPosition(vector, out p) ? p : null;
    }

    private static float Squared(Vec a, Vec b)
    {
        float x = a.X-b.X, y = a.Y-b.Y, z = a.Z-b.Z;
        return x*x + y*y + z*z;
    }

    private static bool Moved(Vec? old, Vec? current) =>
        old.HasValue && current.HasValue && Squared(old.Value, current.Value) > MatchMetres * MatchMetres;

    public bool TryRead(Truck truck, out WinchReadback value)
    {
        bool valid = false;
        try { return valid = Read(truck, resolve(truck), out value); }
        finally
        {
            // A gap invalidates the old identity even if the recovered cable looks identical.
            if (!valid) active.Remove(truck);
        }
    }

    private bool Read(Truck truck, object? winch, out WinchReadback value)
    {
        value = default;
        if (truck.Generation == 0 || !Live.Alive(winch) ||
            !Flag(Live.Get(winch, "WinchIsAttached") ?? Live.Call(winch, "WinchIsAttached"), out var attached)) return false;
        if (!attached)
        {
            active.Remove(truck);
            value = new(truck, 0, false, 0, 0, false, false);
            return true;
        }

        if (Live.Get(winch, "RopeLength") is not float length || !float.IsFinite(length) || length < 0 ||
            Live.Get(winch, "NormalizedTension") is not float tension || !float.IsFinite(tension) ||
            !Flag(Live.Get(winch, "IsStalled"), out var stall) ||
            !Flag(Live.Get(winch, "IsSlipping"), out var slip)) return false;

        // The contract targets fixed anchors. Avoid reusing an old grant after the stock
        // driver moves either endpoint, even if no frame observed a detached cable.
        var socket = Endpoint(Live.Get(winch, "WinchAttachPointInCar"));
        var anchor = Endpoint(Live.Get(winch, "WinchAnchorPoint"));
        if (!active.TryGetValue(truck, out var previous) ||
            Moved(previous.Socket, socket) || Moved(previous.Anchor, anchor))
        {
            if (serial == uint.MaxValue) return false;
            previous = (++serial, socket, anchor);
            active[truck] = previous;
        }
        value = new(truck, previous.Id, true, length, tension, stall, slip);
        return true;
    }

    private static int Count(object? items)
    {
        object size = Live.Get(items, "Length") ?? Live.Get(items, "Count");
        return size switch
        {
            int n when n >= 0 => n,
            long n when n is >= 0 and <= int.MaxValue => (int)n,
            _ => 0
        };
    }

    private static object? At(object? items, int index) => items switch
    {
        Array array => array.GetValue(index),
        _ => Live.Call(items, "get_Item", index) ?? Live.Call(items, "get_Item", (long)index)
    };

    private static bool SupportsSelection(object winch, object anchor, object transform)
    {
        foreach (var method in winch.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (method.Name != "SelectWorldWinchPoint" || method.ContainsGenericParameters) continue;
            var p = method.GetParameters();
            if (p.Length == 2 && p[0].ParameterType.IsInstanceOfType(anchor) &&
                p[1].ParameterType.IsInstanceOfType(transform)) return true;
        }
        return false;
    }

    private static bool Issue(object winch, string method, params object[] args) =>
        Live.Invoke(winch, method, out var result, args) && result is not false;

    public bool TryClip(Truck truck, Target target)
    {
        if (target.Socket < 1 || target.Kind is not (TargetKind.Tree or TargetKind.Portable) ||
            (target.Kind == TargetKind.Portable) != (target.ObjectId != 0) ||
            !float.IsFinite(target.World.X) || !float.IsFinite(target.World.Y) || !float.IsFinite(target.World.Z)) return false;
        object? winch = resolve(truck);
        if (winch == null || !Read(truck, winch, out var initial) || initial.Attached) return false;

        object sockets = Live.Get(winch, "CarWinchPoints");
        int socketCount = Count(sockets);
        if (socketCount > 128 || target.Socket > socketCount) return false;
        object? socket = At(sockets, target.Socket - 1);
        if (socket == null || !Live.Alive(socket)) return false;
        object origin = Live.Get(socket, "position");
        if (!Live.TryPosition(origin, out var from)) return false;

        // Use the owner's current stock candidate list. Never inject the requested world
        // position as an anchor, or treat a moving body as a stationary tree.
        object aim = Live.CameraForward(from, target.World);
        if (aim == null || !Live.Invoke(winch, "UpdatePotentialAnchorPoints", out var refresh, socket, false, aim)
            || refresh is false or int and < 0) return false;
        object points = Live.Get(winch, "WorldAnchorPoints");
        int count = Count(points);
        if (count > 4096) return false;
        object? selected = null;
        Vec end = default;
        for (int i = 0; i < count; i++)
        {
            object? candidate = At(points, i);
            if (candidate == null || !Live.TryPosition(Live.Get(candidate, "Position"), out var position) ||
                Squared(position, target.World) > MatchMetres * MatchMetres) continue;
            if (selected != null) return false; // ambiguous
            selected = candidate;
            end = position;
        }
        if (selected == null || !Live.Alive(Live.Get(selected, "Collider")) ||
            !Flag(Live.Get(selected, "IsRigidbody"), out var moving) || moving) return false;
        uint? identity = portableIdentity?.Invoke(selected);
        if (target.Kind == TargetKind.Portable ? identity != target.ObjectId : identity.HasValue) return false;
        float limit = Live.FreeWinchRange(winch);
        if (!float.IsFinite(limit) || limit <= 0 || Squared(from, end) > limit*limit) return false;
        if (Live.Call(winch, "IsAnchorInRange", selected, origin) is not true ||
            !SupportsSelection(winch, selected, socket)) return false;

        return Issue(winch, "SelectCarWinchPoint", socket) &&
            Issue(winch, "SelectWorldWinchPoint", selected, socket);
    }

    public bool TryDetach(Truck truck, uint cable)
    {
        object? winch = resolve(truck);
        return winch != null && cable != 0 && Read(truck, winch, out var current) &&
            current.Cable == cable && Issue(winch, "DetachOwnWinch");
    }
}
