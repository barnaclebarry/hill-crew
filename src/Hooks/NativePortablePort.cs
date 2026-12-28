#nullable enable
using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Hooks;

// Resolve only live local objects. The vehicle a walker is helping need not be
// their home vehicle. Never forward this menu action to the other driver's UI.
public sealed class NativePortablePort : IPortablePort
{
    private readonly ICrew crew;
    private readonly Type radial;
    private readonly Type states;
    private readonly Type gameplay;
    private readonly Type tools;
    private readonly Type placement;
    private readonly Type anchor;

    private NativePortablePort(ICrew crew, Type radial, Type states, Type gameplay,
        Type tools, Type placement, Type anchor)
    {
        this.crew = crew;
        this.radial = radial;
        this.states = states;
        this.gameplay = gameplay;
        this.tools = tools;
        this.placement = placement;
        this.anchor = anchor;
    }

    public static IPortablePort? TryCreate(ICrew crew)
    {
        if (Live.TypeOf("Il2Cpp.RadialMenu") is not Type menu ||
            menu.GetMethod("OpenRadialMenu", Type.EmptyTypes) == null ||
            menu.GetMethod("CloseRadialMenu", new[] { typeof(bool) }) == null ||
            menu.GetMethod("PerformToolsMenuAction", Type.EmptyTypes) == null ||
            Live.TypeOf("UnityEngine.Resources") == null ||
            Live.TypeOf("Il2CppFunCore.Managers.GameStateManager") is not Type states ||
            Live.TypeOf("Il2Cpp.StateGame") is not Type gameplay ||
            Live.TypeOf("Il2Cpp.StateSelectTool") is not Type tools ||
            Live.TypeOf("Il2Cpp.StateTerrainObjectPlacement") is not Type placement ||
            Live.TypeOf("Il2Cpp.StatePortableWinchAnchorPositioning") is not Type anchor ||
            !placement.IsAssignableFrom(anchor)) return null;
        return new NativePortablePort(crew, menu, states, gameplay, tools, placement, anchor);
    }

    internal object? LocalPlayer(Truck home)
    {
        var vehicle = crew.FindTruck(home);
        var player = Live.Get(vehicle, "CachedFusionPlayer");
        var obj = Live.Get(player, "Object");
        var runner = Live.Get(obj, "Runner");
        if (!Live.Alive(vehicle) || !Live.Alive(player) || !Live.Alive(obj) || !Live.Alive(runner) ||
            Live.Get(obj, "IsValid") is not true || Live.Get(obj, "HasInputAuthority") is not true ||
            Live.Get(runner, "IsRunning") is not true || Live.Get(runner, "IsResimulation") is not false ||
            GameWorld.Id(Live.Get(obj, "InputAuthority")) != crew.Current.Me ||
            Live.Get(Live.Get(obj, "Id"), "Raw") is not uint id || id != home.NetworkId) return null;
        return player;
    }

    internal object? Top() => Live.Call(states, "Initialised") is true
        ? Live.Call(Live.Get(states, "Instance"), "PeekState") : null;

    private static bool Bound(object? menu, object winch, object input) =>
        Live.Alive(menu) && Live.Get(Live.Get(menu, "gameObject"), "activeInHierarchy") is true &&
        Live.Get(menu, "firstTimeRegistered") is true &&
        Live.Get(menu, "tutorialRestrictsMenuToWinch") is false &&
        Live.Alive(Live.Get(menu, "toolsMenuItem")) &&
        Live.Same(winch, Live.Get(menu, "localPlayerCarWinchSystem")) &&
        Live.Same(input, Live.Get(menu, "localPlayerVehicleInput"));

    // Ctrl+P reaches this adapter without going through the walking wheel.
    // The stock parent disables pointer interaction even on available items.
    // Match the individual selector and list before and after native open.
    private static bool ToolsAvailable(object? menu, object? item)
    {
        if (!Live.Alive(item) || !Live.Same(item, Live.Get(menu, "toolsMenuItem")) ||
            Live.Get(Live.Get(item, "gameObject"), "activeSelf") is not true) return false;
        var selector = Live.Get(item, "selector");
        if (!Live.Alive(selector) || Live.Get(selector, "interactable") is not true) return false;
        foreach (var listed in Live.Elements(Live.Get(menu, "radialMenuItemsTransforms"), 16))
            if (Live.Same(listed, item)) return true;
        return false;
    }

    public bool OpenTools(Truck home)
    {
        var player = LocalPlayer(home);
        if (player == null || Live.Project(Top(), gameplay) == null) return false;
        var winch = Live.VehicleWinch(crew.FindTruck(home));
        var input = Live.Get(winch, "vehicleInput");
        if (!Live.Alive(winch) || !Live.Alive(input) ||
            !Live.Same(Live.Get(player, "Object"), Live.Get(input, "Object"))) return false;
        var type = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", radial) ?? radial;
        var menus = Live.Call(Live.TypeOf("UnityEngine.Resources"), "FindObjectsOfTypeAll", type);
        object? current = null;
        foreach (var candidate in Live.Elements(menus, 128))
        {
            var menu = Live.Project(candidate, radial);
            if (!Bound(menu, winch, input)) continue;
            if (current != null || Live.Get(menu, "isOpen") is not false) return false;
            current = menu;
        }

        if (current == null) return false;
        var item = Live.Get(current, "toolsMenuItem");
        if (!ToolsAvailable(current, item)) return false;
        // The registered radial behaviour is disabled while closed. Open it
        // normally, then let the game own selection, preview, confirm and cancel.
        try
        {
            if (!Live.Invoke(current, "OpenRadialMenu", out _) ||
                Live.Get(current, "isOpen") is not true || Live.Get(current, "isActiveAndEnabled") is not true ||
                !Live.Same(player, LocalPlayer(home)) || !Live.Same(winch, Live.VehicleWinch(crew.FindTruck(home))) ||
                !Live.Same(input, Live.Get(winch, "vehicleInput")) || !Bound(current, winch, input) ||
                !ToolsAvailable(current, item)) return false;
            return Live.Invoke(current, "PerformToolsMenuAction", out _);
        }
        finally
        {
            // Never submit a second radial action on dismissal.
            if (Live.Alive(current) && Live.Get(current, "isOpen") is true)
                Live.Invoke(current, "CloseRadialMenu", out _, false);
        }
    }

    public PortableView Observe(Truck home) => Observe(home, out _);

    internal PortableView Observe(Truck home, out object? screen)
    {
        var top = Top();
        screen = null;
        if (Live.Project(top, tools) != null) return new PortableView(PortableScreen.Tools);
        if (Live.Project(top, gameplay) != null) return new PortableView(PortableScreen.Gameplay);
        if (top == null) return default;
        foreach (var (name, kind) in Catalog)
        {
            var type = kind == PortableScreen.Anchor ? anchor : Live.TypeOf("Il2Cpp." + name);
            var state = Live.Project(top, type);
            if (!Live.Alive(state)) continue;
            var player = LocalPlayer(home);
            var owner = Live.Get(player, "Object");
            bool bound = player != null;
            bool placeable = new PortableView(kind).Placeable;
            if (placeable)
            {
                // Check the transform installed by the stock state. Do not move
                // the parked vehicle, substitute a player or override placement rules.
                var source = Live.Get(state, "playerCarTransform");
                var vehicle = crew.FindTruck(home);
                if (kind == PortableScreen.Anchor)
                    bound &= Live.Same(owner, Live.Get(Live.Get(state, "VehicleWinchSystem"), "Object"));
                else
                    bound &= Live.Alive(source) && (Live.Same(source, Live.Get(vehicle, "transform")) ||
                        Live.Same(source, Live.Get(owner, "transform")));
            }
            string field = kind == PortableScreen.Repair ? "repairKitID" : "consumableItemId";
            uint? item = bound ? Live.Get(state, field) as uint? : null;
            Vec? cursor = placeable && Live.Get(state, "HasCursorHit") is true &&
                Live.TryPosition(Live.Get(state, "CursorWorldPosition"), out var hit) ? hit : null;
            screen = state;
            return new PortableView(kind, item, cursor);
        }
        return new PortableView(Live.Project(top, placement) != null ? PortableScreen.OtherPlacement : PortableScreen.Other);
    }

    // The class identifies the operation. Item IDs always come from the open
    // state on this particular build and remain scoped to the local actor.
    private static readonly (string, PortableScreen)[] Catalog =
    {
        ("StatePortableWinchAnchorPositioning", PortableScreen.Anchor),
        ("StatePortableJack", PortableScreen.Jack),
        ("StatePortablePlank", PortableScreen.Plank),
        ("StateCampTool", PortableScreen.Camp),
        ("StateCarRepair", PortableScreen.Repair),
        ("StateCloudClearingBellTool", PortableScreen.Bell),
        ("StateMeteoriteCompassTool", PortableScreen.Compass)
    };

    private static bool Count(object? list, uint item, out int matches)
    {
        matches = 0;
        if (Live.Get(list, "Count") is not int count || count is < 0 or > 512) return false;
        for (int i = 0; i < count; ++i)
        {
            if (Live.Call(list, "get_Item", i) is not uint id) return false;
            if (id == item) ++matches;
        }
        return true;
    }

    internal static bool ReadInventory(object? player, uint item, out int equipped, out int available)
    {
        equipped = available = 0;
        var owner = Live.Get(player, "Object");
        var inventory = Live.Get(player, "CarInventory");
        return item != 0 && Live.Alive(owner) && Live.Alive(inventory) && Live.Same(owner, Live.Get(inventory, "Object")) &&
            Count(Live.Call(inventory, "GetEquippedItems"), item, out equipped) &&
            Count(Live.Call(inventory, "GetAvailableItems"), item, out available);
    }

    internal bool ReadItem(Truck home, uint item, out PortableStock stock)
    {
        stock = default;
        if (!ReadInventory(LocalPlayer(home), item, out int equipped, out int available)) return false;
        stock = new PortableStock(crew.Current.Me, equipped, available, 0, default);
        return true;
    }

    public bool ReadStock(Truck home, uint itemId, out PortableStock stock)
    {
        stock = default;
        var player = LocalPlayer(home);
        if (!ReadInventory(player, itemId, out int equipped, out int available)) return false;
        var owner = Live.Get(player, "Object");
        var manager = Live.Get(Live.TypeOf("Il2Cpp.MapNetworkManager"), "Instance");
        var registry = Live.Get(manager, "PlayerRefToPortableWinchAnchorNetworkObject");
        object?[] args = { Live.Get(owner, "InputAuthority"), null };
        if (!Live.Invoke(registry, "TryGet", out var result, args) || result is not bool found) return false;
        uint id = 0;
        Vec world = default;
        if (found)
        {
            var point = args[1];
            if (!Live.Alive(point) || Live.Get(point, "IsValid") is not true ||
                !Live.Same(Live.Get(point, "Runner"), Live.Get(owner, "Runner")) ||
                Live.Get(Live.Get(point, "Id"), "Raw") is not uint raw || raw == 0 ||
                !Live.TryPosition(Live.Get(Live.Get(point, "transform"), "position"), out world)) return false;
            id = raw;
        }
        stock = new PortableStock(crew.Current.Me, equipped, available, id, world);
        return true;
    }
}
