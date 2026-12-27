#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;
using HillCrew.Hooks;

internal static partial class Program
{
    private static readonly Truck T1 = new(101, 1);
    private static readonly Truck T2 = new(102, 1);
    private static readonly HookSocket S1 = new(T1, 1, new Vec(0, 1, 0), 10);
    private static readonly HookAnchor A1 = new(TargetKind.Tree, new Vec(8, 1, 1));
    private static readonly Hand NearSocket = new(2, new Vec(1, 1, 0));
    private static readonly Hand NearTree = new(2, new Vec(7.5f, 1, 1));
    private static int checks;

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        ++checks;
    }

    private static void Main()
    {
        Geometry();
        Trip();
        Cancellation();
        LostUpdates();
        Placement();
        PlacementKey();
        TestRuntime();
        StockTreeTargets();
        Picker();
        Console.WriteLine($"PASS {checks} offline hook checks");
    }

    private static void Geometry()
    {
        var sockets = new[] { S1 };
        Check(HookPoints.Pickup(NearSocket, sockets, out var found) == HookProblem.None && found == S1, "take S1");
        Check(HookPoints.Pickup(NearTree, sockets, out _) != HookProblem.None, "take too far");
        Check(HookPoints.Pickup(NearSocket, new[] { S1 with { CanTake = false } }, out _) != HookProblem.None, "reserved");
        Check(HookPoints.Carry(NearTree, T1, 1, new[] { S1 with { CanTake = false } }, out _) == HookProblem.None, "retain S1");
        Check(HookPoints.Carry(NearTree, T1, 2, sockets, out _) != HookProblem.None, "wrong socket");
        Check(HookPoints.Carry(NearTree, T2, 1, sockets, out _) != HookProblem.None, "wrong truck");
        Check(HookPoints.Carry(new Hand(2, new Vec(11, 1, 0)), T1, 1, sockets, out _) == HookProblem.BeyondCable, "too long");
        Check(HookPoints.Carry(new Hand(2, new Vec(float.NaN, 0, 0)), T1, 1, sockets, out _) == HookProblem.InvalidPoint, "NaN");
        var line = HookPoints.Preview(NearTree, S1, new[] { A1 });
        Check(line.CanClip && line.Target == A1.At(1) && line.RemainingMetres > 2, "green hint");
        Span<Vec> vertices = stackalloc Vec[9];
        line.Sample(vertices);
        Check(vertices[0] == S1.World && vertices[8] == NearTree.World && vertices[4].Y < 1, "slack preview ends at hand");
        Check(!HookPoints.Preview(NearSocket, S1, new[] { A1 }).CanClip, "hand too far");
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1 with { Clear = false } }).CanClip, "obstructed");
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1 with { InNativeRange = false } }).CanClip, "stock range");
        Check(!HookPoints.Preview(NearTree, S1 with { MaxRange = 8 }, new[] { A1 }).CanClip, "socket range");
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1 with { Kind = TargetKind.Ground } }).CanClip, "no ground clip");
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1 with { Kind = TargetKind.Portable } }).CanClip, "missing network ID");
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1 with { ObjectId = 1 } }).CanClip, "unexpected ID");
        var other = A1 with { World = new Vec(8.1f, 1, 1) };
        Check(!HookPoints.Preview(NearTree, S1, new[] { A1, other }).CanClip, "ambiguous world point");
        Check(HookPoints.Resolve(NearTree, S1, line.Target, new[] { other }, out int index) == HookProblem.None && index == 0, "authority resolves locally");
        Check(HookPoints.Resolve(NearTree, S1, line.Target, new[] { other, A1 }, out index) == HookProblem.Ambiguous && index < 0, "ambiguous on authority");
        Check(HookPoints.Resolve(NearTree, S1, line.Target, Array.Empty<HookAnchor>(), out _) == HookProblem.NoAnchor, "missing on authority");
        var portable = A1 with { Kind = TargetKind.Portable, ObjectId = 99 };
        Check(HookPoints.Resolve(NearTree, S1, portable.At(1), new[] { portable with { ObjectId = 100 } }, out _) != HookProblem.None, "replaced portable");
        Check(HookPoints.Resolve(NearTree, S1, A1.At(1), new[] { A1, portable }, out _) == HookProblem.Ambiguous,
            "overlapping tree and ground anchor cannot be confirmed by a world point");
    }

    private static void Trip()
    {
        using var c = new Fixture();
        c.Press(ActionKind.Clip);
        Check(c.Sent.Count == 0, "no loose clip");
        c.Press(ActionKind.TakeHook);
        c.Press(ActionKind.TakeHook);
        Check(c.Sent.Count == 1 && c.Sent[0] == new Intent(ActionKind.TakeHook, T1, Target: S1.Pickup) && c.Lines.Count == 0, "wait for pickup");
        c.Decide(1);
        Check(!c.Lines[2].CanClip, "hand near truck");
        c.Press(ActionKind.Clip);
        Check(c.Sent.Count == 1, "wrong side of cable");
        c.Emit(NearTree);
        Check(c.Lines[2].CanClip, "ready at tree");
        c.Tree = A1 with { Clear = false };
        c.Press(ActionKind.Clip);
        Check(c.Sent.Count == 1, "blocked since preview");
        c.Tree = A1;
        c.Press(ActionKind.Clip);
        Check(c.Sent[^1] == new Intent(ActionKind.Clip, T1, Target: A1.At(1)), "send once for D via B");
        c.Decide(2, false);
        Check(c.Lines.Count == 1, "denied stays in hand");
        c.Press(ActionKind.Clip);
        c.Decide(3);
        c.Press(ActionKind.Clip);
        Check(c.Sent.Count == 3 && c.Lines.Count == 1, "approval alone cannot attach");
        c.Emit(new WinchReadback(T1, 0, false, 0, 0, false, false));
        c.Emit(new WinchReadback(T2, 1, true, 8, 0, false, false));
        Check(c.Lines.Count == 1, "wrong or loose cable");
        c.Emit(new WinchReadback(T1, 5, true, 8, 0, false, false));
        Check(c.Lines.Count == 0 && c.Sent.Count == 3, "native cable takes over");
        c.Emit(NearSocket);
        c.Press(ActionKind.TakeHook);
        Check(c.Sent.Count == 3, "socket busy");
    }

    private static void Cancellation()
    {
        using var c = new Fixture();
        c.Press(ActionKind.TakeHook);
        c.Press(ActionKind.CancelHook);
        c.Emit(new Decision(new Request(1, 2, 1, c.Sent[0]), true, ""));
        Check(c.Lines.Count == 0 && c.Sent[^1].Kind == ActionKind.CancelHook, "late take");
        c.Press(ActionKind.TakeHook);
        c.Decide(2);
        c.Emit(new Hand(2, new Vec(11, 0, 0)));
        c.Emit(new Hand(2, new Vec(11, 0, 0)));
        Check(c.Lines.Count == 0 && c.Sent.Count == 4 && c.Sent[^1].Kind == ActionKind.CancelHook, "range cancel once");
        c.Emit(NearSocket);
        c.Press(ActionKind.TakeHook);
        c.Decide(3);
        c.Press(ActionKind.CancelHook);
        c.Emit(new Decision(new Request(1, 2, 3, c.Sent[4]), true, ""));
        Check(c.Lines.Count == 0 && c.Sent.Count == 6, "replay after cancel");
        c.Press(ActionKind.TakeHook);
        c.Decide(4);
        c.Emit(new CrewState(2, Mode.Riding, T2, T1, 1, default));
        c.Press(ActionKind.TakeHook);
        Check(c.Lines.Count == 0 && c.Sent.Count == 8, "mode change releases hook");
        c.Emit(new CrewState(3, Mode.Walking, T2, default, -1, default));
        c.Emit(NearTree with { Player = 3 });
        c.Emit(new Decision(new Request(1, 3, 1, c.Sent[0]), true, ""));
        Check(c.Lines[3].Target == A1.At(1), "observer preview");
        c.Emit(new TruckView(new Truck(101, 2), 1, default, 0));
        Check(c.Lines.Count == 0 && c.Sent.Count == 8, "replacement retires remote");
        c.Emit(new TruckView(T1, 1, default, 0));
        c.Emit(new Decision(new Request(1, 3, 2, c.Sent[0]), true, ""));
        Check(c.Lines.Count == 0, "stale view cannot revive old generation");
        c.Emit(new Reset(2, "scene change"));
        Check(c.Lines.Count == 0, "reset clears renderers");
    }

    private static void LostUpdates()
    {
        using var c = new Fixture();
        c.Press(ActionKind.TakeHook);
        c.Tick(13_000);
        Check(c.Sent.Count == 2 && c.Sent[^1].Kind == ActionKind.CancelHook, "pending take timeout");
        c.Emit(NearSocket);
        c.Press(ActionKind.TakeHook);
        c.Decide(3);
        c.Emit(NearTree);
        c.Press(ActionKind.Clip);
        c.Decide(4);
        c.Tick(13_500);
        c.Tick(14_000);
        Check(c.Lines.Count == 1, "waiting for attachment");
        c.Tick(14_100);
        Check(c.Lines.Count == 0 && c.Sent[^1].Kind == ActionKind.CancelHook, "lost hand cancels");
        c.Emit(NearSocket);
        c.Press(ActionKind.TakeHook);
        c.Decide(5);
        c.Missing = true;
        c.Tick(14_200);
        Check(c.Lines.Count == 0 && c.Sent[^1].Kind == ActionKind.CancelHook, "despawn without generation change");
        c.Missing = false;
        c.Press(ActionKind.TakeHook);
        c.Decide(6);
        Check(c.Lines.Count == 1, "carrying before reset");
        c.Emit(new Reset(2, "travel"));
        Check(c.Lines.Count == 0, "actual carried line retired on travel");
    }

    private sealed partial class Fixture : ICrew, IServiceProvider, IHookPort, IDisposable
    {
        private readonly HookModule module = new();
        private readonly Dictionary<Type, Delegate> subscriptions = new();
        internal readonly Dictionary<int, HookLine> Lines = new();
        internal readonly List<Intent> Sent = new();
        internal HookAnchor Tree = A1;
        public Frame Current { get; private set; } = new(1, 2, false, 100, .016f);
        public Fixture()
        {
            module.Bind(this);
            Emit(new TruckView(T1, 1, default, 0));
            Emit(new TruckView(T2, 2, default, 0));
            Emit(new CrewState(2, Mode.Walking, T2, default, -1, default));
            Emit(NearSocket);
        }
        public object? GetService(Type type) => type == typeof(IHookPort) ? this : null;
        internal bool Missing;
        internal void Tick(long now)
        {
            Current = Current with { NowMs = now };
            Emit(Current);
        }
        public object FindTruck(Truck truck) => !Missing && (truck == T1 || truck == T2) ? this : null!;
        public void Report(string name, string message) { }
        public void Emit<T>(T value)
        {
            if (value is Intent intent) Sent.Add(intent);
            if (subscriptions.TryGetValue(typeof(T), out var handler)) ((Action<T>)handler)(value);
        }
        public IDisposable On<T>(Action<T> handler)
        {
            subscriptions.Add(typeof(T), handler);
            return new Release(() => subscriptions.Remove(typeof(T)));
        }
        private sealed record Release(Action Remove) : IDisposable { public void Dispose() => Remove(); }
        public IReadOnlyList<HookSocket> Sockets(int player) => new[] { S1 };
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => new[] { Tree };
        public void Show(HookLine line) => Lines[line.Hand.Player] = line;
        public void Hide(int player) => Lines.Remove(player);
        public void Press(ActionKind kind)
        {
            Emit(new Input(kind, true));
            Emit(new Input(kind, false));
        }
        public void Decide(uint sequence, bool ok = true) =>
            Emit(new Decision(new Request(Current.Epoch, 2, sequence, Sent[^1]), ok, "test"));
        public void Dispose()
        {
            module.Dispose();
            Check(subscriptions.Count == 0 && Lines.Count == 0, "unload");
        }
    }
}
