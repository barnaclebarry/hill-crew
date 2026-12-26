#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;
using HillCrew.Host;
using HillCrew.Hooks;

internal static partial class Program
{
    private static readonly Vec Ground = new(7.5f, 0, 1);
    private static Intent Plant => new(ActionKind.Plant, T1, Target: new(1, TargetKind.Ground, Ground));

    private static void Placement()
    {
        using var f = new Field(2);
        f.Bus.Emit(new Input(ActionKind.Plant, true));
        f.Bus.Emit(new Input(ActionKind.Plant, false));
        Check(f.Line.PlantSpot == Ground && f.Sent[^1] == Plant && f.Calls == 0, "preview and request only");
        f.Bus.Emit(new Decision(new Request(1, 2, 2, Plant), true, ""));
        Check(f.Calls == 0, "no spending as guest");
        f.AimFailure = true;
        f.Bus.Emit(NearTree);
        f.Bus.Emit(new Input(ActionKind.Clip, true));
        Check(f.Line.CanClip && f.Line.PlantSpot == null && f.Sent[^1].Kind == ActionKind.Clip,
            "optional projection failure leaves tree usable");

        using var driver = new Field(1);
        driver.Attempt(2, approve: false);
        Check(driver.Calls == 0, "no driver permission");
        driver.Stock = driver.Stock with { Owner = 2 };
        driver.Attempt(3);
        Check(driver.Calls == 0, "wrong inventory owner");
        driver.Stock = driver.Stock with { Owner = 1, Count = 0 };
        driver.Attempt(4);
        Check(driver.Calls == 0, "exhausted");
        driver.Stock = driver.Stock with { Count = 2 };
        driver.Allow = false;
        driver.Attempt(5);
        Check(driver.Calls == 0, "terrain invalid");
        driver.Allow = true;
        driver.Attempt(6, beforeDecision: () => driver.Stock = driver.Stock with { AnchorId = 72 });
        Check(driver.Calls == 0, "replacement invalidates consent");
        driver.Attempt(7, beforeDecision: () => driver.Bus.Emit(NearSocket));
        Check(driver.Calls == 0, "moved away");
        driver.Bus.Emit(NearTree);
        driver.Accept = false;
        driver.Attempt(8);
        Check(driver.Calls == 1 && driver.Stock.Count == 2 && driver.Line.CanClip, "native refusal preserves tree");
        driver.Accept = true;
        driver.Attempt(9);
        driver.Bus.Emit(new Decision(new Request(1, 2, 9, Plant), true, ""));
        driver.Attempt(10);
        Check(driver.Calls == 2 && driver.Stock.Count == 2, "one placement attempt, no direct spend or retry");
        driver.Stock = driver.Stock with { Count = 1 };
        driver.Tick(5000);
        driver.Attempt(11);
        Check(driver.Calls == 2 && driver.Log.Exists(s => s.Contains("locked")), "one charge without spawn remains locked");
        driver.Stock = driver.Stock with { AnchorId = 73, AnchorWorld = Ground };
        driver.Tick(5010);
        Check(driver.Log.Exists(s => s.Contains("anchor 73 confirmed")), "matching replacement and consumption");
        driver.Attempt(12, beforeDecision: () => driver.Bus.Emit(new Decision(
            new Request(1, 2, 13, new Intent(ActionKind.CancelHook, T1)), true, "")));
        Check(driver.Calls == 2, "cancel before approval");
        driver.BeginCarry(14);
        driver.Attempt(15);
        Check(driver.Calls == 3, "new consent after real readback");
        driver.Stock = driver.Stock with { AnchorId = 74, Count = 0 };
        driver.Tick(5020);
        driver.Attempt(16);
        Check(driver.Calls == 3 && driver.Log.Exists(s => s.Contains("anchor 74 confirmed")), "last item");
    }

    private sealed class Field : IHookPort, IPortablePort, IDisposable
    {
        internal readonly CrewBus Bus;
        private readonly HookModule module = new();
        internal readonly List<string> Log = new();
        internal readonly List<Intent> Sent = new();
        internal HookLine Line;
        internal PortableStock Stock = new(1, 2, 71, Ground);
        internal int Calls;
        internal bool Allow = true, Accept = true;
        internal bool AimFailure;

        public Field(int me)
        {
            Bus = new CrewBus(new Frame(1, me, me == 1, 0, .016f), (_, s) => Log.Add(s));
            Bus.Register<IHookPort>(this);
            Bus.Register<IPortablePort>(this);
            Bus.Track(T1, this);
            Bus.On<Intent>(Sent.Add);
            module.Bind(Bus);
            Bus.Emit(new TruckView(T1, 1, default, 0));
            Bus.Emit(new CrewState(2, Mode.Walking, T2, default, -1, NearSocket.World));
            BeginCarry(1);
        }

        public void BeginCarry(uint seq)
        {
            Bus.Emit(NearSocket);
            if (Bus.Current.Me == 2)
            {
                Bus.Emit(new Input(ActionKind.TakeHook, true));
                Bus.Emit(new Input(ActionKind.TakeHook, false));
            }
            Bus.Emit(new Decision(new Request(1, 2, seq, new Intent(ActionKind.TakeHook, T1, Target: S1.Pickup)), true, ""));
            Bus.Emit(NearTree);
        }

        public void Tick(long ms)
        {
            Bus.Post(1, NearTree);
            Bus.Advance(Bus.Current with { NowMs = ms });
        }

        public void Attempt(uint seq, bool approve = true, Action? beforeDecision = null)
        {
            var r = new Request(1, 2, seq, Plant);
            Bus.Emit(new Pending(seq, r));
            if (approve) Bus.Emit(new Intent(ActionKind.Approve, T1, Ref: seq));
            beforeDecision?.Invoke();
            Bus.Emit(new Decision(r, true, ""));
        }

        public IReadOnlyList<HookSocket> Sockets(int player) => new[] { S1 };
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => new[] { A1 };
        public void Show(HookLine line) => Line = line;
        public void Hide(int player) => Line = default;
        public bool Aim(Hand hand, HookSocket socket, out Vec point)
        {
            if (AimFailure) throw new MissingMemberException();
            point = Ground;
            return true;
        }
        public bool Validate(Hand hand, HookSocket socket, Vec ground) => Allow;
        public bool ReadStock(Truck truck, out PortableStock stock) { stock = Stock; return true; }
        public bool Place(Hand hand, HookSocket socket, Vec ground)
        {
            Check(socket == S1 && ground == Ground && hand == NearTree, "exact requested spot");
            ++Calls;
            return Accept;
        }
        public void Dispose() { module.Dispose(); Bus.Dispose(); }
    }
}
