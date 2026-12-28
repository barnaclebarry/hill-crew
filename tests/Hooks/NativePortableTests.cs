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
        var vehicle = new ToolVehicle(player);
        var menu = new RadialMenu(vehicle);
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
        foreach (var change in new Action<RadialMenu>[] {
            m => m.toolsMenuItem.selector.interactable = false,
            m => m.toolsMenuItem.Visible = false,
            m => m.Listed = false
        })
        {
            var unavailable = new RadialMenu(vehicle);
            Resources.Menus = new[] { unavailable };
            change(unavailable);
            Check(!port.OpenTools(T2) && unavailable.Trace == "" && states.Top is StateGame,
                "unavailable Tools sector cannot be invoked by the inventory shortcut");
            var changed = new RadialMenu(vehicle);
            changed.OnOpen = () => change(changed);
            Resources.Menus = new[] { changed };
            Check(!port.OpenTools(T2) && changed.Trace == "open close(false) " && states.Top is StateGame,
                "losing Tools on native open closes without submitting the disabled item");
        }
        var replaced = new RadialMenu(vehicle);
        replaced.OnOpen = () => replaced.toolsMenuItem = new();
        Resources.Menus = new[] { replaced };
        Check(!port.OpenTools(T2) && replaced.Trace == "open close(false) " && states.Top is StateGame,
            "an equivalent replacement is not the selected Tools item");
        Resources.Menus = new[] { menu, new RadialMenu(vehicle) };
        Check(!port.OpenTools(T2) && menu.Opens == 0, "ambiguous radial menu rejected");
        Resources.Menus = new[] { new RadialMenu(vehicle) { firstTimeRegistered = false },
            new RadialMenu(vehicle) { Active = false }, new RadialMenu(new ToolVehicle(player)),
            new RadialMenu(vehicle) { localPlayerVehicleInput = new ToolPlayer(owner) } };
        Check(!port.OpenTools(T2), "ignore inactive, unregistered, mismatched winch and mismatched input menus");
        var busy = new RadialMenu(vehicle) { isOpen = true };
        Resources.Menus = new[] { busy };
        Check(!port.OpenTools(T2) && busy.isOpen && busy.Trace == "", "keep the player's open radial untouched");
        var blocked = new RadialMenu(vehicle) { EnableOnOpen = false };
        Resources.Menus = new[] { blocked };
        Check(!port.OpenTools(T2) && blocked.Trace == "open close(false) ", "no Tools action without live menu");
        var lost = new RadialMenu(vehicle) { OnOpen = () => owner.HasInputAuthority = false };
        Resources.Menus = new[] { lost };
        Check(!port.OpenTools(T2) && lost.Trace == "open close(false) ", "revalidate local authority after opening");
        owner.HasInputAuthority = true;
        var swapped = new RadialMenu(vehicle);
        swapped.OnOpen = () => swapped.localPlayerVehicleInput = new ToolPlayer(owner);
        Resources.Menus = new[] { swapped };
        Check(!port.OpenTools(T2) && swapped.Trace == "open close(false) ", "revalidate input after opening");
        var failed = new RadialMenu(vehicle) { FailTools = true };
        Resources.Menus = new[] { failed };
        try { port.OpenTools(T2); }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { }
        Check(!failed.isOpen && failed.Trace == "open tools close(false) ", "failed action dismisses once without retry");
        var automatic = new RadialMenu(vehicle) { AutoClose = true };
        Resources.Menus = new[] { automatic };
        Check(port.OpenTools(T2) && automatic.Trace == "open tools ", "native transition may close its own menu");
        states.Top = new StateGame();
        Resources.Menus = new[] { new RadialMenu(new ToolVehicle(new ToolPlayer(new ToolNetworkObject(999)))), menu };
        Check(!menu.isActiveAndEnabled && port.OpenTools(T2) && menu.Trace == "open tools close(false) " &&
            !menu.isOpen && port.Observe(T2).Screen == PortableScreen.Tools,
            "registered disabled behaviour opens once and closes without performing another action");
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
        foreach (var (active, screen) in new (object, PortableScreen)[]
        {
            (new StatePortableJack(), PortableScreen.Jack), (new StatePortablePlank(), PortableScreen.Plank),
            (new StateCampTool(), PortableScreen.Camp), (new StateCarRepair(), PortableScreen.Repair),
            (new StateCloudClearingBellTool(), PortableScreen.Bell), (new StateMeteoriteCompassTool(), PortableScreen.Compass)
        })
        {
            states.Top = active;
            if (active is StateTerrainObjectPlacement preview)
            {
                preview.HasCursorHit = true;
                Check(port.Observe(T2).ItemId == null, "wrong car placement is unavailable");
                preview.playerCarTransform = vehicle.transform;
            }
            var view = port.Observe(T2);
            Check(view.Screen == screen && view.Placeable == (active is StateTerrainObjectPlacement) &&
                view.Cursor.HasValue == view.Placeable && view.ItemId == (view.Placeable ? 17u : 24u) &&
                !string.IsNullOrEmpty(view.Label), "read the stock operation " + screen);
            owner.HasInputAuthority = false;
            Check(port.Observe(T2).ItemId == null, "no stock for stale actor " + screen);
            owner.HasInputAuthority = true;
        }
        states.Top = new StateTerrainObjectPlacement();
        Check(port.Observe(T2).Screen == PortableScreen.OtherPlacement && !port.Observe(T2).Placeable,
            "unknown states keep only their native actions");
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
        public bool cursorWithinViewport = true;
        public object? playerCarTransform;
        public int Submitted;
        public object? SubmittedControl;
        public void PlaceObjectIfValidPoint(UnityEngine.InputSystem.InputAction.CallbackContext context)
        {
            if (!context.performed || context.control == null) throw new InvalidOperationException("stale placement context");
            SubmittedControl = context.control;
            ++Submitted;
        }
        public bool HasCursorHit { get; set; }
        public Vector3 CursorWorldPosition { get; set; } = new(1, 2, 3);
        public uint consumableItemId => 17;
    }

    public sealed class StatePortableJack : StateTerrainObjectPlacement { }
    public sealed class StatePortablePlank : StateTerrainObjectPlacement { }
    public sealed class StateCampTool : StateTerrainObjectPlacement { }
    public sealed class StateCarRepair { public uint repairKitID => 24; }
    public sealed class StateCloudClearingBellTool { public uint consumableItemId => 24; }
    public sealed class StateMeteoriteCompassTool { public uint consumableItemId => 24; }

    public sealed class StatePortableWinchAnchorPositioning : StateTerrainObjectPlacement
    {
        public ToolPlayer VehicleWinchSystem { get; }
        public StatePortableWinchAnchorPositioning(ToolPlayer player) => VehicleWinchSystem = player;
    }

    public sealed class RadialMenu
    {
        public int Opens { get; private set; }
        public string Trace { get; private set; } = "";
        internal Action? OnOpen;
        internal bool FailTools, AutoClose, Active = true, EnableOnOpen = true;
        public object gameObject => new { activeInHierarchy = Active };
        public bool firstTimeRegistered { get; set; } = true;
        public bool isActiveAndEnabled => isOpen && EnableOnOpen;
        public bool isOpen { get; set; }
        public bool tutorialRestrictsMenuToWinch { get; set; }
        public sealed class ToolItem
        {
            public sealed class Selector
            {
                public bool interactable = true;
                public bool IsInteractable() => false; // Stock parent disables pointer controls.
            }
            public bool Visible = true;
            public object gameObject => new { activeSelf = Visible };
            public Selector selector { get; } = new();
        }
        public bool Listed = true;
        public ToolItem toolsMenuItem { get; set; } = new();
        public ToolItem[] radialMenuItemsTransforms => new[] { Listed ? toolsMenuItem : new ToolItem() };
        public ToolPlayer localPlayerVehicleInput { get; set; }
        public ToolWinch localPlayerCarWinchSystem { get; }
        public RadialMenu(ToolVehicle vehicle)
        {
            localPlayerVehicleInput = vehicle.CachedFusionPlayer;
            localPlayerCarWinchSystem = vehicle.Winch;
        }
        public void OpenRadialMenu()
        {
            Trace += "open ";
            isOpen = true;
            OnOpen?.Invoke();
        }
        public void CloseRadialMenu(bool performSelectedAction)
        {
            Trace += performSelectedAction ? "close(true) " : "close(false) ";
            isOpen = false;
        }
        public void PerformToolsMenuAction()
        {
            Trace += "tools ";
            ++Opens;
            if (FailTools) throw new InvalidOperationException();
            GameStateManager.Instance.Top = new StateSelectTool();
            if (AutoClose) isOpen = false;
        }
    }

    public sealed class ToolVehicle
    {
        public ToolPlayer CachedFusionPlayer { get; }
        public object transform { get; } = new();
        public ToolWinch Winch { get; }
        public ToolVehicle(ToolPlayer player)
        {
            CachedFusionPlayer = player;
            Winch = new ToolWinch(player);
        }
        public object? GetComponent(Type type) => type == typeof(VehicleWinchSystem) ? Winch : null;
    }

    // A projected component, scoped to this fixture's input and owner.
    public sealed record ToolWinch(ToolPlayer vehicleInput)
    {
        public object? TryCast<T>() => typeof(T) == typeof(VehicleWinchSystem) ? this : null;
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
