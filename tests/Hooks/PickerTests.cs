#nullable enable
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.V1;
using HillCrew.Winch;
using Il2Cpp;
using UnityEngine;

internal static partial class Program
{
    // Same slot number on two parked trucks. Both have stock anchors farther
    // than hand reach. Only the owner of the selected truck may use its mount.
    private static void Picker()
    {
        PickerCarry();
        PickerChanges();
        foreach (int walker in new[] { 1, 2 })
        foreach (int driver in new[] { 1, 2 })
        {
            var selected = driver == 1 ? T1 : T2;
            var home = walker == 1 ? T1 : T2;
            var front = new Transform { position = new(0, 1, 0) };
            var tree = new AnchorPoint { Position = new(-8, 1, 0) };
            var other = new AnchorPoint { Position = new(3, 1, 0) };
            var rig = new VehicleWinchSystem { CarWinchPoints = new Transform?[] { null, front } };
            var neighbour = new VehicleWinchSystem
            {
                CarWinchPoints = new Transform?[] { null, new() { position = new(.5f, 1, 0) } }
            };
            rig.WorldAnchorPoints.Add(other);
            rig.WorldAnchorPoints.Add(tree);
            neighbour.WorldAnchorPoints.Add(new AnchorPoint { Position = tree.Position });
            CrewBus Side(int me, HookModule hooks, WinchModule winch)
            {
                var bus = new CrewBus(new Frame(7, me, me == 1, 100, .016f));
                bus.Track(T1, selected == T1 ? rig : neighbour);
                bus.Track(T2, selected == T2 ? rig : neighbour);
                winch.Bind(bus);
                hooks.Bind(bus);
                bus.Emit(new TruckView(T1, 1, default, 0));
                bus.Emit(new TruckView(T2, 2, default, 0));
                bus.Emit(new CrewState(walker, Mode.Walking, home, home, -1, default));
                bus.Emit(NearSocket with { Player = walker });
                return bus;
            }
            using var hooks = new HookModule();
            using var winch = new WinchModule();
            using var bus = Side(walker, hooks, winch);
            using var observer = new HookModule();
            using var remote = new WinchModule();
            using var peer = Side(3 - walker, observer, remote);
            var sent = new List<Intent>();
            bus.On<Intent>(sent.Add);
            var uses = new List<Intent>();
            hooks.CollectUses(uses);
            Check(uses.Count == 2 && uses.All(x => x.Kind == ActionKind.TakeHook),
                "E offers both reachable sockets for aim ranking");
            var sockets = new List<HookSocket>();
            hooks.CollectSockets(sockets);
            var socket = sockets.Single(s => s.Truck == selected);
            Check(sockets.Count == 2 && socket.Index == 2 && hooks.SelectSocket(socket),
                "Q preserves the truck and original slot");
            var choices = new List<Intent>();
            hooks.CollectTargets(choices);
            var clip = choices.Single(x => x.Target.World.X < 0);
            Check(choices.Count == 2 && clip.Truck == selected && clip.Ref == 1 && clip.Target.Socket == 2 &&
                clip.Kind == ActionKind.Clip && neighbour.Updates == 0,
                "full range over stock points, even behind the walker, without refreshing the other truck");
            hooks.CancelSelection();
            Check(!hooks.SelectTarget(clip) && sent.Count == 0 && hooks.SelectSocket(socket),
                "cancellation is local and leaves no outstanding action");
            choices.Clear();
            hooks.CollectTargets(choices);
            Check(hooks.SelectTarget(clip) && !hooks.SelectTarget(clip) && sent.SequenceEqual(new[] { clip }) &&
                !hooks.Carrying && hooks.Awaiting && rig.Committed == 0,
                "confirm once, Q release cannot dispatch, request is not attachment");
            var decision = new Decision(new Request(7, walker, 1, clip), true, "");
            bus.Emit(decision);
            Check(rig.Committed == (walker == driver ? 1 : 0), "a borrower cannot write the owner's cable");
            peer.Emit(decision);
            peer.Emit(decision);
            bus.Emit(decision);
            Check(rig.Committed == 1 && rig.IssuedAnchor == tree && neighbour.Committed == 0 && hooks.Awaiting,
                "driver committed the selected native point once, waiting for stock endpoints");
            rig.WinchIsAttached = true;
            rig.WinchAttachPointInCar = front.position;
            rig.WinchAnchorPoint = tree.Position;
            var owner = walker == driver ? bus : peer;
            WinchReadback cable = default;
            owner.On<WinchReadback>(x => { if (x.Truck == selected) cable = x; });
            owner.Advance(owner.Current with { NowMs = 300 });
            if (walker != driver) bus.Emit(cable);
            Check(cable.Attached && cable.Cable != 0 && !hooks.Awaiting,
                "live owner cable retires the pending manual request");
        }
    }

    private sealed class PickerPort : IHookPort
    {
        public readonly List<HookSocket> Slots = new() { S1, S1 with { Truck = T2, World = NearSocket.World } };
        public readonly List<HookAnchor> Points = new() { A1 };
        public IReadOnlyList<HookSocket> Sockets(int player) => Slots;
        public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => Points;
        public void Show(HookLine line) { }
        public void Hide(int player) { }
    }

    private static CrewBus PickerBus(HookModule hooks, PickerPort port, List<Intent> sent)
    {
        var bus = new CrewBus(new Frame(1,2,false,0,.016f));
        bus.Register<IHookPort>(port);
        hooks.Bind(bus);
        bus.On<Intent>(sent.Add);
        bus.Track(T1,port);
        bus.Track(T2,port);
        bus.Emit(new TruckView(T1,1,default,0));
        bus.Emit(new TruckView(T2,2,default,0));
        bus.Emit(new CrewState(2,Mode.Walking,T2,T2,-1,default));
        bus.Emit(NearSocket);
        return bus;
    }

    private static void PickerCarry()
    {
        var port = new PickerPort();
        var sent = new List<Intent>();
        using var hooks = new HookModule();
        using var bus = PickerBus(hooks, port, sent);
        var uses = new List<Intent>();
        hooks.CollectUses(uses);
        var take = uses.Single(i => i.Truck == T1);
        port.Slots.RemoveAt(0);
        Check(!hooks.Use(take) && sent.Count == 0, "lost E socket cannot fall through to the closer truck");
        port.Slots.Add(S1);
        Check(hooks.Use(take) && sent.SequenceEqual(new[] { take }) && !hooks.Use(take),
            "E can choose a farther aimed truck exactly once");
        bus.Emit(new Decision(new Request(1,2,1,take),true,""));
        port.Slots[1] = S1 with { CanTake = false };
        port.Slots.Add(S1 with { Index = 2 });
        var slots = new List<HookSocket>();
        hooks.CollectSockets(slots);
        uses.Clear();
        hooks.CollectUses(uses);
        Check(uses.Count == 0 && hooks.Carrying && slots.Count == 1 && slots[0].Truck == T1 &&
            slots[0].Index == 1 && hooks.SelectSocket(slots[0]),
            "a reserved pickup still offers exactly the held socket on Q, physical E keeps hand reach");
        hooks.CollectTargets(uses);
        var q = uses.Single();
        hooks.CancelSelection();
        Check(hooks.Carrying && sent.Count == 1 && !hooks.Use(q), "cancel Q keeps the physical carry");
        bus.Emit(NearTree);
        port.Points.Add(A1 with { World = NearTree.World });
        uses.Clear();
        hooks.CollectUses(uses);
        var clip = uses.Single(i => i.Target == A1.At(1));
        port.Points.RemoveAt(0);
        Check(uses.Count == 2 && !hooks.Use(clip) && sent.Count == 1,
            "E does not substitute the closest tree for a vanished aimed tree");
        port.Points.Add(A1);
        Check(hooks.Use(clip) && sent[1].Ref == 0 && sent[1] == clip,
            "E requests the farther aimed point only while the hand can reach");
        bus.Emit(new Decision(new Request(1,2,2,clip),false,"lost point"));
        bus.Emit(NearSocket);
        Check(hooks.SelectSocket(slots[0]), "return to the same carried socket after refusal");
        uses.Clear();
        hooks.CollectTargets(uses);
        Check(hooks.SelectTarget(q) && sent[2] == q && q.Ref == 1 && hooks.Carrying,
            "manual ranged selection uses the same line and waits for a cable");
    }

    private static void PickerChanges()
    {
        var port = new PickerPort();
        var sent = new List<Intent>();
        using var hooks = new HookModule();
        using var bus = PickerBus(hooks, port, sent);
        var choices = new List<Intent>();
        var portable = A1 with { Kind = TargetKind.Portable, ObjectId = 91 };
        var target = new Intent(ActionKind.Clip, T1, Target: portable.At(1), Ref: 1);
        void Open()
        {
            port.Points.Clear();
            port.Points.Add(portable);
            choices.Clear();
            Check(hooks.SelectSocket(S1), "choose a free truck");
            hooks.CollectTargets(choices);
            Check(choices.SequenceEqual(new[] { target }), "show the registered point");
        }
        foreach (var changed in new[]
        {
            portable with { ObjectId = 0 }, portable with { ObjectId = 92 }, portable with { World = new(8.04f,1,1) },
            portable with { Clear = false }, portable with { InNativeRange = false }, portable with { World = new(float.NaN,1,1) },
            portable with { World = new(11,1,1) }, A1
        })
        {
            Open();
            port.Points[0] = changed;
            Check(!hooks.SelectTarget(target) && !hooks.Awaiting && sent.Count == 0,
                "unknown, replaced, moved, obstructed or out-of-range point");
        }
        Open();
        port.Points.Add(A1);
        Check(!hooks.SelectTarget(target), "a second endpoint makes the readback ambiguous");
        Open();
        port.Points.Clear();
        Check(!hooks.SelectTarget(target), "the target was deleted after display");
        Open();
        port.Slots[0] = S1 with { CanSelect = false };
        Check(!hooks.SelectTarget(target), "driver opened stock selection");
        port.Slots[0] = S1;
        Open();
        Check(!hooks.SelectTarget(target with { Truck = T2 }), "cannot substitute the same slot on the home truck");
        Open();
        port.Points[0] = portable with { World = new(8.0008f,1,1) };
        Check(hooks.SelectTarget(target) && sent.Count == 1 && sent[0] == target, "submillimetre projection drift retains the original request");
        bus.Emit(new Decision(new Request(1,2,1,target),false,"busy"));
        Open();
        bus.Forget(T1);
        Check(hooks.SelectedSocket == null && !hooks.SelectTarget(target), "truck loss retires the open picker");
        bus.Track(T1,port);
        Open();
        bus.Emit(new TruckView(T1 with { Generation = 2 },1,default,0));
        Check(!hooks.SelectTarget(target) && !hooks.SelectSocket(S1), "truck generation changed");
    }
}
