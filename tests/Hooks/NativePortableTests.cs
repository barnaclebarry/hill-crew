#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFunCore.Managers;
using UnityEngine;

internal static partial class Program
{
    // Small doubles for the late-bound adapter only. The native game still
    // needs a separate reference trace for actual costs, placement and range.
    private static void NativePlacement()
    {
        using var crew = new CrewBus(new Frame(1, 2, false, 0, .016f));
        var port = NativePortablePort.TryCreate(crew) ?? throw new Exception("Missing portable binding");
        var states = GameStateManager.Instance;
        var owner = new ToolNetworkObject(T2.NetworkId);
        var player = new ToolPlayer(owner);
        var vehicle = new { CachedFusionPlayer = player };
        var menu = new RadialMenu(player);
        crew.Track(T2, vehicle);
        Resources.Menus = new[] { menu };
        Check(!port.OpenTools(T1), "stale home rejected before tools");
        owner.HasInputAuthority = false;
        Check(!port.OpenTools(T2), "no menu on a nonlocal actor");
        owner.HasInputAuthority = true;
        states.Top = new object();
        Check(!port.OpenTools(T2), "unrelated menu stays open");
        states.Top = new StateGame();
        menu.tutorialRestrictsMenuToWinch = true;
        Check(!port.OpenTools(T2), "tutorial restrictions preserved");
        menu.tutorialRestrictsMenuToWinch = false;
        Resources.Menus = new[] { menu, new RadialMenu(player) };
        Check(!port.OpenTools(T2) && menu.Opens == 0, "ambiguous radial menu rejected");
        Resources.Menus = new[] { new RadialMenu(new ToolPlayer(new ToolNetworkObject(999))), menu };
        Check(port.OpenTools(T2) && menu.Opens == 1 && port.Observe(T2).Screen == PortableScreen.Tools,
            "invoke the local radial action once");
        Check(!port.OpenTools(T2) && menu.Opens == 1, "active tools screen cannot be stacked");
        var state = new StatePortableWinchAnchorPositioning(player);
        states.Top = state;
        Check(port.Observe(T2) == new PortableView(PortableScreen.Anchor, 17),
            "preview without a hit carries no ground claim");
        state.HasCursorHit = true;
        Check(port.Observe(T2) == new PortableView(PortableScreen.Anchor, 17, new Vec(1, 2, 3)),
            "stock placement exposes its own cursor");
        state.CursorWorldPosition = new Vector3(float.NaN, 2, 3);
        Check(port.Observe(T2).Cursor == null, "nonfinite preview rejected");
        owner.HasInputAuthority = false;
        Check(port.Observe(T2).ItemId == null && !port.ReadStock(T2, 17, out _),
            "stock from a different authority is not attributed to the walker");
        owner.HasInputAuthority = true;
        var registry = MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject;
        Check(port.ReadStock(T2, 17, out var before) && before == new PortableStock(2, 2, 1, 0, default),
            "native slot counts use the actual consumable ID");
        registry.Point = new ToolNetworkObject(86);
        Check(!port.ReadStock(T2, 17, out _), "cross-session anchor rejected");
        registry.Point.Runner = owner.Runner;
        Check(port.ReadStock(T2, 17, out var after) && after.AnchorId == 86 &&
            after.AnchorWorld == new Vec(4, 5, 6), "read the owner's registered network object");
        registry.Point.IsValid = false;
        Check(!port.ReadStock(T2, 17, out _), "despawned object is not a confirmed absence");
        Check(menu.Opens == 1 && player.Available.Count == 2, "readback never repeats a call or spends a slot");
        Resources.Menus = Array.Empty<RadialMenu>();
        registry.Point = null;
        states.Top = new StateGame();
    }
}

namespace UnityEngine
{
    public static class Resources
    {
        internal static RadialMenu[] Menus = Array.Empty<RadialMenu>();
        public static object[] FindObjectsOfTypeAll(Type type) =>
            type == typeof(RadialMenu) ? Menus : Array.Empty<object>();
    }
}

namespace Il2CppFunCore.Managers
{
    public sealed class GameStateManager
    {
        public static bool Initialised() => true;
        public static GameStateManager Instance { get; } = new();
        internal object Top = new StateGame();
        public object PeekState() => Top;
    }
}

namespace Il2Cpp
{
    public sealed class StateGame { }
    public sealed class StateSelectTool { }
    public class StateTerrainObjectPlacement
    {
        public bool HasCursorHit { get; set; }
        public Vector3 CursorWorldPosition { get; set; } = new(1, 2, 3);
        public uint consumableItemId => 17;
    }

    public sealed class StatePortableWinchAnchorPositioning : StateTerrainObjectPlacement
    {
        public ToolPlayer VehicleWinchSystem { get; }
        public StatePortableWinchAnchorPositioning(ToolPlayer player) => VehicleWinchSystem = player;
    }

    public sealed class RadialMenu
    {
        public int Opens { get; private set; }
        public bool isActiveAndEnabled => true;
        public bool isOpen => false;
        public bool tutorialRestrictsMenuToWinch { get; set; }
        public object toolsMenuItem { get; } = new();
        public ToolPlayer localPlayerVehicleInput { get; }
        public RadialMenu(ToolPlayer player) => localPlayerVehicleInput = player;
        public void PerformToolsMenuAction()
        {
            ++Opens;
            GameStateManager.Instance.Top = new StateSelectTool();
        }
    }

    public sealed class ToolNetworkObject
    {
        public object Id { get; }
        public ToolNetworkObject(uint id) => Id = new { Raw = id };
        public object Runner { get; set; } = new { IsRunning = true, IsResimulation = false };
        public bool HasInputAuthority { get; set; } = true;
        public bool IsValid { get; set; } = true;
        public object InputAuthority { get; } = new { RawEncoded = 2 };
        public object transform { get; } = new { position = new Vector3(4, 5, 6) };
    }

    public sealed class ToolPlayer
    {
        public ToolNetworkObject Object { get; }
        public ToolPlayer(ToolNetworkObject owner) => Object = owner;
        public ToolPlayer CarInventory => this;
        public List<uint> Available { get; } = new() { 17, 24 };
        public List<uint> GetAvailableItems() => Available;
        public List<uint> GetEquippedItems() => new() { 24, 17, 17 };
    }

    public sealed class MapNetworkManager
    {
        public static MapNetworkManager Instance { get; } = new();
        public MapNetworkManager PlayerRefToPortableWinchAnchorNetworkObject => this;
        public ToolNetworkObject? Point { get; set; }
        public bool TryGet(object key, out ToolNetworkObject? result)
        {
            if (GameWorld.Id(key) != 2) throw new InvalidOperationException();
            result = Point;
            return result != null;
        }
    }
}
