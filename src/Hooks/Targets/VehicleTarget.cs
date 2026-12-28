#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Hooks;

// CarWinchPoint identifies a player, not an array index. Recover the original
// unfiltered slot from the exact transform on that player's current rigidbody.
// Only the generation, slot and local position survive after this frame.
internal static class VehicleTarget
{
    private static object? Marker(object component) => Live.Component(component, Live.TypeOf("Il2Cpp.CarWinchPoint"));

    private static bool Owner(object marker, out uint id, out int driver)
    {
        id = 0;
        driver = 0;
        var owner = Live.Get(marker, "PlayerNetworkObject");
        if (!Live.Alive(owner) || Live.Get(owner, "IsValid") is not true ||
            Live.Get(Live.Get(owner, "Id"), "Raw") is not uint current || current == 0 ||
            Live.Get(Live.Get(marker, "OwningPlayerId"), "RawEncoded") is not int player || player <= 0 ||
            Live.Get(Live.Get(owner, "InputAuthority"), "RawEncoded") is not int actual || actual != player)
            return false;
        id = current;
        driver = player;
        return true;
    }

    internal static HookAnchor? Inspect(object collider, Vec spot, Truck source, Func<Truck, object?> resolve,
        IEnumerable<TruckView>? trucks = null, Truck destination = default)
    {
        var marker = Marker(collider);
        if (!Live.Alive(marker) || !Owner(marker!, out uint id, out int driver) || id == source.NetworkId) return null;
        if (trucks != null)
        {
            foreach (var view in trucks)
            {
                if (view.Truck.NetworkId != id || view.Driver != driver) continue;
                if (destination != default) return null;
                destination = view.Truck;
            }
        }
        if (destination.NetworkId != id || destination.Generation == 0) return null;
        var system = resolve(destination);
        if (!Live.Alive(system) || NativeHookPort.Flag(Live.Get(system, "WinchPointsDisabled")) is true) return null;
        var body = Live.Get(system, "carRigidbody");
        var transform = Live.Get(collider, "transform");
        if (!Live.Alive(body) || !Live.Same(body, Live.Get(collider, "attachedRigidbody")) ||
            !Live.Alive(transform) || !Live.Same(transform, Live.Get(marker, "transform"))) return null;
        var slots = Live.Get(system, "CarWinchPoints");
        int count = NativeHookPort.Size(slots, 128);
        int slot = 0;
        for (int i = 0; i < count; ++i)
        {
            if (!Live.Same(transform, NativeHookPort.Item(slots, i))) continue;
            if (slot != 0) return null;
            slot = i + 1;
        }
        var position = Live.Get(transform, "position");
        if (slot == 0 || !Live.TryPosition(position, out var world) ||
            !(HookPoints.Distance(world, spot) <= HookPoints.MatchTolerance) ||
            !Live.TryPosition(Live.Call(system!.GetType(), "ToLocal", body, position), out var local)) return null;
        return new HookAnchor(TargetKind.Vehicle, world)
        {
            Destination = destination, DestinationSocket = slot, DestinationLocal = local
        };
    }

    // During a pull the graphical transform can lag the body slightly.
    // Compare raw local endpoints for continuity, checking the live slot's
    // identity separately. A moving world coordinate never renews a cable.
    internal static bool Matches(Func<Truck, object?> resolve, Target target, object body, uint id, int player) =>
        id == target.Destination.NetworkId && player > 0 && TryProject(resolve, target, out _, body, player);

    internal static bool TryProject(Func<Truck, object?> resolve, Target target, out Vec world,
        object? expectedBody = null, int expectedPlayer = 0)
    {
        world = default;
        if (target.Kind != TargetKind.Vehicle) return false;
        var system = resolve(target.Destination);
        var body = Live.Get(system, "carRigidbody");
        if (!Live.Alive(system) || !Live.Alive(body) || expectedBody != null && !Live.Same(body, expectedBody)) return false;
        var slots = Live.Get(system, "CarWinchPoints");
        if (target.DestinationSocket <= 0 || target.DestinationSocket > NativeHookPort.Size(slots, 128)) return false;
        var slot = NativeHookPort.Item(slots, target.DestinationSocket - 1);
        if (!Live.Alive(slot)) return false;
        var marker = Marker(slot!);
        var position = Live.Get(slot, "position");
        return Live.Alive(marker) && Owner(marker!, out uint current, out int driver) &&
            current == target.Destination.NetworkId && (expectedPlayer == 0 || expectedPlayer == driver) &&
            Live.Same(slot, Live.Get(marker, "transform")) && Live.TryPosition(position, out world) &&
            Live.TryPosition(expectedBody == null
                ? Live.Call(system!.GetType(), "ToLocal", body, position)
                // During a pull, position is sampled from the rendered slot. Use
                // its rendered parent at that same instant. The physics body
                // can already be a simulation step ahead on the towing peer.
                : Live.Call(Live.Get(body, "transform"), "InverseTransformPoint", position), out var local) &&
            HookPoints.Distance(local, target.DestinationLocal) <= (expectedBody == null
                ? HookPoints.VehicleTolerance : .04f);
    }
}
