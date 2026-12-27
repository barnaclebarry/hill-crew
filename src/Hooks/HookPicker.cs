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

    private readonly List<Intent> pickerTargets = new();
    private long scanAfter;
    private bool aimedHints;
    private Intent? highlighted;

    // The reticle may prefer a different nearby truck or tree, or a door.
    // Keep the physical line at the hand, but mark only the displayed action.
    public void Highlight(Intent? aimed)
    {
        if (native == null) return;
        if (aimed is not { Kind: ActionKind.TakeHook or ActionKind.Clip, Ref: 0 } intent ||
            !HookPoints.Valid(intent.Target.World) || !walking.Contains(bus.Current.Me) ||
            (intent.Kind == ActionKind.Clip) != Carrying) aimed = null;
        if (aimedHints && highlighted == aimed) return;
        aimedHints = true;
        highlighted = aimed;
        native.Hint(aimed is { Kind: ActionKind.TakeHook } take ? take.Target.World : null);
        if (Preview is HookLine line) native.Show(AimedLine(line));
    }

    private HookLine AimedLine(HookLine line) =>
        highlighted is { Kind: ActionKind.Clip } clip && clip.Truck == line.Socket.Truck &&
        clip.Target.Socket == line.Socket.Index
            ? line with { Target = clip.Target, Problem = HookProblem.None }
            : line with { Target = default, Problem = HookProblem.NoAnchor };

    public void CancelSelection()
    {
        SelectedSocket = null;
        pickerTargets.Clear();
        scanAfter = 0;
    }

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
        // A carry may reserve its own pickup slot. The native adapter also
        // knows if the driver has since entered a stock selection screen.
        if (!HookPoints.Usable(socket) || (!socket.CanTake && !Carrying) ||
            !socket.CanSelect || !AvailableTo(actor, socket.Truck, socket.Index))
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

    private void AddPoints(List<Intent> choices, Hand actor, HookSocket socket, bool manual, bool marker = false)
    {
        var points = Points(actor.Player, socket, manual, force: false);
        foreach (var point in points)
        {
            var target = point.At(socket.Index);
            if (HookPoints.ResolvePoint(manual ? null : actor, socket, target, points, out _) == HookProblem.None)
                choices.Add(new Intent(ActionKind.Clip, socket.Truck, Target: target, Ref: manual && !marker ? ManualSelection : 0));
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

    // Marker discovery is intentionally broader than E reach. An out-of-reach
    // circle can be selected in Q or approached on foot. Use rechecks the hand.
    public void CollectMarkers(List<Intent> choices)
    {
        if (!Ready(out var actor) || SelectedSocket.HasValue) return;
        if (carriers.TryGetValue(actor.Player, out var carry))
        {
            if (FindSocket(actor, carry.Truck, carry.Socket, true, out var socket))
                AddPoints(choices, actor, socket, manual: true, marker: true);
            return;
        }
        foreach (var socket in port!.Sockets(actor.Player))
            if (Eligible(actor, socket, manual: true) &&
                HookPoints.Distance(actor.World, trucks[socket.Truck.NetworkId].Position) <= 6f)
                choices.Add(new Intent(ActionKind.TakeHook, socket.Truck, Target: socket.Pickup));
    }

    public bool IsStump(Target target) => target.Kind == TargetKind.Tree && native?.IsStump(target.World) == true;

    public bool Use(Intent shown)
    {
        if (!Ready(out var actor) || SelectedSocket.HasValue || shown.Ref != 0 ||
            !FindSocket(actor, shown.Truck, shown.Target.Socket, false, out var socket)) return false;
        if (Carrying) return ConfirmPoint(actor, socket, shown, manual: false);
        if (shown != new Intent(ActionKind.TakeHook, socket.Truck, Target: shown.Target) ||
            shown.Target != new Target(socket.Index, TargetKind.None, shown.Target.World) ||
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
        (shown.CanTake || Carrying) && shown.CanSelect && HookPoints.Usable(shown) &&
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
        // Refresh a full scan at most ten times a second while the picker is
        // visible. ConfirmPoint always resolves afresh, even in this interval.
        if (bus.Current.NowMs >= scanAfter)
        {
            pickerTargets.Clear();
            AddPoints(pickerTargets, actor, socket, manual: true);
            scanAfter = bus.Current.NowMs + 100;
        }
        foreach (var option in pickerTargets)
        {
            if (native == null || option.Target.Kind != TargetKind.Vehicle) choices.Add(option);
            else if (native.Project(option.Target, out var world))
                choices.Add(option with { Target = option.Target with { World = world } });
        }
    }

    public bool SelectTarget(Intent shown)
    {
        var selected = SelectedSocket;
        bool offered = false;
        foreach (var option in pickerTargets)
            if (option.Truck == shown.Truck && SamePoint(option.Target, shown.Target)) { offered = true; break; }
        CancelSelection();
        return offered && selected.HasValue && Ready(out var actor) && CurrentSocket(actor, selected.Value, out var socket) &&
            ConfirmPoint(actor, socket, shown, manual: true);
    }

    // Trees have no other identity. Registered anchors can jitter by a
    // millimetre when Fusion projects their hook from a body-local point.
    public static bool SamePoint(Target actual, Target shown) => actual == shown ||
        HookPoints.SameVehicle(actual, shown) ||
        shown.Kind == TargetKind.Portable && actual.Kind == shown.Kind && actual.ObjectId == shown.ObjectId &&
        actual.Socket == shown.Socket && HookPoints.Distance(actual.World, shown.World) <= HookPoints.LocalTolerance;

    private bool ConfirmPoint(Hand actor, HookSocket socket, Intent shown, bool manual)
    {
        if (shown != new Intent(ActionKind.Clip, socket.Truck, Target: shown.Target, Ref: manual ? ManualSelection : 0))
            return false;
        var points = Points(actor.Player, socket, manual, force: true);
        if (HookPoints.ResolvePoint(manual ? null : actor, socket, shown.Target, points, out int i) != HookProblem.None ||
            !SamePoint(points[i].At(socket.Index), shown.Target)) return false;
        Ask(shown.Target.Kind == TargetKind.Vehicle ? shown with { Target = points[i].At(socket.Index) } : shown);
        return true;
    }
}
