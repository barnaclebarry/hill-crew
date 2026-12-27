#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Hooks;

public sealed partial class HookModule
{
    // A normal Clip has Ref 0 and needs a carry. Ref 1 selects the same
    // native endpoints at cable range, with no claim to be holding a hook.
    public const uint ManualSelection = 1;
    public bool Carrying => carriers.ContainsKey(bus.Current.Me);
    public bool Awaiting => awaiting.HasValue;
    public HookSocket? SelectedSocket { get; private set; }

    public void CancelSelection() => SelectedSocket = null;

    private bool Ready(out Hand hand)
    {
        hand = default;
        return port != null && !Awaiting && !PortableUiActive && HandNow(bus.Current.Me, out hand);
    }

    private bool AvailableTo(Hand actor, Truck truck, int socket)
    {
        if (!Live(truck)) return false;
        var view = trucks[truck.NetworkId];
        if (!(MathF.Abs(view.SpeedMps) <= .5f) ||
            !(HookPoints.Distance(actor.World, view.Position) <= WinchReadback.MaxOperatorDistanceM)) return false;
        foreach (var (player, carry) in carriers)
        {
            if (player == actor.Player && (carry.Truck != truck || carry.Socket != socket)) return false;
            if (player != actor.Player && carry.Truck == truck) return false;
        }
        return true;
    }

    private bool Eligible(Hand actor, HookSocket socket, bool manual)
    {
        if (!socket.CanTake || !HookPoints.Usable(socket) || !AvailableTo(actor, socket.Truck, socket.Index))
            return false;
        if (manual) return true;
        float distance = HookPoints.Distance(actor.World, socket.World);
        return distance <= socket.MaxRange && (Carrying || distance <= HookPoints.HandReach);
    }

    // Resolve the original, unfiltered socket index every time. A changed
    // generation, missing slot or ambiguous projection never selects a neighbour.
    private bool FindSocket(Hand actor, Truck truck, int index, bool manual, out HookSocket socket)
    {
        socket = default;
        foreach (var candidate in port!.Sockets(actor.Player))
        {
            if (candidate.Truck != truck || candidate.Index != index) continue;
            if (socket.Index != 0 || !Eligible(actor, candidate, manual)) return false;
            socket = candidate;
        }
        return socket.Index > 0;
    }

    private IReadOnlyList<HookAnchor> Points(int player, HookSocket socket, bool manual, bool force) =>
        native != null ? native.Scan(player, socket, manual, force) : port!.Anchors(player, socket);

    private void AddPoints(List<Intent> choices, Hand actor, HookSocket socket, bool manual)
    {
        var points = Points(actor.Player, socket, manual, force: false);
        foreach (var point in points)
        {
            var target = point.At(socket.Index);
            if (HookPoints.ResolvePoint(manual ? null : actor, socket, target, points, out _) == HookProblem.None)
                choices.Add(new Intent(ActionKind.Clip, socket.Truck, Target: target, Ref: manual ? ManualSelection : 0));
        }
    }

    // Append all reachable choices. The host ranks these alongside doors using
    // the actual view and keeps the exact displayed intent until the press.
    public void CollectUses(List<Intent> choices)
    {
        if (!Ready(out var actor) || SelectedSocket.HasValue) return;
        if (carriers.TryGetValue(actor.Player, out var carry))
        {
            if (FindSocket(actor, carry.Truck, carry.Socket, false, out var socket))
                AddPoints(choices, actor, socket, manual: false);
            return;
        }
        foreach (var socket in port!.Sockets(actor.Player))
            if (Eligible(actor, socket, manual: false))
                choices.Add(new Intent(ActionKind.TakeHook, socket.Truck, Target: socket.Pickup));
    }

    public bool Use(Intent shown)
    {
        if (!Ready(out var actor) || SelectedSocket.HasValue || shown.Ref != 0 ||
            !FindSocket(actor, shown.Truck, shown.Target.Socket, false, out var socket)) return false;
        if (Carrying) return ConfirmPoint(actor, socket, shown, manual: false);
        if (shown != new Intent(ActionKind.TakeHook, socket.Truck, Target: shown.Target) ||
            shown.Target.Kind != TargetKind.None || shown.Target.ObjectId != 0 ||
            !(HookPoints.Distance(socket.World, shown.Target.World) <= HookPoints.MatchTolerance)) return false;
        Ask(shown);
        return true;
    }

    public void CollectSockets(List<HookSocket> choices)
    {
        if (!Ready(out var actor)) return;
        foreach (var socket in port!.Sockets(actor.Player))
            if (Eligible(actor, socket, manual: true)) choices.Add(socket);
    }

    private bool CurrentSocket(Hand actor, HookSocket shown, out HookSocket socket) =>
        FindSocket(actor, shown.Truck, shown.Index, true, out socket) &&
        shown.CanTake && HookPoints.Usable(shown) &&
        HookPoints.Distance(shown.World, socket.World) <= HookPoints.MatchTolerance;

    public bool SelectSocket(HookSocket shown)
    {
        CancelSelection();
        if (!Ready(out var actor) || !CurrentSocket(actor, shown, out var socket)) return false;
        SelectedSocket = socket;
        return true;
    }

    public void CollectTargets(List<Intent> choices)
    {
        if (SelectedSocket is not HookSocket shown) return;
        if (!Ready(out var actor) || !CurrentSocket(actor, shown, out var socket))
        {
            CancelSelection();
            return;
        }
        AddPoints(choices, actor, socket, manual: true);
    }

    public bool SelectTarget(Intent shown)
    {
        var selected = SelectedSocket;
        CancelSelection();
        return selected.HasValue && Ready(out var actor) && CurrentSocket(actor, selected.Value, out var socket) &&
            ConfirmPoint(actor, socket, shown, manual: true);
    }

    private bool ConfirmPoint(Hand actor, HookSocket socket, Intent shown, bool manual)
    {
        if (shown != new Intent(ActionKind.Clip, socket.Truck, Target: shown.Target, Ref: manual ? ManualSelection : 0))
            return false;
        var points = Points(actor.Player, socket, manual, force: true);
        if (HookPoints.ResolvePoint(manual ? null : actor, socket, shown.Target, points, out int i) != HookProblem.None ||
            points[i].At(socket.Index) != shown.Target) return false;
        Ask(shown);
        return true;
    }
}
