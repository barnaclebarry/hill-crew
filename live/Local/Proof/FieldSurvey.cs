using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;
using TreeFilter = Il2Cpp.TerrainTreeManagerConfig.TreeProperties;
using Anchor = Il2Cpp.VehicleWinchSystem.AnchorPoint;

namespace HillCrew.Local;

// Development-only stock observations. Never refresh the vehicle's candidate cache,
// select a point, consume an item or submit input here. Keep Unity objects on this thread.
internal static class FieldSurvey
{
    internal readonly record struct Tree(int Socket, Vector3 End, float Distance, bool Clear);
    internal readonly record struct Point(float x, float y, float z);
    internal static Point At(Vector3 p) => new(p.x, p.y, p.z);
    internal static Point At(Vector3Compressed p) => new(p.X, p.Y, p.Z);

    internal static object Cable(VehicleWinchSystem winch)
    {
        if (winch == null) return null;
        object mount = null;
        if (winch.WinchIsAttached && !winch.IsStaticAnchor)
        {
            var network = winch.WinchedMovableObjectRigidbody;
            var obj = network?.Object;
            var body = network?.Rigidbody;
            var stored = At(winch.WinchAnchorPoint);
            if (obj != null && obj.IsValid && body != null)
            {
                var world = VehicleWinchSystem.ToWorld(body, new Vector3(stored.x, stored.y, stored.z));
                mount = new
                {
                    id = obj.Id.Raw, position = At(obj.transform.position), center = At(body.position), world = At(world),
                    kinematic = body.isKinematic, linear = body.linearVelocity.magnitude, angular = body.angularVelocity.magnitude
                };
            }
        }
        return new
        {
            attached = winch.WinchIsAttached, state = winch.WinchState.ToString(),
            fixedPoint = winch.IsStaticAnchor, socketLocal = At(winch.WinchAttachPointInCar),
            end = At(winch.WinchAnchorPoint), length = winch.RopeLength, tension = winch.Tension,
            normalized = winch.NormalizedTension, taut = (bool)winch.IsTaut, stalled = (bool)winch.IsStalled,
            slipping = (bool)winch.IsSlipping, motion = winch.WinchMovingState.ToString(), mount
        };
    }

    // Resolve by the stock UI operation, never by an assumed ID or English display name.
    // If the panel is not yet loaded the item count is unknown, even with an empty inventory.
    internal static uint? AnchorItem()
    {
        uint? id = null;
        foreach (var panel in Resources.FindObjectsOfTypeAll<ContextUIAvailableToolsPanel>())
        {
            var bindings = panel?.usableItemOperations;
            if (bindings == null) continue;
            for (int i = 0; i < bindings.Count; ++i)
            {
                var binding = bindings[i];
                if (binding == null || binding.Operation != ContextUIAvailableToolsPanel.UsableItemsOperation.OpenPortableWinchAnchorUI ||
                    binding.ScriptableObject == null) continue;
                uint found = binding.ScriptableObject.ItemId;
                if (found == 0 || id.HasValue && found != id.Value) return null;
                id = found;
            }
        }
        return id;
    }

    internal readonly record struct StockInventory(uint? anchorItem, int? available, int? equipped, object[] items);
    internal readonly record struct StockPlacement(uint id, Point? position = null);

    internal static object AnchorCounts(FusionPlayer player, uint? id)
    {
        var inventory = player.CarInventory;
        if (inventory == null || !id.HasValue) return null;
        var available = inventory.GetAvailableItems();
        var equipped = inventory.GetEquippedItems();
        if (available == null || equipped == null) return null;
        return new { item = id.Value, available = available.CountOf(id.Value), equipped = equipped.CountOf(id.Value) };
    }

    internal static StockInventory? Inventory(FusionPlayer player)
    {
        var inventory = player.CarInventory;
        if (inventory == null) return null;
        var available = inventory.GetAvailableItems();
        var equipped = inventory.GetEquippedItems();
        if (available == null || equipped == null) return null;
        var types = new SortedSet<uint>();
        for (int i = 0; i < available.Count; ++i) if (available[i] != 0) types.Add(available[i]);
        for (int i = 0; i < equipped.Count; ++i) if (equipped[i] != 0) types.Add(equipped[i]);
        var anchor = AnchorItem();
        var items = types.Select(id => new
        {
            id, available = available.CountOf(id), equipped = equipped.CountOf(id),
            asset = PlayerInventoryManager.ItemNameLookup(id, out var name) ? FieldProof.Asset(name) : ""
        }).ToArray();
        return new(anchor, anchor.HasValue ? available.CountOf(anchor.Value) : null,
            anchor.HasValue ? equipped.CountOf(anchor.Value) : null, items);
    }

    private static int CountOf(this Il2CppSystem.Collections.Generic.List<uint> list, uint id)
    {
        int count = 0;
        for (int i = 0; i < list.Count; ++i) if (list[i] == id) count++;
        return count;
    }

    internal static StockPlacement? Portable(PlayerRef owner)
    {
        var map = MapNetworkManager.Instance;
        if (map == null) return null;
        if (!map.PlayerRefToPortableWinchAnchorNetworkObject.TryGet(owner, out var obj))
            return new(0u);
        if (obj == null || !obj.IsValid || obj.Id.Raw == 0) return null;
        return new(obj.Id.Raw, At(obj.transform.position));
    }

    private static object Ground(Vector3 near)
    {
        if (!Physics.Raycast(near + Vector3.up * 4, Vector3.down, out var hit, 10,
                Layers.TerrainLayerMask, QueryTriggerInteraction.Ignore)) return null;
        return new { point = At(hit.point), normal = At(hit.normal), layer = hit.collider.gameObject.layer };
    }

    // Passive scene diagnostics. A Unity terrain can include a tree trunk
    // and the ground in the same collider. Never infer eligibility from layer.
    private static object TreeContact(RaycastHit hit, Vector3 end, Vector3 from)
    {
        if (hit.collider == null) return null;
        var terrainCollider = Live.Component(hit.collider, Live.TypeOf("UnityEngine.TerrainCollider"));
        var terrain = Live.Component(hit.collider, Live.TypeOf("UnityEngine.Terrain"));
        bool back = Physics.Linecast(end, from, out var reverse);
        var ground = Live.Call(terrain, "SampleHeight", hit.point);
        var anchor = Live.Call(terrain, "SampleHeight", end);
        float y = hit.collider.transform.position.y;
        return new
        {
            point = At(hit.point), normal = At(hit.normal), isTerrain = Live.Same(terrainCollider, hit.collider),
            floorAtHit = ground is float h ? y + h : (float?)null,
            floorAtEnd = anchor is float a ? y + a : (float?)null,
            reverse = back, reversePoint = back ? At(reverse.point) : (Point?)null,
            reverseLayer = back && reverse.collider != null ? reverse.collider.gameObject.layer : -1
        };
    }

    private static object Socket(VehicleWinchSystem winch, Transform socket, int index, Vector3 forward, List<Tree> choices)
    {
        var from = socket.position;
        var trees = TerrainTreeManager.Instance;
        var points = new Il2CppSystem.Collections.Generic.List<Anchor>();
        var trunks = new Il2CppSystem.Collections.Generic.List<Anchor>();
        var standing = new HashSet<Vector3>();
        if (trees != null)
        {
            // Include behind-camera candidates in this independent survey. Manual
            // selection has its own camera filter and is observed separately.
            trees.GetCloseTrees(ref points, from, winch.MaxWinchRange, winch.verticalTolerance,
                TreeFilter.Winchable, -1f, forward);
            trees.GetCloseTrees(ref trunks, from, winch.MaxWinchRange, winch.verticalTolerance,
                TreeFilter.Tree, -1f, forward);
            for (int t = 0; t < trunks.Count; t++)
                if (trunks[t] != null) standing.Add(trunks[t].Position);
        }
        var targets = new List<(bool eligible, float distance, object data)>();
        for (int i = 0; i < points.Count; ++i)
        {
            var point = points[i];
            if (point == null) continue;
            var end = point.Position;
            var collider = point.Collider;
            bool inRange = winch.IsAnchorInRange(point, from);
            bool clear = !Physics.Linecast(from, end, out var hit) || (collider != null && hit.collider == collider);
            float distance = Vector3.Distance(from, end);
            if (inRange && !point.IsRigidbody) choices?.Add(new(index, end, distance, clear));
            var approach = Vector3.MoveTowards(end, from, .9f);
            targets.Add((inRange && clear && !point.IsRigidbody, distance, new
            {
                end = At(end), distance, inRange, clear, standing = standing.Contains(end), moving = point.IsRigidbody,
                hasCollider = collider != null, layer = collider == null ? -1 : collider.gameObject.layer,
                blockedBy = clear || hit.collider == null ? -1 : hit.collider.gameObject.layer,
                hitGap = clear ? -1 : Vector3.Distance(hit.point, end),
                surface = clear || hit.collider == null ? null : hit.collider.GetType().Name,
                contact = clear ? null : TreeContact(hit, end, from),
                ground = Ground(approach)
            }));
        }
        return new
        {
            index, position = At(from), local = At(VehicleWinchSystem.ToLocal(winch.carRigidbody, from)),
            count = targets.Count, eligible = targets.Count(t => t.eligible),
            trees = targets.OrderByDescending(t => t.eligible).ThenBy(t => t.distance).Take(8).Select(t => t.data).ToArray()
        };
    }

    internal static object Driver(FusionPlayer player, List<Tree> choices = null)
    {
        if (player?.Object?.HasInputAuthority != true || !player.Object.IsValid) return null;
        var winch = Live.VehicleWinch(player.vehicleBase) as VehicleWinchSystem;
        if (winch == null || winch.carRigidbody == null || (winch.fusionPlayer != null && !Live.Same(winch.fusionPlayer, player)))
            return null;
        var body = winch.carRigidbody;
        var camera = Camera.main;
        var forward = camera == null ? body.transform.forward : camera.transform.forward;
        var trees = TerrainTreeManager.Instance;
        var nearby = new Il2CppSystem.Collections.Generic.List<CustomTreeInstance>();
        if (trees != null) trees.GetCloseTrees(ref nearby, body.position, 80, TreeFilter.Winchable);
        var positions = new List<Vector3>();
        for (int i = 0; i < nearby.Count; i++) positions.Add(nearby[i].WorldPosition);
        var sockets = new List<object>();
        var slots = winch.CarWinchPoints;
        if (slots != null && slots.Length <= 128)
            for (int i = 0; i < slots.Length; ++i)
                if (slots[i] != null) sockets.Add(Socket(winch, slots[i], i + 1, forward, choices));
        return new
        {
            owner = player.Object.InputAuthority.RawEncoded, truck = player.Object.Id.Raw,
            position = At(body.position), facing = At(body.transform.forward), camera = At(forward),
            terrain = Ground(body.position), treeLayer = Layers.TREE_INT, treesLoaded = trees != null,
            nearest = positions.OrderBy(p => Vector3.Distance(p, body.position)).Take(6).Select(At).ToArray(),
            inventory = Inventory(player), portable = Portable(player.Object.InputAuthority),
            disabled = (bool)winch.WinchPointsDisabled, range = winch.MaxWinchRange, maxLength = winch.MaxRopeLength,
            verticalTolerance = winch.verticalTolerance, minDot = winch.minObjectsDotProduct,
            stockCache = winch.WorldAnchorPoints?.Count, cable = Cable(winch), sockets
        };
    }
}
