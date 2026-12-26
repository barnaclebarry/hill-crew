using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HarmonyLib;
using HillCrew.Host;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;
using TreeFilter = Il2Cpp.TerrainTreeManagerConfig.TreeProperties;
using Anchor = Il2Cpp.VehicleWinchSystem.AnchorPoint;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Prefixes observe arguments, postfixes observe results. No argument, return
// value, state, game object or physics field is changed by this recorder.
internal sealed class StockTrace : IDisposable
{
    private static StockTrace current;
    private readonly string run;
    private readonly StreamWriter writer;
    private readonly Dictionary<string, long> repeated = new();
    private readonly HashSet<string> faults = new();
    private readonly int thread = Environment.CurrentManagedThreadId;
    private int sequence, tick, owner;
    private uint truck;
    private bool surveying;
    public bool Complete { get; private set; } = true;
    internal int Placements { get; private set; }
    internal int Charges { get; private set; }
    internal uint PlacedItem { get; private set; }
    internal uint ChargedItem { get; private set; }
    internal int ChargedPlayer { get; private set; }
    internal Point PlacedAt { get; private set; }

    internal GroundTrial Ground { get; }

    internal StockTrace(string run, string path, HarmonyLib.Harmony harmony, bool invalidGround = false)
    {
        this.run = run;
        writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        current = this;
        var system = typeof(VehicleWinchSystem);
        var terrain = typeof(StateTerrainObjectPlacement);
        var anchor = typeof(StatePortableWinchAnchorPositioning);
        Watch(typeof(RadialMenu), "PerformWinchAction", nameof(WinchMenu), Type.EmptyTypes);
        Watch(system, "RequestWinchPointSelection", nameof(Request));
        Watch(system, "GatherPotentialAnchorPoints", nameof(Gather));
        Watch(system, "UpdatePotentialAnchorPoints", nameof(UpdateCandidates), after: true);
        Watch(system, "IsAnchorInRange", nameof(Range), after: true);
        Watch(typeof(TerrainTreeManager), "GetCloseTrees", nameof(Trees), new[]
        {
            typeof(Il2CppSystem.Collections.Generic.List<Anchor>).MakeByRefType(), typeof(Vector3),
            typeof(float), typeof(float), typeof(TreeFilter), typeof(float), typeof(Vector3)
        });
        Watch(system, "SelectCarWinchPoint", nameof(SelectSocket));
        Watch(system, "SelectWorldWinchPoint", nameof(SelectTarget));
        Watch(system, "AttachToAnchorPoint", nameof(Attach));
        Watch(system, "DetachOwnWinch", nameof(Detach));
        Watch(typeof(RadialMenu), "PerformToolsMenuAction", nameof(ToolsMenu), Type.EmptyTypes);
        Watch(typeof(ContextUIAvailableToolsPanel), "PerformOperation", nameof(Tool));
        Watch(terrain, "Open", nameof(Open));
        Watch(anchor, "CalculatePlacementValidity", nameof(Validate), after: true);
        Watch(terrain, "PlaceObjectIfValidPoint", nameof(Confirm));
        Watch(anchor, "PerformObjectPlacement", nameof(Place));
        Watch(typeof(CarInventory), "AskForItemConsumption", nameof(Consume), new[] { typeof(uint) });
        Watch(terrain, "Close", nameof(Close));
        if (invalidGround)
        {
            Ground = new GroundTrial(this);
            Watch(terrain, "IsPlacementHeightValid", nameof(Height), after: true);
            Watch(terrain, "IsPlacementDistanceValid", nameof(Distance), after: true);
            Watch(terrain, "HasObstacleClearance", nameof(Obstacles), after: true);
            Watch(anchor, "HasRockClearance", nameof(Rocks), after: true);
            Watch(anchor, "IsAnchorReachable", nameof(Reach), after: true);
        }

        void Watch(Type type, string name, string handler, Type[] signature = null, bool after = false)
        {
            try
            {
                var method = AccessTools.DeclaredMethod(type, name, signature);
                if (method == null) throw new MissingMethodException();
                var observer = new HarmonyMethod(typeof(StockTrace), handler);
                if (after) harmony.Patch(method, postfix: observer);
                else harmony.Patch(method, prefix: observer);
            }
            catch (Exception e)
            {
                Complete = false;
                Record("unavailable", new { method = name, error = e.GetBaseException().GetType().Name });
            }
        }
    }

    internal void Frame(NetworkRunner runner, FusionPlayer driver)
    {
        tick = runner.Tick.Raw;
        owner = driver.Object.InputAuthority.RawEncoded;
        truck = driver.Object.Id.Raw;
    }

    internal object Survey(FusionPlayer player, List<FieldSurvey.Tree> choices = null)
    {
        surveying = true;
        try { return Driver(player, choices); }
        finally { surveying = false; }
    }

    internal void Record(string action, object data = null)
    {
        writer.WriteLine(JsonSerializer.Serialize(new
        {
            run, pid = Environment.ProcessId, sequence = ++sequence, tick, owner, truck,
            atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), action, data
        }));
    }

    internal void Flush() => writer.Flush();

    private static void Observe(string method, Func<object> read, bool frequent = false)
    {
        var trace = current;
        if (trace == null || trace.surveying || trace.truck == 0 || Environment.CurrentManagedThreadId != trace.thread) return;
        try
        {
            // Range and validation can run many times per frame. Keep the first
            // call and representative repeats, never debounce actual actions.
            if (frequent)
            {
                long now = Environment.TickCount64;
                if (trace.repeated.TryGetValue(method, out var last) && now - last < 120) return;
                trace.repeated[method] = now;
            }
            trace.Record(method, read());
        }
        catch (Exception ex)
        {
            trace.Complete = false;
            try
            {
                if (trace.faults.Add(method))
                    trace.Record("observer fault", new { method, error = ex.GetBaseException().GetType().Name });
            }
            catch { } // A logging failure must never throw across a stock call.
        }
    }

    private static object Socket(VehicleWinchSystem system, Transform slot)
    {
        var points = system.CarWinchPoints;
        int index = 0;
        for (int i = 0; i < points.Length; ++i)
            if (points[i] == slot) { index = i + 1; break; }
        return new { index, at = At(slot.position), local = At(VehicleWinchSystem.ToLocal(system.carRigidbody, slot.position)) };
    }

    private static object Target(Anchor point) => new
    {
        end = At(point.Position), moving = point.IsRigidbody, collider = point.Collider != null,
        layer = point.Collider == null ? -1 : point.Collider.gameObject.layer
    };

    private static void WinchMenu() => Observe("PerformWinchAction", () => null);
    private static void Request(Vector3 __0) => Observe("RequestWinchPointSelection", () => At(__0));
    private static void Gather(VehicleWinchSystem __instance, Transform __0, bool __1, Vector3 __2) =>
        Observe("GatherPotentialAnchorPoints", () => new { socket = Socket(__instance, __0), filter = __1, forward = At(__2) }, true);
    private static void UpdateCandidates(VehicleWinchSystem __instance, Transform __0, bool __1, Vector3 __2, int __result) =>
        Observe("UpdatePotentialAnchorPoints", () => new { socket = Socket(__instance, __0), filter = __1,
            forward = At(__2), added = __result, count = __instance.WorldAnchorPoints.Count,
            nearPlacement = NearPlacement(__instance) }, true);

    private static List<object> NearPlacement(VehicleWinchSystem system)
    {
        if (current.Placements == 0) return null;
        var p = current.PlacedAt;
        var placed = new Vector3(p.x, p.y, p.z);
        var rows = new List<object>();
        var points = system.WorldAnchorPoints;
        for (int i = 0; i < points.Count && i < 512 && rows.Count < 8; ++i)
        {
            var point = points[i];
            if (point == null || Vector3.Distance(point.Position, placed) > 2f) continue;
            var body = point.Collider?.attachedRigidbody;
            rows.Add(new { target = Target(point), registered = Live.StockAnchorId(point),
                body = body == null ? null : new
                {
                    at = At(body.position), local = At(VehicleWinchSystem.ToLocal(body, point.Position)),
                    kinematic = body.isKinematic, linear = body.linearVelocity.magnitude, angular = body.angularVelocity.magnitude
                } });
        }
        return rows;
    }
    private static void Range(Anchor __0, Vector3 __1, bool __result) =>
        Observe("IsAnchorInRange", () => new { target = Target(__0), from = At(__1), accepted = __result }, true);
    // Disabled filters can have non-finite limits. Preserve them by name in
    // the trace without relaxing numeric checks for world points or loads.
    private static object Limit(float value) =>
        float.IsFinite(value) ? value : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    private static void Trees(Vector3 __1, float __2, float __3, TreeFilter __4, float __5, Vector3 __6) =>
        Observe("GetCloseTrees", () => new { from = At(__1), radius = Limit(__2), vertical = Limit(__3),
            filter = __4.ToString(), minDot = Limit(__5), forward = At(__6) }, true);
    private static void SelectSocket(VehicleWinchSystem __instance, Transform __0) =>
        Observe("SelectCarWinchPoint", () => Socket(__instance, __0));
    private static void SelectTarget(VehicleWinchSystem __instance, Anchor __0, Transform __1) =>
        Observe("SelectWorldWinchPoint", () => new { socket = Socket(__instance, __1), target = Target(__0) });
    private static void Attach(Anchor __0, Vector3 __1) =>
        Observe("AttachToAnchorPoint", () => new { target = Target(__0), local = At(__1) });
    private static void Detach(VehicleWinchSystem __instance) =>
        Observe("DetachOwnWinch", () => Cable(__instance));

    private static void ToolsMenu() => Observe("PerformToolsMenuAction", () => null);
    private static void Tool(ContextUIAvailableToolsPanel __instance, ContextUIAvailableToolsPanel.UsableItemsOperation __0, uint __1) =>
        Observe("PerformOperation", () => new { op = __0.ToString(), item = __1, player = __instance.currentPlayerRef.RawEncoded });
    private static object Cursor(StateTerrainObjectPlacement state) => new
    {
        item = state.consumableItemId, hit = state.HasCursorHit, inside = state.cursorWithinViewport,
        cursor = At(state.CursorWorldPosition), candidate = At(state.candidatePoint)
    };
    private static void Open(StateTerrainObjectPlacement __instance) =>
        Observe("OpenPlacement", () => new { item = __instance.consumableItemId });
    private static void Validate(StatePortableWinchAnchorPositioning __instance) =>
        Observe("CalculatePlacementValidity", () => Cursor(__instance), true);
    private static void Height(StateTerrainObjectPlacement __instance, Vector3 __0, bool __result) =>
        CheckGround(__instance, __0, __result, "IsPlacementHeightValid");
    private static void Distance(StateTerrainObjectPlacement __instance, Vector3 __0, bool __result) =>
        CheckGround(__instance, __0, __result, "IsPlacementDistanceValid");
    private static void Obstacles(StateTerrainObjectPlacement __instance, Vector3 __0, bool __result) =>
        CheckGround(__instance, __0, __result, "HasObstacleClearance");
    private static void Rocks(StatePortableWinchAnchorPositioning __instance, Vector3 __0, bool __result) =>
        CheckGround(__instance, __0, __result, "HasRockClearance");
    private static void Reach(StatePortableWinchAnchorPositioning __instance, Vector3 __0, bool __result) =>
        CheckGround(__instance, __0, __result, "IsAnchorReachable");
    private static void CheckGround(StateTerrainObjectPlacement state, Vector3 point, bool ok, string method) =>
        Observe(method, () =>
        {
            current.Ground.Check(state, point, method, ok);
            return new { ok, point = At(point) };
        });
    private static void Confirm(StateTerrainObjectPlacement __instance) =>
        Observe("PlaceObjectIfValidPoint", () =>
        {
            current.Ground?.Confirm(__instance);
            return Cursor(__instance);
        });
    private static void Place(StatePortableWinchAnchorPositioning __instance, Vector3 __0) =>
        Observe("PerformObjectPlacement", () =>
        {
            current.Placements++;
            current.PlacedItem = __instance.consumableItemId;
            current.PlacedAt = At(__0);
            return new { item = current.PlacedItem, position = current.PlacedAt };
        });
    private static void Consume(CarInventory __instance, uint __0) =>
        Observe("AskForItemConsumption", () =>
        {
            current.Charges++;
            current.ChargedItem = __0;
            current.ChargedPlayer = __instance.Object.InputAuthority.RawEncoded;
            return new { item = __0, player = current.ChargedPlayer };
        });
    private static void Close(StateTerrainObjectPlacement __instance) =>
        Observe("ClosePlacement", () => new { item = __instance.consumableItemId });

    public void Dispose()
    {
        if (current == this) current = null;
        Ground?.Dispose();
        writer.Dispose();
    }
}
