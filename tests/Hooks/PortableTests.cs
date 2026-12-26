#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;
using HillCrew.Host;
using HillCrew.Hooks;

internal static partial class Program
{
    // Synthetic stock UI observations. Inventory changes and IDs below are
    // independent inputs, never an asserted cost or replacement rule for the game.
    private static void Placement()
    {
        using var helper = new ToolField(2);
        using var owner = new ToolField(1);
        Check(ReferenceEquals(helper.Module, helper.Bus.GetService(typeof(HookModule))),
            "the owner adapter can find the bound HookModule");
        helper.Press();
        Check(helper.Opens == 0, "driving keeps native controls");
        helper.Walk();
        helper.Hold();
        helper.Hold();
        helper.Press();
        Check(helper.Opens == 1 && helper.Module.PortableUiActive && helper.Sent.Count == 0,
            "one local tools action before any hook pickup");
        helper.Show(PortableScreen.Tools);
        helper.Press();
        Check(helper.Opens == 1 && helper.Module.PortablePreview?.Screen == PortableScreen.Tools,
            "tools screen handles selection");
        helper.Show(PortableScreen.Gameplay);
        Check(!helper.Module.PortableUiActive && helper.Log.Count == 0, "close tool picker without an item");

        helper.Carry();
        helper.Press();
        var legacy = new Request(1, 2, 8, new Intent(ActionKind.Plant, T1,
            Target: new Target(1, TargetKind.Ground, NearTree.World)));
        foreach (var peer in new[] { owner, helper })
        {
            peer.Bus.Emit(new Pending(7, legacy));
            peer.Bus.Emit(new Decision(legacy, true, ""));
            peer.Bus.Emit(new Decision(legacy, true, ""));
        }
        Check(owner.Opens == 0 && helper.Opens == 2 && helper.LastHome == T2 && helper.Sent.Count == 1,
            "walker's tools for friend's hook, no forwarded action or driver UI");
        helper.Show(PortableScreen.Anchor, 17);
        Check(helper.Reads == 1 && helper.Module.PortablePreview?.Cursor == null,
            "invalid or missing native cursor hit stays in preview");
        helper.Show(PortableScreen.Anchor, 17, NearTree.World);
        Check(helper.Module.PortablePreview?.Cursor == NearTree.World && helper.Reads == 1,
            "stock cursor is observable, never confirmed by Hill Crew");
        helper.Show(PortableScreen.Gameplay);
        helper.Advance(5000);
        Check(helper.Opens == 2 && !helper.Module.PortableUiActive && helper.Log.Count == 0,
            "cancellation and unchanged readback never imply a placement or a retry");
        helper.Bus.Emit(NearTree);
        Check(helper.Module.Preview?.CanClip == true, "cancelled tool keeps the hook available for trees");

        helper.Press();
        helper.Show(PortableScreen.Anchor, 17);
        helper.Stock = helper.Stock with { Available = 1 };
        helper.Show(PortableScreen.Gameplay);
        Check(helper.Log.Exists(s => s.Contains("1 of 2")) && !helper.Log.Exists(s => s.Contains("confirmed")),
            "inventory alone is not a successful placement");
        helper.Stock = helper.Stock with { AnchorId = 91, AnchorWorld = NearTree.World };
        helper.Advance(200);
        Check(helper.Log.Exists(s => s.Contains("Registered anchor 91")) && helper.Opens == 3,
            "late registration observed without a second menu call");
        helper.Press();
        helper.Show(PortableScreen.Anchor, 17);
        helper.Stock = helper.Stock with { AnchorWorld = NearSocket.World };
        int prior = helper.Log.Count;
        helper.Show(PortableScreen.Gameplay);
        Check(helper.Log.Count == prior + 1 && helper.Log[^1].Contains("Registered anchor 91"),
            "an updated anchor needs no assumed charge or different ID");
        helper.Advance(200);
        Check(helper.Log.Count == prior + 1, "stable readback produces no repeated messages");

        helper.Press();
        helper.ReadFailure = true;
        helper.Show(PortableScreen.Anchor, 17);
        Check(helper.Module.PortableUiActive, "optional inventory failure leaves native UI in charge");
        helper.Show(PortableScreen.Gameplay);
        helper.ReadFailure = false;
        helper.Press();
        helper.Show(PortableScreen.OtherPlacement);
        helper.Show(PortableScreen.Gameplay);
        Check(!helper.Module.PortableUiActive && helper.Opens == 6, "other tools still belong to the game");

        helper.Press();
        helper.Show(PortableScreen.Anchor, 17);
        helper.Bus.Forget(T2);
        helper.Press();
        Check(!helper.Module.PortableUiActive && helper.Opens == 7, "lost vehicle retires UI observations");
        helper.Bus.Track(T2, helper);
        helper.Walk();
        helper.Show(PortableScreen.Gameplay);
        helper.Press();
        helper.Advance(5000);
        Check(!helper.Module.PortableUiActive && helper.Opens == 8 && helper.Log[^1].Contains("did not open"),
            "missing screen times out without retry");
        helper.OpenFailure = true;
        helper.Press();
        helper.Press();
        Check(helper.Opens == 9 && !helper.Module.PortableUiActive, "ambiguous menu call never replayed");
        helper.Bus.Restart(helper.Bus.Current with { Epoch = 2 }, "new scene");
        helper.OpenFailure = false;
        helper.Bus.Track(T2, helper);
        helper.Walk();
        helper.Press();
        Check(helper.Opens == 10 && helper.Module.PortableUiActive, "fresh session permits a new key press");

        // Replay the observed stock cancel and subsequent single-item placement
        // with synthetic IDs. Other inventories and replacement rules can vary.
        using var trial = new ToolField(2) { Stock = new PortableStock(2, 1, 1, 0, default) };
        trial.Walk();
        trial.Carry();
        trial.Press();
        trial.Show(PortableScreen.Tools);
        trial.Show(PortableScreen.Anchor, 17, A1.World);
        trial.Show(PortableScreen.Gameplay);
        trial.Advance(200);
        Check(trial.Reads >= 2 && trial.Log.Count == 0 && !trial.Module.PortableUiActive &&
            trial.Stock == new PortableStock(2, 1, 1, 0, default),
            "cancel leaves one available, one equipped and no registered anchor");
        trial.Press();
        trial.Show(PortableScreen.Tools);
        trial.Show(PortableScreen.Anchor, 17, A1.World);
        trial.Show(PortableScreen.Gameplay);
        trial.Stock = new PortableStock(2, 1, 0, 82, A1.World);
        trial.Advance(200);
        Check(trial.Log.Count == 1 && trial.Log[0].Contains("0 of 1") && trial.Log[0].Contains("Registered anchor 82") &&
            trial.Opens == 2 && trial.Sent.Count == 1 && trial.Sent[0].Kind == ActionKind.TakeHook,
            "stock confirmation observed after close, without another crew action");
        trial.Point = A1 with { Kind = TargetKind.Portable, ObjectId = 82 };
        trial.Bus.Emit(NearTree);
        trial.Bus.Emit(new Input(ActionKind.Clip, true));
        trial.Bus.Emit(new Input(ActionKind.Clip, false));
        Check(trial.Sent.Count == 2 && trial.Sent[1] == new Intent(ActionKind.Clip, T1, Target: trial.Point.At(1)) &&
            trial.Opens == 2 && trial.Stock == new PortableStock(2, 1, 0, 82, A1.World),
            "clip the carried friend's hook to the registered point without another tool action or charge");

        NativePlacement();
    }

    private sealed class ToolField : IHookPort, IPortablePort, IDisposable
    {
        internal readonly CrewBus Bus;
        internal readonly HookModule Module = new();
        internal readonly List<string> Log = new();
        internal readonly List<Intent> Sent = new();
        internal PortableStock Stock = new(2, 2, 2, 0, default);
        internal HookAnchor Point = A1;
        internal int Opens, Reads;
        internal Truck LastHome;
        internal bool OpenFailure, ReadFailure;
        private PortableView view = new(PortableScreen.Gameplay);

        public ToolField(int me)
        {
            Bus = new CrewBus(new Frame(1, me, me == 1, 0, .016f), (_, s) => Log.Add(s));
            Bus.Register<IHookPort>(this);
            Bus.Register<IPortablePort>(this);
            Bus.Track(T1, this);
            Bus.Track(T2, this);
            Bus.On<Intent>(Sent.Add);
            Module.Bind(Bus);
            Bus.Emit(new TruckView(T1, 1, default, 0));
            Bus.Emit(new CrewState(me, Mode.Driving, me == 1 ? T1 : T2, me == 1 ? T1 : T2, 0, default));
        }

        internal void Walk() => Bus.Emit(new CrewState(2, Mode.Walking, T2, default, -1, NearSocket.World));
        internal void Hold() => Bus.Emit(new Input(ActionKind.Plant, true));
        internal void Press() { Hold(); Bus.Emit(new Input(ActionKind.Plant, false)); }
        internal void Carry()
        {
            Bus.Emit(NearSocket);
            Bus.Emit(new Input(ActionKind.TakeHook, true));
            Bus.Emit(new Input(ActionKind.TakeHook, false));
            Bus.Emit(new Decision(new Request(1, 2, 1, Sent[^1]), true, ""));
            Bus.Emit(NearTree);
        }

        internal void Show(PortableScreen screen, uint? item = null, Vec? cursor = null)
        {
            view = new PortableView(screen, item, cursor);
            Advance(16);
        }

        internal void Advance(long delta)
        {
            Bus.Post(Bus.Current.Epoch, NearTree);
            Bus.Advance(Bus.Current with { NowMs = Bus.Current.NowMs + delta });
        }

        public IReadOnlyList<HookSocket> Sockets(int player) => new[] { S1 };
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => new[] { Point };
        public void Show(HookLine line) { }
        public void Hide(int player) { }
        public bool OpenTools(Truck home)
        {
            ++Opens;
            LastHome = home;
            if (OpenFailure) throw new MissingMemberException();
            return true;
        }
        public PortableView Observe(Truck home) => view;
        public bool ReadStock(Truck home, uint itemId, out PortableStock value)
        {
            ++Reads;
            if (ReadFailure) throw new MissingMemberException();
            value = Stock;
            return itemId == 17 && home == T2;
        }
        public void Dispose() { Module.Dispose(); Bus.Dispose(); }
    }
}
