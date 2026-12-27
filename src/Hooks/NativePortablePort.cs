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

    private object? LocalPlayer(Truck home)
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

    private object? Top() => Live.Call(states, "Initialised") is true
        ? Live.Call(Live.Get(states, "Instance"), "PeekState") : null;

    private static bool Bound(object? menu, object winch, object input) =>
        Live.Alive(menu) && Live.Get(Live.Get(menu, "gameObject"), "activeInHierarchy") is true &&
        Live.Get(menu, "firstTimeRegistered") is true &&
        Live.Get(menu, "tutorialRestrictsMenuToWinch") is false &&
        Live.Alive(Live.Get(menu, "toolsMenuItem")) &&
        Live.Same(winch, Live.Get(menu, "localPlayerCarWinchSystem")) &&
        Live.Same(input, Live.Get(menu, "localPlayerVehicleInput"));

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
        // The registered radial behaviour is disabled while closed. Open it
        // normally, then let the game own selection, preview, confirm and cancel.
        try
        {
            if (!Live.Invoke(current, "OpenRadialMenu", out _) ||
                Live.Get(current, "isOpen") is not true || Live.Get(current, "isActiveAndEnabled") is not true ||
                !Live.Same(player, LocalPlayer(home)) || !Live.Same(winch, Live.VehicleWinch(crew.FindTruck(home))) ||
                !Live.Same(input, Live.Get(winch, "vehicleInput")) || !Bound(current, winch, input)) return false;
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
        var state = Live.Project(top, anchor);
        screen = state;
        if (state != null)
        {
            var winch = Live.Get(state, "VehicleWinchSystem");
            var player = LocalPlayer(home);
            uint? item = player != null && Live.Same(Live.Get(player, "Object"), Live.Get(winch, "Object"))
                ? Live.Get(state, "consumableItemId") as uint? : null;
            Vec? cursor = Live.Get(state, "HasCursorHit") is true &&
                Live.TryPosition(Live.Get(state, "CursorWorldPosition"), out var hit) ? hit : null;
            return new PortableView(PortableScreen.Anchor, item, cursor);
        }

        if (Live.Project(top, tools) != null) return new PortableView(PortableScreen.Tools);
        if (Live.Project(top, placement) != null) return new PortableView(PortableScreen.OtherPlacement);
        return new PortableView(Live.Project(top, gameplay) != null ? PortableScreen.Gameplay : PortableScreen.Other);
    }

    private static bool Count(object? list, uint item, out int matches)
    {
        matches = 0;
        if (Live.Get(list, "Count") is not int count || count < 0) return false;
        for (int i = 0; i < count; ++i)
        {
            if (Live.Call(list, "get_Item", i) is not uint id) return false;
            if (id == item) ++matches;
        }
        return true;
    }

    public bool ReadStock(Truck home, uint itemId, out PortableStock stock)
    {
        stock = default;
        var player = LocalPlayer(home);
        if (player == null) return false;
        var owner = Live.Get(player, "Object");
        var inventory = Live.Get(player, "CarInventory");
        if (!Live.Alive(inventory) || !Live.Same(owner, Live.Get(inventory, "Object")) ||
            !Count(Live.Call(inventory, "GetEquippedItems"), itemId, out int equipped) ||
            !Count(Live.Call(inventory, "GetAvailableItems"), itemId, out int available)) return false;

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
