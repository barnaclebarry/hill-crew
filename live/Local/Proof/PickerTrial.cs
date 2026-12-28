using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Passive -Controls observation. Read only the choices the operator received.
// Never select a socket, refresh stock candidates, or touch the driver's UI.
internal static class PickerTrial
{
    private sealed class Requests
    {
        public int Count;
        public object Last;

        public Requests(CrewBus bus)
        {
            bus.On<Intent>(intent =>
            {
                if (intent.Kind != ActionKind.Clip || intent.Ref != HookModule.ManualSelection) return;
                Count++;
                Last = Target(intent, null, null);
            });
            bus.On<Reset>(_ => { Count = 0; Last = null; });
        }
    }

    // Avoid retaining a previous field session or double-counting subscriptions.
    private static readonly ConditionalWeakTable<CrewBus, Requests> requests = new();
    private static Vector3 World(Vec p) => new(p.X, p.Y, p.Z);

    private static object Target(Intent intent, Vector3? origin, Vector3? hand, HookModule hooks = null)
    {
        var target = intent.Target;
        var end = World(target.World);
        return new
        {
            truck = intent.Truck.NetworkId, generation = intent.Truck.Generation, socket = target.Socket,
            kind = target.Kind.ToString(), objectId = target.ObjectId, end = At(end),
            stump = hooks?.IsStump(target),
            destination = target.Destination.NetworkId, destinationGeneration = target.Destination.Generation,
            destinationSocket = target.DestinationSocket, destinationLocal = At(World(target.DestinationLocal)),
            distance = origin.HasValue ? Vector3.Distance(origin.Value, end) : (float?)null,
            handDistance = hand.HasValue ? Vector3.Distance(hand.Value, end) : (float?)null
        };
    }

    internal static object Sample(FusionPlayer player) =>
        Sample(player, Live.Get(Melon<CrewMod>.Instance, "session") as GameSession);

    internal static object Sample(FusionPlayer player, GameSession active)
    {
        var obj = player?.Object;
        if (obj == null || !obj.IsValid || !obj.HasInputAuthority || obj.Runner == null || obj.Runner.IsResimulation ||
            active == null || !Live.Same(active.Runner, obj.Runner) || active.Host is not CrewHost crew ||
            Live.Get(active, "self") is not CrewState state || state.Mode != Mode.Walking ||
            state.Player != crew.Bus.Current.Me || state.Player != obj.InputAuthority.RawEncoded ||
            state.Home.NetworkId != obj.Id.Raw || crew.Module<HookModule>() is not HookModule hooks ||
            crew.Module<WalkerModule>() is not WalkerModule walkers ||
            !walkers.TryGetHuman(state.Player, out var human)) return null;
        if (!requests.TryGetValue(crew.Bus, out var count))
            requests.Add(crew.Bus, count = new Requests(crew.Bus));
        var hand = World(human.Hand);
        var choices = new List<HookSocket>();
        hooks.CollectSockets(choices);
        // Never corroborate a selection from a truncated list. The two starter
        // trucks have far fewer slots and nearby anchors than these bounds.
        if (choices.Count > 128) return null;
        var sockets = new List<object>();
        var targets = new List<object>();
        var stockTrees = new List<object>();
        object selected = null;
        foreach (var choice in choices)
        {
            // Rejoin every displayed slot to the physical transform and driver.
            if (Live.VehicleWinch(crew.Bus.FindTruck(choice.Truck)) is not VehicleWinchSystem winch ||
                winch.carRigidbody == null || winch.WinchIsAttached || winch.WinchPointsDisabled ||
                winch.CarWinchPoints == null || choice.Index < 1 || choice.Index > winch.CarWinchPoints.Length)
                continue;
            var slot = winch.CarWinchPoints[choice.Index - 1];
            var owner = winch.fusionPlayer?.Object;
            if (slot == null || owner == null || !owner.IsValid || owner.Id.Raw != choice.Truck.NetworkId ||
                !Live.Same(owner.Runner, obj.Runner) ||
                Vector3.Distance(slot.position, World(choice.World)) > HookPoints.MatchTolerance) continue;
            var socket = new
            {
                truck = choice.Truck.NetworkId, generation = choice.Truck.Generation, owner = owner.InputAuthority.RawEncoded,
                index = choice.Index, position = At(slot.position),
                local = At(VehicleWinchSystem.ToLocal(winch.carRigidbody, slot.position)), range = choice.MaxRange
            };
            sockets.Add(socket);
            if (hooks.SelectedSocket is not HookSocket activeSlot || activeSlot.Truck != choice.Truck ||
                activeSlot.Index != choice.Index) continue;
            selected = socket;
            var stock = winch.WorldAnchorPoints;
            for (int i = 0; stock != null && i < stock.Count && i < 256; i++)
            {
                var candidate = stock[i];
                if (candidate != null && candidate.Collider == null && !candidate.IsRigidbody)
                    stockTrees.Add(At(candidate.Position));
            }
            if (Live.Get(hooks, "pickerTargets") is not List<Intent> offered || offered.Count > 256) return null;
            foreach (var intent in offered)
                if (intent.Truck == choice.Truck && intent.Target.Socket == choice.Index)
                    targets.Add(Target(intent, slot.position, hand, hooks));
        }
        var picker = Live.Get(active, "Picker");
        var chosen = Live.Get(picker, "Point");
        if (chosen is Intent request) chosen = request.Target;
        return new
        {
            carrying = hooks.Carrying, awaiting = hooks.Awaiting, hand = At(hand), selected, sockets, targets, stockTrees,
            stage = Live.Get(picker, "Page")?.ToString(),
            chosenSocket = Live.Get(picker, "Socket") is HookSocket current ? new
                { truck = current.Truck.NetworkId, generation = current.Truck.Generation, index = current.Index } : null,
            chosenPoint = chosen is HillCrew.V1.Target point ? new
                { kind = point.Kind.ToString(), objectId = point.ObjectId, end = At(World(point.World)),
                  destination = point.Destination.NetworkId, destinationGeneration = point.Destination.Generation,
                  destinationSocket = point.DestinationSocket, destinationLocal = At(World(point.DestinationLocal)) } : null,
            requests = count.Count, last = count.Last
        };
    }
}
