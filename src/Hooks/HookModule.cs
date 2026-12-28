#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Hooks;

// Live data and rendering only. No cable writes, input capture, network or physics here.
// Available remains true while this player carries the hook. CanTake is pickup-only.
public interface IHookPort
{
    IReadOnlyList<HookSocket> Sockets(int player);
    IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket);
    void Show(HookLine line);
    void Hide(int player);
}

public sealed partial class HookModule : IModule
{
    private const long RequestTimeoutMs = 12_000;
    private const long AttachmentTimeoutMs = 4_000;
    private const long MissingHandMs = 1_000;

    private readonly record struct Carry(Truck Truck, int Socket, long Started);
    private readonly Dictionary<int, Carry> carriers = new();
    private readonly Dictionary<int, (Hand Hand, long At)> hands = new();
    private readonly Dictionary<int, long> shown = new();
    private readonly Dictionary<uint, TruckView> trucks = new();
    private readonly HashSet<Truck> attached = new();
    private readonly HashSet<int> walking = new();
    private readonly Dictionary<int, uint> sequence = new();
    private readonly HashSet<ActionKind> held = new();
    private readonly List<IDisposable> subscriptions = new();
    private readonly List<int> players = new();
    private ICrew bus = null!;
    private IHookPort? port;
    private NativeHookPort? native;
    private Intent? awaiting;
    private long deadline;
    private long nextPickup;

    public HookSocket? Pickup { get; private set; }
    public HookLine? Preview { get; private set; }

    public void Bind(ICrew crew)
    {
        if (bus != null) throw new InvalidOperationException("Hooks already bound");
        bus = crew ?? throw new ArgumentNullException(nameof(crew));
        BindPortable(crew);
        port = (crew as IServiceProvider)?.GetService(typeof(IHookPort)) as IHookPort;
        if (port == null && NativeHookPort.Available)
        {
            native = new NativeHookPort(bus, trucks.Values,
                player => HandNow(player, out var hand) ? hand : null);
            port = native;
        }
        if (port == null)
        {
            bus.Report("Hooks", "No hook port registered. Physical hooks disabled.");
            return;
        }
        if (crew is HillCrew.Host.CrewBus localBus && localBus.GetService(typeof(HookModule)) == null)
            localBus.Register(this);
        subscriptions.Add(bus.On<Reset>(_ => Clear()));
        subscriptions.Add(bus.On<TruckView>(OnTruck));
        subscriptions.Add(bus.On<TruckLost>(lost => ForgetTruck(lost.Truck, transient:true)));
        subscriptions.Add(bus.On<MemberLeft>(left =>
        {
            Drop(left.Player, false);
            hands.Remove(left.Player);
            walking.Remove(left.Player);
            ForgetTruck(left.Home);
        }));
        subscriptions.Add(bus.On<CrewState>(OnCrew));
        subscriptions.Add(bus.On<WinchReadback>(OnCable));
        subscriptions.Add(bus.On<Hand>(OnHand));
        subscriptions.Add(bus.On<Decision>(OnDecision));
        subscriptions.Add(bus.On<Input>(OnInput));
        subscriptions.Add(bus.On<Frame>(OnFrame));
    }

    private bool Live(Truck truck) => truck.Generation != 0 &&
        trucks.TryGetValue(truck.NetworkId, out var view) && view.Truck == truck &&
        bus.FindTruck(truck) != null && !attached.Contains(truck);

    private void OnTruck(TruckView view)
    {
        if (view.Truck.Generation == 0) return;
        if (trucks.TryGetValue(view.Truck.NetworkId, out var old))
        {
            if (view.Truck.Generation < old.Truck.Generation) return;
            if (old.Truck != view.Truck || old.Driver != view.Driver)
            {
                ForgetTruck(old.Truck);
            }
        }
        trucks[view.Truck.NetworkId] = view;
    }

    private void OnCable(WinchReadback cable)
    {
        if (!trucks.TryGetValue(cable.Truck.NetworkId, out var view) || view.Truck != cable.Truck) return;
        if (cable.Attached)
        {
            if (!attached.Add(cable.Truck)) return;
            InvalidateTargets();
            Retire(cable.Truck);
        }
        else if (attached.Remove(cable.Truck)) InvalidateTargets();
    }

    private void InvalidateTargets()
    {
        native?.Invalidate();
        pickerTargets.Clear();
        scanAfter = nextPickup = 0;
    }

    private void ForgetTruck(Truck truck, bool transient=false)
    {
        if (!trucks.TryGetValue(truck.NetworkId, out var old) || old.Truck != truck) return;
        // Streaming can withdraw a native object before re-tracking the same
        // generation. Keep the observed generation as a stale-packet barrier.
        // Live() still requires the native reference to be present again.
        if (!transient) trucks.Remove(truck.NetworkId);
        attached.Remove(truck);
        InvalidateTargets();
        Retire(truck);
    }

    private void Retire(Truck truck)
    {
        if (SelectedSocket?.Truck == truck) CancelSelection();
        players.Clear();
        foreach (var (player, carry) in carriers)
            if (carry.Truck == truck) players.Add(player);
        foreach (int player in players) Drop(player, false);
        if (awaiting?.Truck == truck) awaiting = null;
    }

    private void OnCrew(CrewState state)
    {
        if (state.Mode == Mode.Walking) walking.Add(state.Player);
        else
        {
            walking.Remove(state.Player);
            hands.Remove(state.Player);
            Drop(state.Player, true);
        }
    }

    private void OnHand(Hand hand)
    {
        if (!walking.Contains(hand.Player)) return;
        hands[hand.Player] = (hand, bus.Current.NowMs);
        if (carriers.ContainsKey(hand.Player)) Refresh(hand.Player, out _);
    }

    private bool HandNow(int player, out Hand hand)
    {
        hand = default;
        if (!walking.Contains(player) || !hands.TryGetValue(player, out var sample) ||
            bus.Current.NowMs - sample.At > MissingHandMs) return false;
        hand = sample.Hand;
        return HookPoints.Valid(hand.World);
    }

    private void OnFrame(Frame frame)
    {
        if (!carriers.ContainsKey(frame.Me) && frame.NowMs >= nextPickup)
        {
            nextPickup = frame.NowMs + 80;
            Pickup = HandNow(frame.Me, out var hand) &&
                HookPoints.Pickup(hand, port!.Sockets(frame.Me), out var s) == HookProblem.None &&
                Live(s.Truck) ? s : null;
            if (!aimedHints) native?.Hint(Pickup?.World);
        }
        if (awaiting.HasValue && frame.NowMs >= deadline)
        {
            bus.Report("Hooks", $"{awaiting.Value.Kind} confirmation timed out");
            if (awaiting.Value.Kind == ActionKind.TakeHook) Drop(frame.Me, true);
            awaiting = null;
        }
        players.Clear();
        players.AddRange(carriers.Keys);
        // C supplies a fresh hand after each frame. Avoid scanning the scene and
        // drawing twice per tick. Still watch an idle hand for despawn or timeout.
        foreach (int player in players)
            if (!shown.TryGetValue(player, out long last) || frame.NowMs - last >= 50)
                Refresh(player, out _);
    }

    private bool Refresh(int player, out HookLine line)
    {
        line = default;
        if (!carriers.TryGetValue(player, out var carry)) return false;
        if (!HandNow(player, out var hand))
        {
            if (hands.ContainsKey(player) || bus.Current.NowMs - carry.Started > MissingHandMs)
                Drop(player, true);
            return false;
        }
        if (!Live(carry.Truck) ||
            HookPoints.Carry(hand, carry.Truck, carry.Socket, port!.Sockets(player), out var socket) != HookProblem.None)
        {
            Drop(player, true);
            return false;
        }
        line = HookPoints.Preview(hand, socket, port.Anchors(player, socket));
        if (player == bus.Current.Me)
        {
            if (Pickup.HasValue) native?.Hint(null);
            Pickup = null;
            Preview = line;
        }
        port.Show(aimedHints && player == bus.Current.Me ? AimedLine(line) : line);
        shown[player] = bus.Current.NowMs;
        return true;
    }

    private void OnInput(Input input)
    {
        if (input.Kind is not (ActionKind.TakeHook or ActionKind.Clip or ActionKind.CancelHook)) return;
        if (!input.Held) { held.Remove(input.Kind); return; }
        if (!held.Add(input.Kind)) return;
        int me = bus.Current.Me;
        if (input.Kind == ActionKind.CancelHook) { Drop(me, true); return; }
        if (awaiting.HasValue || !HandNow(me, out var hand)) return;

        if (input.Kind == ActionKind.TakeHook)
        {
            if (carriers.ContainsKey(me)) return;
            if (HookPoints.Pickup(hand, port!.Sockets(me), out var socket) == HookProblem.None && Live(socket.Truck))
                Ask(new Intent(ActionKind.TakeHook, socket.Truck, Target: socket.Pickup));
        }
        else if (Refresh(me, out var line))
        {
            if (input.Kind == ActionKind.Clip && line.CanClip)
                Ask(new Intent(ActionKind.Clip, line.Socket.Truck, Target: line.Target));
        }
    }

    private void Ask(Intent intent)
    {
        awaiting = intent;
        deadline = bus.Current.NowMs + RequestTimeoutMs;
        bus.Emit(intent);
    }

    private void OnDecision(Decision decision)
    {
        var r = decision.Request;
        var i = r.Intent;
        if (r.Epoch != bus.Current.Epoch || r.Sequence == 0 ||
            i.Kind is not (ActionKind.TakeHook or ActionKind.Clip or ActionKind.CancelHook)) return;
        if (sequence.TryGetValue(r.Sender, out var previous) && unchecked((int)(r.Sequence - previous)) <= 0)
            return;
        sequence[r.Sender] = r.Sequence;

        bool local = r.Sender == bus.Current.Me;
        bool matching = local && awaiting == i;
        if (matching) awaiting = null;
        if (!decision.Accepted)
        {
            if (matching) bus.Report("Hooks", decision.Reason);
            return;
        }

        switch (i.Kind)
        {
            case ActionKind.TakeHook:
                if ((local && !matching) || !walking.Contains(r.Sender) || !Live(i.Truck) ||
                    i.Target.Kind != TargetKind.None || i.Target.Socket < 1 || carriers.ContainsKey(r.Sender))
                    return;
                carriers.Add(r.Sender, new Carry(i.Truck, i.Target.Socket, bus.Current.NowMs));
                InvalidateTargets();
                Refresh(r.Sender, out _);
                break;
            case ActionKind.CancelHook:
                if (carriers.TryGetValue(r.Sender, out var carry) && carry.Truck == i.Truck)
                    Drop(r.Sender, false);
                break;
            case ActionKind.Clip:
                // The truck's input owner submits the stock attachment. Keep the line until native readback.
                if (matching && (i.Ref == ManualSelection || carriers.ContainsKey(r.Sender)))
                {
                    awaiting = i;
                    deadline = bus.Current.NowMs + AttachmentTimeoutMs;
                }
                break;
        }
    }

    private void Drop(int player, bool notify)
    {
        bool carrying = carriers.Remove(player, out var carry);
        shown.Remove(player);
        if (carrying)
        {
            InvalidateTargets();
            port!.Hide(player);
        }
        if (player != bus.Current.Me) return;
        CancelSelection();
        highlighted = null;
        Preview = null;
        Pickup = null;
        native?.Hint(null);
        Truck truck = carrying ? carry.Truck : awaiting?.Kind == ActionKind.TakeHook ? awaiting.Value.Truck : default;
        awaiting = null;
        if (notify && truck.Generation != 0)
            bus.Emit(new Intent(ActionKind.CancelHook, truck));
    }

    private void Clear()
    {
        foreach (int player in carriers.Keys) port!.Hide(player);
        carriers.Clear();
        players.Clear();
        walking.Clear();
        hands.Clear();
        shown.Clear();
        trucks.Clear();
        attached.Clear();
        sequence.Clear();
        held.Clear();
        CancelSelection();
        aimedHints = false;
        highlighted = null;
        Pickup = null;
        Preview = null;
        nextPickup = 0;
        native?.Clear();
        awaiting = null;
    }

    public void Dispose()
    {
        foreach (var subscription in subscriptions) subscription.Dispose();
        subscriptions.Clear();
        Clear();
        portable?.Reset();
        native = null;
        port = null;
        portable = null;
    }
}
