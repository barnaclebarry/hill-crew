#nullable enable
using System;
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
    // Emerald Lake survey, build 27598189, first guest socket. The stock list
    // was empty. The tree manager supplied clear, in-range, colliderless anchors
    // at 2.45 m and 2.99 m. Coordinates here are relative to that socket.
    // Request, obstruction and readback variations below are synthetic.
    private static void StockTreeTargets()
    {
        UprightTrees();
        VehicleTargets();
        RegisteredBody();
        TurnAtTree();
        foreach (int driver in new[] { 1, 2 })
        {
            int walker = 3-driver;
            var system = new VehicleWinchSystem
            {
                ExpectedSlot = 0, MaxWinchRange = 10, MaxRopeLength = 0,
                CarWinchPoints = new Transform?[] { new() { position = new(0,0,0) } }
            };
            system.carRigidbody.position = new(0,-.436f,-2.13f);
            var tree = new AnchorPoint { Position = new(2.4476f,-.0862f,.1253f), Collider = null };
            var other = new AnchorPoint { Position = new(2.2937f,-.0462f,1.9114f), Collider = null };
            var forest = TerrainTreeManager.Instance = new();
            forest.Trees.Add(tree);
            forest.Trees.Add(other);
            forest.Stumps.Add(other);
            var take = new Intent(ActionKind.TakeHook,T1,Target: new Target(1,TargetKind.None,default));
            var target = new Target(1,TargetKind.Tree,Live.Position(tree.Position));
            var clip = new Intent(ActionKind.Clip,T1,Target: target);
            var glove = new Hand(walker,new Vec(1.6f,.15f,.1f));

            // Walker's view. The nearby fixed tree remains selectable without
            // populating the manual menu cache or inventing a physics object.
            using (var view = new CrewBus(new Frame(1,walker,walker==1,10,.016f)))
            using (var hooks = new HookModule())
            {
                view.Track(T1,system);
                hooks.Bind(view);
                var requests = new List<Intent>();
                view.On<Intent>(requests.Add);
                view.Emit(new TruckView(T1,driver,default,0));
                view.Emit(new CrewState(walker, Mode.Walking,T2,default,-1,default));
                view.Emit(new Hand(walker,default));
                view.Emit(new Input(ActionKind.TakeHook,true));
                Check(requests.Count == 1 && requests[0] == take, "unspooled socket pickup");
                view.Emit(new Decision(new Request(1,walker,1,take),true,""));
                var loose = new AnchorPoint { Position = tree.Position, IsRigidbody = true,
                    Collider = new Collider { attachedRigidbody = system.carRigidbody } };
                system.WorldAnchorPoints.Add(loose);
                view.Emit(glove);
                var hidden = new List<Intent>();
                hooks.CollectUses(hidden);
                hooks.CollectMarkers(hidden);
                Check(hidden.Count == 1 && hidden[0].Target.World == Live.Position(other.Position) &&
                    hooks.Preview?.CanClip == false && !hooks.Use(clip),
                    "unsupported raw duplicate suppresses just the overlapping tree");
                system.WorldAnchorPoints.Remove(loose);
                view.Emit(glove);
                Check(hooks.Preview?.CanClip == true && hooks.Preview?.Target == target,
                    "empty stock cache still shows the surveyed colliderless tree");
                Check(hooks.IsStump(target with { World = Live.Position(other.Position) }) && !hooks.IsStump(target),
                    "a stump is labelled only after a matching stock Stump query");
                // Another truck claims and releases the target between frames.
                // Same timestamp and socket, so waiting on the cache cannot pass.
                view.Track(T2,new VehicleWinchSystem());
                view.Emit(new TruckView(T2,walker,new Vec(3,0,0),0));
                var again = new List<Intent>();
                int updates=system.Updates;
                forest.Trees.Remove(tree);
                view.Emit(new WinchReadback(T2,73,true,2,0,false,false));
                hooks.CollectMarkers(again);
                Check(!again.Contains(clip) && system.Updates>updates,"another cable invalidates occupied terrain immediately");
                foreach (var cut in new[]{true,false,true})
                {
                    if (cut) forest.Stumps.Add(tree); else forest.Stumps.Remove(tree);
                    forest.Trees.Add(tree);
                    view.Emit(new WinchReadback(T2,73,false,0,0,false,false));
                    again.Clear();
                    hooks.CollectMarkers(again);
                    Check(again.Contains(clip) && hooks.IsStump(target)==cut,
                        "released native tree or stump is reusable without waiting for refresh");
                    forest.Trees.Remove(tree);
                    view.Emit(new WinchReadback(T2,73,true,2,0,false,false));
                    again.Clear();
                    hooks.CollectUses(again);
                    Check(!again.Contains(clip),"loss of the Winchable flag suppresses hand offers on reuse");
                }
                forest.Stumps.Remove(tree);
                forest.Trees.Add(tree);
                view.Emit(new WinchReadback(T2,73,false,0,0,false,false));
                view.Emit(new TruckLost(T2));
                view.Emit(new Input(ActionKind.Clip,true));
                Check(requests.Count == 2 && requests[1] == clip && system.Committed == 0,
                    "walker requests the stock tree without attaching on a proxy");
                view.Emit(new Input(ActionKind.CancelHook,true));
                Check(hooks.Preview == null && GameObject.All.Count == 0, "cancel removes carried line and marker");
            }

            // Owner's view. Discover before HookModule.Bind, as the live host does.
            using var bus = new CrewBus(new Frame(1,driver,driver==1,20,.016f));
            bus.Track(T1,system);
            var port = (NativeWinchPort)Live.Call(typeof(NativeWinchPort),"Discover",bus);
            using var module = new HookModule();
            module.Bind(bus);
            if (bus.GetService(typeof(HookModule)) == null) bus.Register(module);
            bus.Emit(new TruckView(T1,driver,default,0));
            bus.Emit(new CrewState(walker,Mode.Walking,T2,default,-1,default));
            bus.Emit(new Hand(walker,default));
            bus.Emit(new Decision(new Request(1,walker,1,take),true,""));
            bus.Emit(glove);
            var request = new Request(1,walker,2,clip);
            bool Issue(Request r) => Live.Call(port,"TryClip",r) is true;
            Check(!Issue(request with { Sender = driver }) && !Issue(request with { Epoch = 2 }) &&
                !Issue(request with { Intent = clip with { Truck = T2 } }) &&
                !Issue(request with { Intent = clip with { Target = target with { Socket = 2 } } }),
                "wrong carrier, session, truck or socket");
            bus.Emit(new Hand(walker,default));
            Check(!Issue(request), "driver checks the current walker's reach");
            bus.Emit(glove);
            Physics.Blocker = new Collider();
            Physics.BlockFrom = default(Vector3);
            Check(!Issue(request), "socket sight blocked even with a clear hand");
            Physics.BlockFrom = new Vector3(glove.World.X,glove.World.Y,glove.World.Z);
            Check(!Issue(request), "hand sight blocked even with a clear socket");
            Physics.Blocker = null;
            Physics.BlockFrom = null;
            system.InRange = false;
            Check(!Issue(request), "driver respects the stock range verdict");
            system.InRange = true;
            system.ManualPointSelectionState = "SelectingWorldWinchPoint";
            Check(!Issue(request), "active manual selection belongs to the game");
            system.ManualPointSelectionState = "None";
            system.awaitingWinchAttachment = true;
            Check(!Issue(request), "stock attachment already pending");
            system.awaitingWinchAttachment = false;
            system.WinchPointsDisabled = true;
            Check(!Issue(request), "disabled stock points");
            system.WinchPointsDisabled = false;
            forest.Trees.Remove(tree);
            system.WorldAnchorPoints.Add(tree);
            Check(!Issue(request), "a stale cache entry with a lost collider cannot impersonate a tree");
            forest.Trees.Add(tree);
            var duplicate = new AnchorPoint { Position = tree.Position, Collider = null };
            forest.Trees.Add(duplicate);
            Check(!Issue(request), "two stock trees at the requested point");
            forest.Trees.Remove(duplicate);
            Check(system.Committed == 0, "no stock attach on rejection");
            Check(Issue(request) && ReferenceEquals(system.IssuedAnchor,tree) && !Issue(request) &&
                system.Committed == 1, "one owner attachment command with the actual stock candidate");
            Check(port.TryRead(T1,out var free) && !free.Attached, "command return cannot attach");
            system.WinchIsAttached = true;
            system.WinchAttachPointInCar = new(0,.436f,2.13f);
            system.WinchAnchorPoint = tree.Position;
            Check(port.TryRead(T1,out var attached) && attached.Attached &&
                Live.Call(port,"MatchesClip",T1,attached.Cable) is true, "confirmed driver socket and stock tree");
            bus.Emit(attached);
            Check(GameObject.All.Count == 0, "stock cable takes over the driver's preview");
            TerrainTreeManager.Instance = null;
        }
    }

    private sealed class PlacedBody
    {
        public bool isKinematic => true;
        public int GetInstanceID() => 54;
    }

    // Paired placement on build 27598189. A registered stock candidate at
    // 0.943 m above its replicated base reported IsRigidbody=true. Coordinates
    // are relative to the rear socket. No attach outcome is simulated here.
    private static void RegisteredBody()
    {
        var origin = new Transform();
        var winch = new VehicleWinchSystem
        {
            ExpectedSlot = 1, MaxWinchRange = 10, MaxRopeLength = 0,
            CarWinchPoints = new Transform?[] { null, origin }
        };
        var collider = new Collider { attachedRigidbody = new PlacedBody() };
        var anchor = new AnchorPoint
        {
            Position = new(5.4141f,.32346f,-7.97054f), Collider = collider,
            IsRigidbody = new ProjectedFlag(1)
        };
        winch.WorldAnchorPoints.Add(anchor);
        var target = new Target(2,TargetKind.Portable,new Vec(5.4138f,.32389f,-7.97005f),91u);
        uint? registered = null;
        uint? Lookup(object candidate) => ReferenceEquals(candidate,anchor) ? registered : 0;
        var owner = new NativeWinchPort(_ => winch,Lookup);
        bool Issue() => owner.TryClip(T1,target);
        Check(!Issue() && !owner.TryClip(T1,target with { Kind = TargetKind.Tree, ObjectId = 0 }),
            "unregistered loose body cannot become a tree or portable");
        registered = 0;
        Check(!Issue(), "unverified network body");
        registered = 92;
        Check(!Issue(), "replaced stock anchor at the same position");
        registered = target.ObjectId;
        collider.attachedRigidbody = null;
        Check(!Issue(), "registered candidate lost its rigidbody");
        collider.attachedRigidbody = new { Pointer = IntPtr.Zero };
        Check(!Issue(), "destroyed body is unavailable");
        collider.attachedRigidbody = new PlacedBody();
        anchor.Collider = null;
        Check(!Issue(), "registered candidate lost its collider");
        anchor.Collider = collider;
        winch.InRange = false;
        Check(!Issue(), "registered body still needs a positive stock range verdict");
        winch.InRange = true;
        var hand = new Hand(2,new Vec(5.4049f,.53845f,-8.09822f));
        var mount = new HookSocket(T1,2,default,10);
        var portType = Live.TypeOf("HillCrew.Hooks.NativeHookPort");
        HookLine Preview(Hand current)
        {
            var candidates = (System.Collections.IEnumerable)Live.Call(portType,"Candidates",winch,origin.position);
            object point = candidates.Cast<object>().Single();
            var result = Live.Call(portType,"Inspect",winch,point,origin.position,current,(Func<object,uint?>)Lookup,null);
            return HookPoints.Preview(current,mount,result is HookAnchor a ? new[] { a } : Array.Empty<HookAnchor>());
        }
        Physics.Blocker = new Collider();
        Physics.BlockFrom = new Vector3(hand.World.X,hand.World.Y,hand.World.Z);
        Check(Preview(hand).Problem == HookProblem.Obstructed, "registered portable still checks hand sight");
        Physics.BlockFrom = null;
        Physics.Blocker = collider;
        Check(Preview(hand).Target == target with { World = Live.Position(anchor.Position) } &&
            Preview(hand with { World = default }).Problem == HookProblem.OutOfReach,
            "portable preview uses the stock attach point and the live hand");
        Physics.Blocker = null;
        Check(winch.Committed == 0 && Issue() && winch.Committed == 1 && winch.IssuedAnchor == anchor,
            "only the original registered body and stock candidate reach the driver");
    }

    // Paired field run on build 27598189. Values relative to the driver's front
    // socket. Turning away moved the guest's hand from 0.62 m to 1.58 m from the
    // same tree. The decision timing and the second approach are synthetic.
    private static void TurnAtTree()
    {
        foreach (int walker in new[] { 1, 2 })
        {
            var winch = new VehicleWinchSystem
            {
                ExpectedSlot = 0, MaxWinchRange = 10, MaxRopeLength = 0,
                CarWinchPoints = new Transform?[] { new() }
            };
            winch.carRigidbody.position = new(0,-.436f,-2.13f);
            var tree = new AnchorPoint { Position = new(7.5823f,.30666f,.245f), Collider = null };
            TerrainTreeManager.Instance = new();
            TerrainTreeManager.Instance.Trees.Add(tree);
            var approach = new Hand(walker, new Vec(7.0633f,.64919f,.2467f));
            var turned = new Hand(walker, new Vec(6.0465f,.67164f,.35284f));
            var take = new Intent(ActionKind.TakeHook,T1,Target: new Target(1,TargetKind.None,default));
            var clip = new Intent(ActionKind.Clip,T1,Target: new Target(1,TargetKind.Tree,Live.Position(tree.Position)));
            using var bus = new CrewBus(new Frame(1,1,true,20,.016f));
            bus.Track(T1,winch);
            var port = (NativeWinchPort)Live.Call(typeof(NativeWinchPort),"Discover",bus);
            using var hooks = new HookModule();
            var sent = new List<Intent>();
            bus.On<Intent>(sent.Add);
            // In the production host WinchModule receives the decision first.
            bool issued = false;
            bus.On<Decision>(d =>
            {
                if (d.Accepted && d.Request.Intent.Kind == ActionKind.Clip)
                    issued = Live.Call(port,"TryClip",d.Request) is true;
            });
            hooks.Bind(bus);
            if (bus.GetService(typeof(HookModule)) == null) bus.Register(hooks);
            bus.Emit(new TruckView(T1,1,default,0));
            var home = walker == 1 ? T1 : T2;
            bus.Emit(new CrewState(walker,Mode.Walking,home,home,-1,default));
            bus.Emit(new Hand(walker,default));
            void Tap(ActionKind kind)
            {
                bus.Emit(new Input(kind,true));
                bus.Emit(new Input(kind,false));
            }
            if (walker == 1) Tap(ActionKind.TakeHook);
            bus.Emit(new Decision(new Request(1,walker,1,take),true,""));
            bus.Emit(approach);
            var first = new Request(1,walker,2,clip);
            if (walker == 1)
            {
                Check(hooks.Preview?.CanClip == true, "tree in reach before the turn");
                bus.Emit(turned);
                Tap(ActionKind.Clip);
                Check(hooks.Preview?.Problem == HookProblem.OutOfReach && sent.Count == 1,
                    "turning away invalidates the green preview before the press");
            }
            else
            {
                bus.Emit(turned);
                bus.Emit(new Decision(first,true,""));
                Check(!issued && winch.Committed == 0, "driver rechecks a turned hand before committing a delayed request");
            }
            bus.Emit(approach);
            Check(winch.Committed == 0, "returning to reach does not auto-clip");
            if (walker == 1) Tap(ActionKind.Clip);
            var retry = first with { Sequence = 3 };
            bus.Emit(new Decision(retry,true,""));
            bool Retained() => Live.Call(hooks,"TryClipHand",retry,null) is true;
            Check(issued && Retained() && winch.Committed == 1 && winch.IssuedAnchor == tree,
                "fresh press retains the actual hand through driver dispatch");
            // The successful paired trial quantized both endpoints by under
            // 1 mm and read the same 7.5925 m cable on the owner and walker.
            winch.WinchIsAttached = true;
            winch.RopeLength = 7.5925016f;
            winch.WinchAttachPointInCar = new(0,.43554688f,2.1298828f);
            winch.WinchAnchorPoint = new(7.5824f,.30628f,.24463f);
            Check(port.TryRead(T1,out var cable) && cable.LengthM == winch.RopeLength &&
                Live.Call(port,"MatchesClip",T1,cable.Cable) is true,
                "stock endpoint quantization preserves the selected tree");
            bus.Emit(cable);
            Check(!Retained() && GameObject.All.Count == 0, "confirmed cable retires both local and remote hands");
            TerrainTreeManager.Instance = null;
        }
    }
}

namespace Il2Cpp
{
    public static class TerrainTreeManagerConfig
    {
        public enum TreeProperties { None, Tree=2, Stump=8, Winchable=16 }
    }

    public sealed class TerrainTreeManager
    {
        public static TerrainTreeManager? Instance { get; set; }
        public readonly List<AnchorPoint> Trees = new(), Stumps = new(), Upright = new();
        public void GetCloseTrees(ref List<AnchorPoint> points, Vector3 from, float radius, float vertical,
            TerrainTreeManagerConfig.TreeProperties filter, float minDot, Vector3 forward)
        {
            // The observed unfiltered tree call is independent of the camera
            // vector used to refresh general winch candidates.
            if (points.Count != 0 || from != default || radius != 10 || vertical != 20 ||
                !float.IsNegativeInfinity(minDot) || forward != default)
                throw new InvalidOperationException("Wrong stock manual tree query");
            points.AddRange(filter switch
            {
                TerrainTreeManagerConfig.TreeProperties.Winchable => Trees,
                TerrainTreeManagerConfig.TreeProperties.Tree => Upright,
                TerrainTreeManagerConfig.TreeProperties.Stump => Stumps,
                _ => throw new InvalidOperationException("Unexpected tree filter")
            });
        }
    }
}
