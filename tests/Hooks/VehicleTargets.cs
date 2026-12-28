#nullable enable
using System.Collections.Generic;
using System.Linq;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;
using Il2Cpp;
using UnityEngine;

internal static partial class Program
{
    // Seated Emerald Lake, build 27598189. The #4 -> #3 stock buttons bound
    // (+.875, .438, 0) and (-.875, .438, 0), with Y compressed to .43847656.
    // Translations, quarter turns, races and invalid endpoints are synthetic.
    private static void VehicleTargets()
    {
        foreach (int driver in new[] { 1, 2 })
        foreach (bool manual in new[] { false, true })
        foreach (bool shiftedSlot in new[] { false, true })
        {
            int walker = 3-driver;
            var local = new Vec(-.875f,.438f,0);
            var start = new Transform { position = new(.875f,.438f,0) };
            var finish = new Transform { position = new(4.125f,.438f,0) };
            var rig = new VehicleWinchSystem { ExpectedSlot = 3, CarWinchPoints = new Transform?[] { null, null, null, start } };
            var far = new VehicleWinchSystem
            {
                WinchIsAttached = true,
                CarWinchPoints = new Transform?[] { null, null, finish }
            };
            far.carRigidbody.position = new(5,0,0);
            var obj = new TowObject(new(T2.NetworkId),new(walker),true);
            var marker = finish.Marker = new CarWinchPoint(finish, new(walker), obj);
            var col = new Collider { transform = finish, attachedRigidbody = far.carRigidbody };
            var point = new AnchorPoint { Collider = col, Position = finish.position, IsRigidbody = true };
            rig.WorldAnchorPoints.Add(point);
            using var hooks = new HookModule();
            using var bus = new CrewBus(new Frame(1,walker,walker==1,50,.016f));
            var requests = new List<Intent>();
            bus.Track(T1,rig);
            bus.Track(T2,far);
            hooks.Bind(bus);
            bus.On<Intent>(requests.Add);
            bus.Emit(new TruckView(T1,driver,default,0));
            bus.Emit(new TruckView(T2,walker,new Vec(5,0,0),0));
            bus.Emit(new CrewState(walker,Mode.Walking,T2,default,-1,default));
            bus.Emit(new Hand(walker,new Vec(1,1,0)));
            var choices = new List<Intent>();
            hooks.CollectMarkers(choices);
            Check(choices.Count == 1 && choices[0].Truck == T1 && choices[0].Target.Socket == 4,
                "nearby source circles, unavailable outgoing drum excluded");
            var take = choices.Single();
            choices.Clear();
            if (manual)
            {
                var sockets = new List<HookSocket>();
                hooks.CollectSockets(sockets);
                Check(hooks.SelectSocket(sockets.Single()),"manual source selection");
                hooks.CollectTargets(choices);
            }
            else
            {
                Check(hooks.Use(take),"hand pickup from visible circle");
                bus.Emit(new Decision(new Request(1,walker,1,take),true,""));
                hooks.CollectMarkers(choices);
            }
            var shown = choices.Single();
            var expected = new Target(4,TargetKind.Vehicle,Live.Position(finish.position))
            {
                Destination = T2, DestinationSocket = 3, DestinationLocal = local
            };
            Check(shown.Target == expected && shown.Ref == (manual ? 1u : 0u),
                "one incoming socket on a truck with an occupied outgoing winch");
            // The trigger and bumper are different colliders. Roll the actual
            // target in the fixture, not the camera, and check all four faces.
            var shell = new Collider { attachedRigidbody=far.carRigidbody };
            var wall = new Collider { attachedRigidbody=rig.carRigidbody };
            foreach (int roll in new[]{ 1, 2, 3, 0 })
            {
                far.carRigidbody.Roll=roll;
                var end=finish.position=point.Position=roll switch {
                    1 => new(4.562f,-.875f,0), 2 => new(5.875f,-.438f,0),
                    3 => new(5.438f,.875f,0), _ => new(4.125f,.438f,0) };
                void CheckFace(Collider hit, float gap, bool visible)
                {
                    Physics.Contact=(_,_)=>new RaycastHit(hit,new(end.x-gap,end.y,end.z));
                    // Read fresh output from both the manual and physical path.
                    var offered = new List<Intent>();
                    if (manual)
                    {
                        var all=new List<HookSocket>();
                        hooks.CollectSockets(all);
                        Check(hooks.SelectSocket(all.Single()),"clear previous picker cache");
                        hooks.CollectTargets(offered);
                    }
                    else hooks.CollectMarkers(offered);
                    Check(visible ? offered.Count==1 && offered[0].Target.World==Live.Position(end) &&
                        HookModule.SamePoint(expected,offered[0].Target) : offered.Count==0,
                        $"roll {roll} near shell only, gap {gap}, visible {visible}");
                }
                try
                {
                    CheckFace(shell, .72f, false);
                    CheckFace(wall, .01f, false);
                    CheckFace(shell, .12f, true);
                    // Emerald Lake 27598189, truck on its side. A remote
                    // BushesCollisionDetector trigger hit 1.052 m before
                    // socket 4. Repeat the test with a wall hiding behind it.
                    var foliage = new Collider { isTrigger=true };
                    Physics.Solid=null;
                    CheckFace(foliage, 1.052f, true);
                    Physics.Solid=new RaycastHit(wall,new(end.x-.58f,end.y,end.z));
                    CheckFace(foliage, 1.052f, false);
                    Physics.Solid=new RaycastHit(shell,new(end.x-.52f,end.y,end.z));
                    CheckFace(foliage, 1.052f, false);
                    Physics.Solid=new RaycastHit(shell,new(end.x-.11f,end.y,end.z));
                    CheckFace(foliage, 1.052f, true);
                }
                finally { Physics.Contact=null; Physics.Solid=null; }
            }
            if (!manual)
            {
                choices.Clear();
                hooks.CollectUses(choices);
                Check(choices.Count == 0 && !hooks.Use(shown),"distant circle is not an E offer");
            }
            // An unsupported loose body inside the owner's ambiguity radius
            // must suppress both the walking cue and a cached Q choice.
            var overlap = new AnchorPoint { Position = new(4.25f,.438f,0), IsRigidbody = true,
                Collider = new Collider { attachedRigidbody = far.carRigidbody } };
            rig.WorldAnchorPoints.Add(overlap);
            var owner = new NativeWinchPort(truck => truck == T1 ? rig : truck == T2 ? far : null);
            Check(!owner.TryClip(T1,expected), "owner refuses unsupported raw neighbour");
            choices.Clear();
            if (manual)
            {
                Check(!hooks.SelectTarget(shown), "cached Q choice is no longer unique");
                var sockets = new List<HookSocket>();
                hooks.CollectSockets(sockets);
                Check(hooks.SelectSocket(sockets.Single()), "source remains available");
                hooks.CollectTargets(choices);
                Check(choices.Count == 0, "ambiguous tow is not a Q option");
                rig.WorldAnchorPoints.Remove(overlap);
                Check(hooks.SelectSocket(sockets.Single()), "reselect after obstruction clears");
                hooks.CollectTargets(choices);
                Check(choices.Single() == shown, "Q recovers the original socket");
            }
            else
            {
                bus.Emit(new Hand(walker,new Vec(3.7f,1f,0)));
                hooks.CollectMarkers(choices);
                hooks.CollectUses(choices);
                Check(choices.Count == 0 && !hooks.Use(shown), "no E marker, offer or action for ambiguous tow");
                rig.WorldAnchorPoints.Remove(overlap);
                hooks.CollectUses(choices);
                Check(choices.Single() == shown, "E recovers the original socket");
            }
            far.carRigidbody.position = new(4,0,0);
            far.carRigidbody.QuarterTurn = true;
            finish.position = point.Position = new(4,.438f,.875f);
            var current = expected with { World = Live.Position(finish.position) };
            Check(HookModule.SamePoint(expected,current) &&
                !HookModule.SamePoint(expected,current with { DestinationSocket=4 }) &&
                !HookModule.SamePoint(expected,current with { Destination=T2 with {Generation=2} }),
                "rotation retains original socket without aliasing another slot or generation");
            if (!manual) bus.Emit(new Hand(walker,new Vec(3.7f,1f,0)));
            Check((manual ? hooks.SelectTarget(shown) : hooks.Use(shown)) && requests.Last().Target == current,
                "reproject to latest world pose on confirmation");

            var port = new NativeWinchPort(truck => truck == T1 ? rig : truck == T2 ? far : null);
            bool Issue(Target t) => port.TryClip(T1,t);
            Check(!Issue(expected with { Destination=T1 }) &&
                !Issue(expected with { Destination=T2 with { Generation=2 } }) &&
                !Issue(expected with { DestinationSocket=2 }) &&
                !Issue(expected with { DestinationLocal=new(.875f,.438f,0) }),
                "owner cannot substitute stale destination, self or different local socket");
            finish.Marker = marker with { OwningPlayerId = new(driver) };
            Check(!Issue(expected),"mismatched player refused");
            finish.Marker = marker;
            col.attachedRigidbody = rig.carRigidbody;
            Check(!Issue(expected),"foreign body refused");
            col.attachedRigidbody = far.carRigidbody;
            far.WinchPointsDisabled = true;
            Check(!Issue(expected),"disabled destination refused");
            far.WinchPointsDisabled = false;
            rig.WorldAnchorPoints.Add(point);
            Check(!Issue(expected),"duplicate destination refused");
            rig.WorldAnchorPoints.RemoveAt(1);
            Physics.Blocker = new Collider();
            Check(!Issue(expected),"solid obstacle blocks a truck socket");
            Physics.Blocker = col;
            Check(Issue(expected) && rig.Committed == 1 && rig.IssuedAnchor == point,
                "owner passes the actual fresh stock candidate, even after a turn");
            Physics.Blocker = null;

            rig.WinchState = "AttachedToOtherPlayer";
            rig.WinchIsAttached = true;
            rig.IsStaticAnchor = false;
            rig.WinchedCarPlayerRef = new(walker);
            rig.WinchedMovableObjectRigidbody = new TowMount(far.carRigidbody,obj);
            rig.WinchAttachPointInCar = new(.875f,.43847656f,0);
            rig.WinchAnchorPoint = new(-.875f,.43847656f,0);
            bool Matches(uint id) => Live.Call(port,"MatchesClip",T1,id) is true;
            Check(port.TryRead(T1,out var cable) && Matches(cable.Cable),"confirmed two local endpoints on the expected body");
            far.carRigidbody.QuarterTurn = false;
            far.carRigidbody.position = new(3,0,1);
            // The guest had 15.2 mm of visual lag at peak measured load.
            finish.position = point.Position = new(2.141f,.438f,1);
            rig.RopeLength -= .41f;
            Check(port.TryRead(T1,out var moved) && cable.Cable == moved.Cable && Matches(moved.Cable),
                "same cable after realignment and a shorter rope");
            // Steam 27598189. On the first stroke during a side roll the
            // source owner read a 46.7 mm difference in the physics frame
            // while the rendered socket stayed on the same local mount.
            finish.position = point.Position = new(2.1285068f,.4845831f,.9990911f);
            far.carRigidbody.Display = new Transform { position = new(3.0035f,.0466f,.99909f) };
            Check(port.TryRead(T1,out var rolling) && moved.Cable == rolling.Cable && Matches(rolling.Cable),
                "tipped truck keeps the loaded cable despite a physics vs display phase difference");
            if (shiftedSlot)
            {
                // The physics-space offset is zero here, but the slot has
                // actually moved relative to its parent. Reject that change.
                finish.position = point.Position = new(2.125f,.438f,1);
            }
            else if (manual) finish.Marker = null;
            else rig.WinchedCarPlayerRef = new(driver);
            Check(port.TryRead(T1,out var stale) && stale.Cable != moved.Cable && !Matches(stale.Cable) &&
                !port.TryDetach(T1,moved.Cable),"shifted socket, missing mount or replaced player revokes the old stroke and release");
        }
    }
}

namespace Il2Cpp
{
    public readonly record struct TowPlayer(int RawEncoded);
    public readonly record struct TowId(uint Raw);
    public sealed record TowObject(TowId Id, TowPlayer InputAuthority, bool IsValid);
    public sealed record TowMount(Transform Rigidbody, TowObject Object);
    public sealed record CarWinchPoint(Transform transform, TowPlayer OwningPlayerId, TowObject PlayerNetworkObject);
}
