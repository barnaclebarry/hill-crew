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
    private readonly HashSet<Vec> stumps = new();
    private (Truck Truck, int Socket, long At) stumpSample;
    internal bool IsStump(Vec point) => stumps.Contains(point);
    private readonly Dictionary<Truck, (int Socket, long At)> refreshed = new();
    private readonly HashSet<string> warnings = new();
    private readonly HookRenderer renderer;

    public static bool Available => Live.TypeOf("Il2Cpp.VehicleWinchSystem") != null &&
        Live.TypeOf("UnityEngine.Vector3") != null && Live.TypeOf("UnityEngine.Physics") != null;

    internal NativeHookPort(ICrew bus, IEnumerable<TruckView> trucks, Func<int, Hand?> handNow)
    {
        this.bus = bus;
        renderer = new HookRenderer(bus);
        this.trucks = trucks;
        this.handNow = handNow;
    }

    private void Warn(string problem)
    {
        if (warnings.Add(problem)) bus.Report("Hooks", problem);
    }

    internal static int Size(object? source, int limit)
    {
        var n = source is ICollection c ? c.Count :
            Live.Get(source, "Count") ?? Live.Get(source, "Length");
        if (n is int count && count >= 0 && count <= limit) return count;
        if (n is long length && length >= 0 && length <= limit) return (int)length;
        return 0;
    }

    internal static object? Item(object? source, int index) => source is IList list
        ? list[index] : Live.Call(source, "get_Item", index) ?? Live.Call(source, "get_Item", (long)index);

    private object? SystemFor(Truck truck) => Live.VehicleWinch(bus.FindTruck(truck));
    internal bool Project(Target target, out Vec world) => VehicleTarget.TryProject(SystemFor, target, out world);

    // Fusion's projected flags may expose a Value property or an implicit conversion.
    internal static bool? Flag(object? value)
    {
        if (value == null) return null;
        if (value is bool flag) return flag;
        if (Live.Get(value, "Value") is bool member) return member;
        return Live.Call(value.GetType(), "op_Implicit", value) as bool?;
    }

    // Never rebuild the driver's active stock menu or interrupt its selection.
    internal static bool SelectionIdle(object winch)
    {
        var state = Live.Get(winch, "ManualPointSelectionState");
        return (state == null || state.ToString() == "None") &&
            Flag(Live.Get(winch, "WinchPointsDisabled")) is not true &&
            Live.Get(winch, "awaitingWinchAttachment") is not true;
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
                busy |= !SelectionIdle(winch);
                float range = Live.FreeWinchRange(winch!);
                if (range <= 0) { Warn("Missing stock winch range. Pickup disabled for this vehicle."); continue; }
                var points = Live.Get(winch, "CarWinchPoints");
                int count = Size(points, 128);
                for (int i = 0; i < count; i++)
                {
                    var slot = Item(points, i);
                    if (Live.Alive(slot) && Live.TryPosition(Live.Get(slot, "position"), out var world))
                        sockets.Add(new HookSocket(view.Truck, i + 1, world, range, CanTake: !busy) { CanSelect = !busy });
                }
            }
            catch (Exception e) { Warn($"Could not read winch sockets ({e.GetType().Name})."); }
        }
        return sockets;
    }

    public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) =>
        Scan(player, socket, manual: false, force: false);

    internal IReadOnlyList<HookAnchor> Scan(int player, HookSocket socket, bool manual, bool force)
    {
        anchors.Clear();
        if (!socket.CanSelect || handNow(player) is not Hand hand) return anchors;
        try
        {
            var winch = SystemFor(socket.Truck);
            if (winch == null || !SelectionIdle(winch)) return anchors;
            var points = Live.Get(winch, "CarWinchPoints");
            if (socket.Index < 1 || socket.Index > Size(points, 128)) return anchors;
            var slot = Item(points, socket.Index - 1);
            var location = Live.Get(slot, "position");
            if (!Live.Alive(slot) || !Live.TryPosition(location, out var from)) return anchors;

            long now = bus.Current.NowMs;
            if (force || !refreshed.TryGetValue(socket.Truck, out var prev) ||
                prev.Socket != socket.Index || now - prev.At >= 100)
            {
                // Only refresh candidates. Never select a point or write winch input.
                // Zero new entries can still leave a usable list. Revalidate each item below.
                var aim = Live.CameraForward(from, hand.World);
                if (!Live.Invoke(winch, "UpdatePotentialAnchorPoints", out var result, slot, false, aim))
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

            if (player == bus.Current.Me && (stumpSample.Truck != socket.Truck ||
                stumpSample.Socket != socket.Index || now - stumpSample.At >= 500))
            {
                stumps.Clear();
                foreach (var stump in Terrain(winch, location, "Stump")) stumps.Add(stump.World);
                stumpSample = (socket.Truck, socket.Index, now);
            }

            foreach (var point in Candidates(winch, location))
            {
                if (!manual && HookPoints.Distance(hand.World, point.World) > HookPoints.HandReach + HookPoints.MatchTolerance) continue;
                var collider = Live.Get(point.Native, "Collider");
                var vehicle = collider != null && Flag(Live.Get(point.Native, "IsRigidbody")) is true
                    ? VehicleTarget.Inspect(collider, point.World, socket.Truck, SystemFor, trucks) : null;
                if (InspectCandidate(winch, point, location, manual ? null : hand, vehicle, Live.StockAnchorId, Warn) is HookAnchor anchor)
                    anchors.Add(anchor);
            }
        }
        catch (Exception e)
        {
            anchors.Clear();
            Warn($"Could not validate stock anchors ({e.GetType().Name}).");
        }
        return anchors;
    }

    // Local to one scan. Never retain an IL2CPP candidate across frames or send it.
    internal readonly record struct Point(object Native, Vec World, bool TerrainTree);

    internal static IEnumerable<Point> Candidates(object winch, object origin)
    {
        object source = Live.Get(winch, "WorldAnchorPoints");
        int count = Size(source, 4096);
        for (int i = 0; i < count; i++)
        {
            var item = Item(source, i);
            if (item != null && Live.Alive(Live.Get(item, "Collider")) &&
                Live.TryPosition(Live.Get(item, "Position"), out var world))
                yield return new(item, world, false);
        }

        foreach (var point in Terrain(winch, origin, "Winchable")) yield return point;
    }

    private static IEnumerable<Point> Terrain(object winch, object origin, string property)
    {
        object source = Live.Get(winch, "WorldAnchorPoints");
        // On Emerald Lake the stock menu cache can be empty. Terrain trees are
        // colliderless AnchorPoints returned by the game's Winchable query. Use
        // a separate native list, leaving the driver's selection cache intact.
        var trees = Live.Get(Live.TypeOf("Il2Cpp.TerrainTreeManager"), "Instance");
        var filter = Live.TypeOf("Il2Cpp.TerrainTreeManagerConfig+TreeProperties");
        if (!Live.Alive(trees) || source == null || filter == null || !filter.IsEnum ||
            !Enum.TryParse(filter, property, out var winchable) ||
            Live.Get(winch, "MaxWinchRange") is not float radius || !float.IsFinite(radius) || radius <= 0 ||
            Live.Get(winch, "verticalTolerance") is not float vertical || !float.IsFinite(vertical)) yield break;
        // Stock manual selection passes an unbounded dot product and zero
        // direction here. The walker and driver can face different directions.
        object?[] args = { Activator.CreateInstance(source.GetType()), origin, radius, vertical,
            winchable, float.NegativeInfinity, Live.Vector(default) };
        if (!Live.Invoke(trees, "GetCloseTrees", out _, args)) yield break;
        int count = Size(args[0], 4096);
        for (int i = 0; i < count; i++)
        {
            var item = Item(args[0], i);
            if (item != null && Live.Get(item, "Collider") == null &&
                Live.TryPosition(Live.Get(item, "Position"), out var world))
                yield return new(item, world, true);
        }
    }

    // The driver's commit runs the same stock eligibility and hand checks as the
    // preview, on a freshly resolved candidate. A packet never supplies a collider.
    internal static HookAnchor? Inspect(object winch, Point point, object origin, Hand? hand,
        Func<object, uint?>? portableIdentity, Action<string>? warn = null) =>
        InspectCandidate(winch, point, origin, hand, null, portableIdentity, warn);

    internal static HookAnchor? InspectCandidate(object winch, Point point, object origin, Hand? hand,
        HookAnchor? vehicle, Func<object, uint?>? portableIdentity, Action<string>? warn = null)
    {
        var (candidate, world, terrainTree) = point;
        if (Flag(Live.Get(candidate, "IsRigidbody")) is not bool rigidbody) return null;
        var collider = Live.Get(candidate, "Collider");
        if (!terrainTree && !Live.Alive(collider)) return null;
        if (!rigidbody && (vehicle.HasValue || Live.Alive(Live.Get(collider, "attachedRigidbody")))) return null;
        uint? identity = terrainTree || vehicle.HasValue ? null : portableIdentity?.Invoke(candidate);
        if (identity == 0) return null;
        // The game marks a placed portable as a rigidbody even when its base
        // is stationary. Only a live body whose collider belongs to the exact
        // registered anchor may pass. Loose bodies cannot become trees.
        if (rigidbody && ((!identity.HasValue && !vehicle.HasValue) ||
            !Live.Alive(Live.Get(collider, "attachedRigidbody"))))
            return null;
        bool valid = Flag(Live.Call(winch, "IsAnchorInRange", candidate, origin)) is true;
        bool clear = valid && Live.TryPosition(origin, out var from) && Clear(from, world, collider, warn) &&
            (!hand.HasValue || Clear(hand.Value.World, world, collider, warn));
        if (vehicle is HookAnchor socket) return socket with { Clear = clear, InNativeRange = valid };
        var kind = identity.HasValue ? TargetKind.Portable : terrainTree ? TargetKind.Tree : TargetKind.World;
        return new HookAnchor(kind, world, identity ?? 0, Clear: clear, InNativeRange: valid);
    }

    private static bool Clear(Vec from, Vec target, object? collider, Action<string>? warn)
    {
        object?[] args = { Live.Vector(from), Live.Vector(target), null };
        var physics = Live.TypeOf("UnityEngine.Physics");
        if (!Live.Invoke(physics, "Linecast", out var hit, args) || hit is not bool blocked)
        {
            warn?.Invoke("No stock line-of-sight check. Clip disabled.");
            return false;
        }
        if (!blocked) return true;
        var struck = Live.Get(args[2], "collider");
        if (collider == null || !Live.Alive(struck)) return false;
        return ReferenceEquals(struck, collider) ||
            (Live.Call(struck, "GetInstanceID") is int id && Live.Call(collider, "GetInstanceID") is int expected && id == expected);
    }

    internal void Hint(Vec? world) => Draw(() => renderer.Hint(world));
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
        stumps.Clear();
        stumpSample = default;
    }
}
