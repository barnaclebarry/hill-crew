#nullable enable
using System;
using System.Collections.Generic;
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
                view.Emit(glove);
                Check(hooks.Preview?.CanClip == true && hooks.Preview?.Target == target,
                    "empty stock cache still shows the surveyed colliderless tree");
                view.Emit(new Input(ActionKind.Clip,true));
                Check(requests.Count == 2 && requests[1] == clip && system.Selected == 0,
                    "walker requests the stock tree without selecting on a proxy");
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
            Check(system.Selected == 0 && system.Committed == 0, "no partial selections on rejection");
            Check(Issue(request) && ReferenceEquals(system.SelectedPoint,tree) && !Issue(request) &&
                system.Selected == 1 && system.Committed == 1, "one owner selection with the actual stock candidate");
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
}

namespace Il2Cpp
{
    public static class TerrainTreeManagerConfig
    {
        public enum TreeProperties { None, Winchable }
    }

    public sealed class TerrainTreeManager
    {
        public static TerrainTreeManager? Instance { get; set; }
        public readonly List<AnchorPoint> Trees = new();
        public void GetCloseTrees(ref List<AnchorPoint> points, Vector3 from, float radius, float vertical,
            TerrainTreeManagerConfig.TreeProperties filter, float minDot, Vector3 forward)
        {
            if (points.Count != 0 || from != default || radius != 10 || vertical != 20 ||
                filter != TerrainTreeManagerConfig.TreeProperties.Winchable || minDot != -1 ||
                forward != new Vector3(1,0,0)) throw new InvalidOperationException("Wrong tree query");
            points.AddRange(Trees);
        }
    }
}
