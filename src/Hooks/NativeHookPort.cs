#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using HillCrew.V1;
using HillCrew.Host;

namespace HillCrew.Hooks;

// Local projections only. Nothing stored in HookSocket, HookAnchor or a packet is
// a component or a managed wrapper around an IL2CPP object.
internal sealed class NativeHookPort : IHookPort
{
    private readonly ICrew bus;
    private readonly IEnumerable<TruckView> trucks;
    private readonly Func<int, Hand?> handNow;
    private readonly List<HookSocket> sockets = new();
    private readonly List<HookAnchor> anchors = new();
    private readonly Dictionary<Truck, (int Socket, long At)> refreshed = new();
    private readonly HashSet<string> warnings = new();
    private readonly HookRenderer renderer = new();
    private readonly Type winchType = Live.TypeOf("Il2Cpp.VehicleWinchSystem");
    private readonly Type physics = Live.TypeOf("UnityEngine.Physics");

    public static bool Available => Live.TypeOf("Il2Cpp.VehicleWinchSystem") != null &&
        Live.TypeOf("UnityEngine.Vector3") != null && Live.TypeOf("UnityEngine.Physics") != null;

    internal NativeHookPort(ICrew bus, IEnumerable<TruckView> trucks, Func<int, Hand?> handNow)
    {
        this.bus = bus;
        this.trucks = trucks;
        this.handNow = handNow;
    }

    private void Warn(string problem)
    {
        if (warnings.Add(problem)) bus.Report("Hooks", problem);
    }

    private static int Size(object? source, int limit)
    {
        var n = source is ICollection c ? c.Count :
            Live.Get(source, "Count") ?? Live.Get(source, "Length");
        if (n is int count && count >= 0 && count <= limit) return count;
        if (n is long length && length >= 0 && length <= limit) return (int)length;
        return 0;
    }

    private static object? Item(object? source, int index) => source is IList list
        ? list[index] : Live.Call(source, "get_Item", index) ?? Live.Call(source, "get_Item", (long)index);

    private object? SystemFor(Truck truck)
    {
        var vehicle = bus.FindTruck(truck);
        if (!Live.Alive(vehicle)) return null;
        var winch = Live.Component(vehicle, winchType);
        return Live.Alive(winch) ? winch : null;
    }

    // Fusion's projected flags may expose a Value property or an implicit conversion.
    private static bool? Flag(object? value)
    {
        if (value == null) return null;
        if (value is bool flag) return flag;
        return (Live.Get(value, "Value") ?? Live.Call(value.GetType(), "op_Implicit", value)) as bool?;
    }

    public IReadOnlyList<HookSocket> Sockets(int player)
    {
        sockets.Clear();
        foreach (var view in trucks)
        {
            try
            {
                var winch = SystemFor(view.Truck);
                if (winch == null) continue;
                var readback = Live.Get(winch, "WinchIsAttached") ?? Live.Call(winch, "WinchIsAttached");
                if (Flag(readback) is not bool busy) { Warn("Cannot confirm a free winch."); continue; }
                float range = Live.FreeWinchRange(winch!);
                if (range <= 0) { Warn("Missing stock winch range. Pickup disabled for this vehicle."); continue; }
                var points = Live.Get(winch, "CarWinchPoints");
                int count = Size(points, 128);
                for (int i = 0; i < count; i++)
                {
                    var slot = Item(points, i);
                    if (Live.Alive(slot) && Live.TryPosition(Live.Get(slot, "position"), out var world))
                        sockets.Add(new HookSocket(view.Truck, i + 1, world, range, CanTake: !busy));
                }
            }
            catch (Exception e) { Warn($"Could not read winch sockets ({e.GetType().Name})."); }
        }
        return sockets;
    }

    public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket)
    {
        anchors.Clear();
        if (!socket.CanTake || handNow(player) is not Hand hand) return anchors;
        try
        {
            var winch = SystemFor(socket.Truck);
            if (winch == null) return anchors;
            var points = Live.Get(winch, "CarWinchPoints");
            if (socket.Index < 1 || socket.Index > Size(points, 128)) return anchors;
            var slot = Item(points, socket.Index - 1);
            var location = Live.Get(slot, "position");
            if (!Live.Alive(slot) || !Live.TryPosition(location, out var from)) return anchors;

            long now = bus.Current.NowMs;
            if (!refreshed.TryGetValue(socket.Truck, out var prev) ||
                prev.Socket != socket.Index || now - prev.At >= 100)
            {
                // Only refresh candidates. Never select a point or write winch input.
                // Zero new entries can still leave a usable list. Revalidate each item below.
                if (!Live.Invoke(winch, "UpdatePotentialAnchorPoints", out var result, slot, false,
                        Live.CameraForward(from, hand.World)))
                {
                    Warn("No matching candidate refresh method. Clip disabled.");
                    return anchors;
                }
                if (result is false or int and < 0)
                {
                    refreshed.Remove(socket.Truck);
                    return anchors;
                }
                refreshed[socket.Truck] = (socket.Index, now);
            }

            var source = Live.Get(winch, "WorldAnchorPoints");
            int count = Size(source, 4096);
            for (int i = 0; i < count; i++)
            {
                var candidate = Item(source, i);
                if (candidate == null || Flag(Live.Get(candidate, "IsRigidbody")) is not false ||
                    !Live.TryPosition(Live.Get(candidate, "Position"), out var world) ||
                    HookPoints.Distance(hand.World, world) > HookPoints.HandReach + HookPoints.MatchTolerance) continue;

                var collider = Live.Get(candidate, "Collider");
                if (!Live.Alive(collider)) continue;
                uint? identity = Live.StockAnchorId(candidate);
                if (identity == 0) continue;
                bool valid = Flag(Live.Call(winch, "IsAnchorInRange", candidate, location)) is true;
                bool clear = valid && Clear(hand.World, world, collider);
                anchors.Add(new HookAnchor(identity.HasValue ? TargetKind.Portable : TargetKind.Tree,
                    world, identity ?? 0, Clear: clear, InNativeRange: valid));
            }
        }
        catch (Exception e)
        {
            anchors.Clear();
            Warn($"Could not validate stock anchors ({e.GetType().Name}).");
        }
        return anchors;
    }

    private bool Clear(Vec hand, Vec target, object collider)
    {
        object?[] args = { Live.Vector(hand), Live.Vector(target), null };
        if (!Live.Invoke(physics, "Linecast", out var hit, args) || hit is not bool blocked)
        {
            Warn("No stock line-of-sight check. Clip disabled.");
            return false;
        }
        if (!blocked) return true;
        var struck = Live.Get(args[2], "collider");
        if (!Live.Alive(struck)) return false;
        return ReferenceEquals(struck, collider) ||
            (Live.Call(struck, "GetInstanceID") is int id && Live.Call(collider, "GetInstanceID") is int expected && id == expected);
    }

    internal void Hint(HookSocket? pickup) => Draw(() => renderer.Hint(pickup));
    public void Show(HookLine line) => Draw(() => renderer.Show(line));
    public void Hide(int player) => Draw(() => renderer.Hide(player));
    private void Draw(Action operation)
    {
        try { operation(); }
        catch (Exception e) { Warn($"Hook rendering unavailable ({e.GetType().Name})."); }
    }

    internal void Clear()
    {
        Draw(renderer.Clear);
        warnings.Clear();
        refreshed.Clear();
        sockets.Clear();
        anchors.Clear();
    }
}
