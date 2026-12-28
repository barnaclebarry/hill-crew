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
    private static StockTrace observation;
    private static string lastChoice;

    // Only on the isolated seated Stock route. Never open/close a menu, play
    // audio or override a selection here. StockExercise supplies the inputs.
    internal static void WatchStock(HarmonyLib.Harmony harmony, StockTrace trace)
    {
        void Watch(string method, string before, string after)
        {
            var target = HarmonyLib.AccessTools.DeclaredMethod(typeof(RadialMenu), method)
                ?? throw new MissingMethodException(nameof(RadialMenu), method);
            harmony.Patch(target,
                prefix: before == null ? null : new HarmonyLib.HarmonyMethod(typeof(PickerTrial), before),
                postfix: after == null ? null : new HarmonyLib.HarmonyMethod(typeof(PickerTrial), after));
        }
        Watch(nameof(RadialMenu.OpenRadialMenu), null, nameof(Opened));
        Watch(nameof(RadialMenu.SelectRadialMenuItem), null, nameof(Selected));
        Watch(nameof(RadialMenu.CloseRadialMenu), nameof(Closing), nameof(Closed));
        observation = trace;
    }

    private static void Opened(RadialMenu __instance) => Observe(__instance, "open");
    private static void Selected(RadialMenu __instance, bool __0) => Observe(__instance, "select", instant: __0);
    private static void Closing(RadialMenu __instance, bool __0) => Observe(__instance, "closing", execute: __0);
    private static void Closed(RadialMenu __instance, bool __0) => Observe(__instance, "closed", execute: __0);

    private static void Observe(RadialMenu menu, string phase, bool? instant = null, bool? execute = null)
    {
        var trace = observation;
        try
        {
            if (trace == null || menu == null || !menu.firstTimeRegistered ||
                Live.Get(trace, "truck") is not uint id || id == 0 ||
                Live.Get(trace, "thread") is not int thread || thread != Environment.CurrentManagedThreadId) return;
            var obj = menu.localPlayerVehicleInput?.Object;
            if (obj == null || !obj.IsValid || !obj.HasInputAuthority || obj.Id.Raw != id ||
                !Live.Same(obj, menu.localPlayerCarWinchSystem?.Object)) return;
            var catalog = new (string action, ContextUIRadialMenuItem item)[]
            {
                ("Winch", menu.winchMenuItem), ("Tools", menu.toolsMenuItem),
                ("Ignition", menu.ignitionMenuItem), ("Map", menu.openMapMenuItem),
                ("Music", menu.musicMenuItem), ("Camera", menu.cameraModeMenuItem),
                ("Photo", menu.photoModeMenuItem), ("Compendium", menu.compendiumItem)
            };
            string Identity(object item)
            {
                if (item == null) return "";
                foreach (var entry in catalog) if (Live.Same(item, entry.item)) return entry.action;
                return "?";
            }
            string selected = Identity(menu.currentlySelectedRadialMenuItem);
            if (phase == "select" && lastChoice == selected) return;
            lastChoice = phase == "select" ? selected : null;
            var active = new List<string>();
            foreach (var item in Live.Elements(menu.radialMenuItemsTransforms, 16)) active.Add(Identity(item));
            var items = new List<object>();
            foreach (var value in Live.Elements(menu.allRadialMenuItemsTransforms, 16))
            {
                if (value is not ContextUIRadialMenuItem item || item == null) continue;
                var p = item.transform.localPosition;
                var selector = item.selector;
                var prompt = new List<string>();
                foreach (var text in Live.Elements(Live.Get(selector, "scrollingTexts"), 4))
                    if (FieldProof.Asset(Live.Get(text, "text") as string) is { Length: > 0 } label) prompt.Add(label);
                items.Add(new { action = Identity(item), x = p.x, y = p.y, visible = item.gameObject.activeSelf,
                    enabled = selector?.interactable, interactable = selector?.IsInteractable(),
                    disabled = selector?.StyleParentDisabled, icon = FieldProof.Asset(item.icon?.sprite?.name), prompt });
            }
            // Observe the installed UI emitters only. A sample of IsPlaying
            // cannot prove that every short tick was audible.
            trace.Record("stock wheel", new { phase, instant, execute, selected, items, active,
                open = menu.isOpen, restricted = menu.tutorialRestrictsMenuToWinch,
                angle = menu.selectorTransformTargetAngle, x = menu.mouseDirection.x, y = menu.mouseDirection.y,
                sound = new { toggle = menu.OpenCloseAudioEmitter?.IsPlaying(),
                    select = menu.SelectAudioEmitter?.IsPlaying(), confirm = menu.ConfirmAudioEmitter?.IsPlaying() } });
        }
        catch (ObjectDisposedException) { observation = null; }
        catch (Exception ex)
        {
            observation = null;
            try { trace?.Record("stock wheel", new { phase, error = ex.GetBaseException().GetType().Name }); }
            catch (ObjectDisposedException) { }
        }
    }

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
