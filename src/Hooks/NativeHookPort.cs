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
    private readonly List<Vec> locations = new();
    private readonly HashSet<Vec> stumps = new();
    private readonly HashSet<Vec> upright = new();
    private (Truck Truck, int Socket, long At) treeSample;
    internal bool IsStump(Vec point) => stumps.Contains(point);
    private readonly Dictionary<Truck, (int Socket, long At)> refreshed = new();
    internal void Invalidate()
    {
        // A change on one drum can release an anchor for every other drum.
        // Leave the game's current selection and native lists untouched.
        refreshed.Clear();
        treeSample = default;
        upright.Clear();
        stumps.Clear();
    }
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

    private static bool? Attached(object winch) =>
        Flag(Live.Get(winch, "WinchIsAttached") ?? Live.Call(winch, "WinchIsAttached"));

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
                if (Attached(winch) is not bool busy) { Warn("Cannot confirm a free winch."); continue; }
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
        locations.Clear();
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
                prev.Socket != socket.Index || now < prev.At || now - prev.At >= 100)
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

            bool local = player == bus.Current.Me;
            if (local && (force || treeSample.Truck != socket.Truck ||
                treeSample.Socket != socket.Index || now < treeSample.At || now - treeSample.At >= 100))
            {
                ReadTreeKinds(winch, location, upright, stumps);
                treeSample = (socket.Truck, socket.Index, now);
            }

            foreach (var point in Candidates(winch, location, local ? upright : null))
            {
                // Even a body we cannot attach to makes an overlapping
                // endpoint ambiguous to the owner's native confirmation.
                locations.Add(point.World);
                if (!manual && HookPoints.Distance(hand.World, point.World) > HookPoints.HandReach + HookPoints.MatchTolerance) continue;
                var collider = Live.Get(point.Native, "Collider");
                var vehicle = collider != null && Flag(Live.Get(point.Native, "IsRigidbody")) is true
                    ? VehicleTarget.Inspect(collider, point.World, socket.Truck, SystemFor, trucks) : null;
                if (InspectCandidate(winch, point, location, manual ? null : hand, vehicle, Live.StockAnchorId, Warn) is HookAnchor anchor)
                    anchors.Add(anchor);
            }
            anchors.RemoveAll(anchor => !UniqueLocation(locations, anchor.World));
        }
        catch (Exception e)
        {
            anchors.Clear();
            Warn($"Could not validate stock anchors ({e.GetType().Name}).");
        }
        return anchors;
    }

    internal static bool UniqueLocation(List<Vec> locations, Vec end)
    {
        int near = 0;
        foreach (var point in locations)
            if (HookPoints.Distance(point, end) <= HookPoints.MatchTolerance && ++near > 1) return false;
        return near == 1;
    }

    // Local to one scan. Never retain an IL2CPP candidate across frames or send it.
    internal readonly record struct Point(object Native, Vec World, bool TerrainTree)
    {
        public bool Upright { get; init; } = false;
    }

    private static void ReadTreeKinds(object winch, object origin, HashSet<Vec> trunks, HashSet<Vec>? cut)
    {
        trunks.Clear();
        cut?.Clear();
        foreach (var tree in Terrain(winch, origin, "Tree")) trunks.Add(tree.World);
        foreach (var stump in Terrain(winch, origin, "Stump"))
        {
            cut?.Add(stump.World);
            trunks.Remove(stump.World);
        }
    }

    internal static IEnumerable<Point> Candidates(object winch, object origin) => Candidates(winch, origin, null);

    private static IEnumerable<Point> Candidates(object winch, object origin, HashSet<Vec>? trunks)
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

        foreach (var point in Terrain(winch, origin, "Winchable"))
        {
            // The truck owner resolves the classification afresh at dispatch.
            // A Tree result can never add a target outside the Winchable list.
            if (trunks == null) ReadTreeKinds(winch, origin, trunks = new(), null);
            yield return point with { Upright = trunks.Contains(point.World) };
        }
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
        bool upright = terrainTree && point.Upright;
        bool clear = valid && Live.TryPosition(origin, out var from) && Clear(from, world, collider, upright, vehicle.HasValue, warn) &&
            (!hand.HasValue || Clear(hand.Value.World, world, collider, upright, vehicle.HasValue, warn));
        if (vehicle is HookAnchor socket) return socket with { Clear = clear, InNativeRange = valid };
        var kind = identity.HasValue ? TargetKind.Portable : terrainTree ? TargetKind.Tree : TargetKind.World;
        return new HookAnchor(kind, world, identity ?? 0, Clear: clear, InNativeRange: valid);
    }

    private static bool Clear(Vec from, Vec target, object? collider, bool upright, bool vehicle, Action<string>? warn)
    {
        object?[] args = { Live.Vector(from), Live.Vector(target), null };
        var physics = Live.TypeOf("UnityEngine.Physics");
        if (!Live.Invoke(physics, "Linecast", out var hit, args) || hit is not bool blocked)
        {
            warn?.Invoke("No stock line-of-sight check. Clip disabled.");
            return false;
        }
        if (!blocked) return true;
        if (collider == null) return upright && args[2] != null && TreeSurface(target, args[2]!);
        var struck = Live.Get(args[2], "collider");
        if (!Live.Alive(struck)) return false;
        bool HitSocket(object hit) => Live.Same(hit, collider) ||
            Live.Call(hit, "GetInstanceID") is int id && Live.Call(collider, "GetInstanceID") is int expected && id == expected;
        if (HitSocket(struck)) return true;
        // A remote truck can have a foliage sensor across an exposed
        // socket after a rollover. Recast the same segment against solids.
        // Keep the exact trigger when the first hit is the chosen socket.
        if (vehicle && Live.Get(struck, "isTrigger") is true)
        {
            var query = Live.TypeOf("UnityEngine.QueryTriggerInteraction");
            if (query == null || !Enum.IsDefined(query, "Ignore")) return false;
            args = new object?[] { args[0], args[1], null, ~(1 << 2), Enum.Parse(query, "Ignore") };
            if (!Live.Invoke(physics, "Linecast", out var next, args) || next is not bool solid) return false;
            if (!solid) return true;
            struck = Live.Get(args[2], "collider");
            if (!Live.Alive(struck) || Live.Get(struck, "isTrigger") is true) return false;
            if (HitSocket(struck)) return true;
        }
        // The socket trigger and exposed bumper can be separate colliders on
        // the verified destination. Compare in three dimensions so the same
        // near-face test works on the roof or either side. A far-side strike
        // on that very same truck must still block the rope.
        if (!vehicle || !Live.TryPosition(Live.Get(args[2], "point"), out var contact) ||
            !(HookPoints.Distance(contact, target) <= HookPoints.MatchTolerance)) return false;
        var body = Live.Get(collider, "attachedRigidbody");
        return Live.Alive(body) && Live.Same(body, Live.Get(struck, "attachedRigidbody"));
    }

    // Terrain trees have no Collider on AnchorPoint. In the stock starter
    // area every clear-looking upright trunk hit the terrain's shared collider
    // 14–29 cm before the hook centre. A nearby hit alone does not identify a
    // tree. Require a surface facing out from this trunk above the ground,
    // then check the small remaining segment in reverse for other obstacles.
    // UI may use this only on an already validated native terrain tree.
    public static bool TreeSurface(Vec target, object hit)
    {
        var struck = Live.Get(hit, "collider");
        if (!Live.Alive(struck) || Live.Alive(Live.Get(struck, "attachedRigidbody")) ||
            !Live.TryPosition(Live.Get(hit, "point"), out var point) ||
            !Live.TryPosition(Live.Get(hit, "normal"), out var normal)) return false;
        float x = point.X - target.X, z = point.Z - target.Z;
        float radius = MathF.Sqrt(x*x + z*z);
        if (!(radius > 0 && radius <= .35f) || MathF.Abs(point.Y - target.Y) > .75f ||
            MathF.Abs(normal.Y) > .05f || x*normal.X + z*normal.Z < radius*.995f) return false;
        var collider = Live.Component(struck, Live.TypeOf("UnityEngine.TerrainCollider"));
        if (!Live.Alive(collider) || !Live.Same(collider, struck)) return false;
        var terrain = Live.Component(struck, Live.TypeOf("UnityEngine.Terrain"));
        if (!Live.Alive(terrain) || !Live.TryPosition(Live.Get(Live.Get(struck, "transform"), "position"), out var origin) ||
            Live.Call(terrain, "SampleHeight", Live.Get(hit, "point")) is not float height ||
            !(point.Y - (origin.Y + height) > .3f)) return false;

        object?[] back = { Live.Vector(target), Live.Get(hit, "point"), null };
        return Live.Invoke(Live.TypeOf("UnityEngine.Physics"), "Linecast", out var blocked, back) && blocked is false;
    }

    internal void Hint(Vec? world) => Draw(() => renderer.Hint(world));
    public void Show(HookLine line) => Draw(() =>
    {
        // A remote driver's stock cable can appear before the crew readback.
        // Check even retained aim previews at draw time. Only the presentation
        // changes here so a reverted prediction can restore the loose end.
        var winch = SystemFor(line.Socket.Truck);
        if (winch != null && Attached(winch) is true) renderer.Hide(line.Hand.Player);
        else renderer.Show(line);
    });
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
        Invalidate();
        sockets.Clear();
        anchors.Clear();
        locations.Clear();
    }
}
