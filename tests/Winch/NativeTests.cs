using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.V1;
using HillCrew.Winch;
using UnityEngine;

// Type name only. The adapter builds a fresh aim vector via Host.Live at runtime.
namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z);
    internal static class Physics
    {
        internal static object? Obstacle;
        public static bool Linecast(Vector3 from, Vector3 to, out object hit)
        {
            hit = new { collider = Obstacle };
            return Obstacle != null;
        }
    }
}

namespace Il2Cpp
{
    internal sealed class MapNetworkManager
    {
        public static MapNetworkManager Instance { get; } = new();
        public Dictionary<int, object> PlayerRefToPortableWinchAnchorNetworkObject { get; } = new();
    }
}

namespace HillCrew.Tests.Winch
{
    internal static partial class Program
    {
        private readonly record struct Flag(bool State)
        {
            public static implicit operator bool(Flag value) => value.State;
        }

        // A synthetic projection can satisfy Uses<bool>(WinchIsAttached) while exposing
        // a numeric Value. The implicit conversion is the only Boolean contract here.
        private readonly record struct ProjectedFlag(int Value)
        {
            public static implicit operator bool(ProjectedFlag flag) => flag.Value != 0;
        }

        private readonly struct NumericOnly
        {
            public readonly int Value;
            public NumericOnly(int value) => Value = value;
        }

        private sealed record Transform(Vector3 position);
        private sealed record Body(Vector3 position, int Instance = 38, bool isKinematic = true)
        {
            public int GetInstanceID() => Instance;
        }
        private sealed record AnchorBody(Body Rigidbody, object Object);
        private readonly record struct Compressed(float X, float Y, float Z);
        private sealed record Anchor(Vector3 Position, bool IsRigidbody = false)
        {
            public object? Collider { get; set; } = new();
        }

        private sealed class SystemProjection
        {
            public bool WinchIsAttached;
            public float RopeLength = 10;
            public float MaxRopeLength = 20;
            public float MaxWinchRange = 30;
            public float NormalizedTension { get; set; } = .3f;
            public Flag IsStalled = new(false), IsSlipping = new(true);
            public Compressed WinchAttachPointInCar = new(0,1,0), WinchAnchorPoint = new(0,1,8);
            public bool IsStaticAnchor = true;
            public string WinchState = "AttachedToStaticObject";
            public AnchorBody? WinchedMovableObjectRigidbody;
            public int MountId = 19;
            public int GetInstanceID() => MountId;
            public Body? carRigidbody = new(new(0,0,0));
            public static Vector3 ToLocal(Body body, Vector3 at) =>
                new(at.x - body.position.x, at.y - body.position.y, at.z - body.position.z);
            public static Vector3 ToWorld(Body body, Vector3 local) =>
                new(body.position.x + local.x, body.position.y + local.y, body.position.z + local.z);
            public int ExpectedSlot;
            public Transform[] CarWinchPoints = { new(new(0,1,0)), new(new(0,1,-2)) };
            public List<Anchor> WorldAnchorPoints = new() { new(new(0,1,8)) };
            public bool InRange = true;
            public int Refreshes, Committed, Detached;
            public int UpdatePotentialAnchorPoints(Transform socket, bool stock, Vector3 forward)
            {
                if (socket == CarWinchPoints[0] && !stock && forward == new Vector3(0,0,1)) Refreshes++;
                return 0;
            }
            public bool IsAnchorInRange(Anchor anchor, Vector3 origin) =>
                InRange && WorldAnchorPoints.Contains(anchor) && origin == CarWinchPoints[ExpectedSlot].position;
            public void AttachToAnchorPoint(Anchor anchor, Vector3 local)
            {
                Check(carRigidbody != null && local == ToLocal(carRigidbody,CarWinchPoints[ExpectedSlot].position),
                    "one-based stock slot in the car rigidbody's local space");
                Check(ReferenceEquals(anchor,WorldAnchorPoints[0]), "owner's exact native candidate");
                Committed++;
            }
            public void DetachOwnWinch() => Detached++;
        }

        private struct Bits
        {
            public int Word;
            public bool IsSet(int bit) => (Word & 1 << bit) != 0;
            public void Set(int bit, bool value)
            {
                if (value) Word |= 1 << bit;
                else Word &= ~(1 << bit);
            }
        }

        // Synthetic non-contiguous enum values exercise name-based mapping.
        private struct NetworkInputData
        {
            public enum VehicleButtons { AttachAndPullWinch = 13, ExtendWinch = 24, ReleaseWinch = 2 }
            public Bits Buttons;
            public float Steering, Throttle;
        }

        private static void NativeTests()
        {
            var system = new SystemProjection();
            var port = new NativeWinchPort(t => t == T1 ? system : null);
            Check(!port.TryRead(T2, out _), "unresolved truck");
            Check(port.TryRead(T1, out var start) && start == free, "native detached");
            var parked = new { WinchIsAttached = new ProjectedFlag(0) };
            var projected = new NativeWinchPort(_ => parked);
            Check(!parked.WinchIsAttached && projected.TryRead(T1, out var idle) && idle == free,
                "numeric Value must not hide an implicit false WinchIsAttached on a detached truck");
            var loadedProjection = new
            {
                WinchIsAttached = new ProjectedFlag(1), RopeLength = 8f, NormalizedTension = .4f,
                IsStalled = (object)new ProjectedFlag(1), IsSlipping = new ProjectedFlag(0),
                WinchAttachPointInCar = new Compressed(0,1,0), WinchAnchorPoint = new Compressed(0,1,8)
            };
            var typed = new NativeWinchPort(_ => loadedProjection);
            Check(typed.TryRead(T1, out var flags) && flags.Attached && flags.Stalled && !flags.Slipping,
                "implicit Boolean conversion applies to attached and motor flags");
            CableIdentity();
            ClipReadback();
            ManualIdentity();
            foreach (int number in new[] { 0, 1 })
            {
                var numeric = loadedProjection with { IsStalled = new NumericOnly(number) };
                Check(!new NativeWinchPort(_ => numeric).TryRead(T1, out _),
                    "numeric field alone cannot establish a motor flag");
            }
            Check(!port.TryClip(T1,scenery with { Socket = 0 }) && !port.TryClip(T1,scenery with { Socket = 3 }),
                "invalid sockets");
            Check(!port.TryClip(T1,scenery with { World = new Vec(float.NaN,0,0) }), "invalid coordinates");
            Check(!port.TryClip(T1,scenery with { World = new Vec(0,1,9) }), "no scenery substitution");
            system.WorldAnchorPoints.Add(new(new(0,1,8.15f)));
            Check(!port.TryClip(T1,scenery),"ambiguous trees");
            system.WorldAnchorPoints.RemoveAt(1);
            system.WorldAnchorPoints[0] = new(new(0,1,8),true);
            Check(!port.TryClip(T1,scenery), "dynamic body refused");
            system.WorldAnchorPoints[0] = new(new(0,1,8));
            system.WorldAnchorPoints[0].Collider = null;
            Check(!port.TryClip(T1,scenery), "despawned scenery collider");
            system.WorldAnchorPoints[0].Collider = new();
            system.InRange = false;
            Check(!port.TryClip(T1,scenery), "stock range rejected");
            system.InRange = true;
            Physics.Obstacle = new object();
            Check(!port.TryClip(T1,scenery), "manual selection checks the socket path without a carrying hand");
            Physics.Obstacle = null;
            system.MaxRopeLength = 6;
            Check(!port.TryClip(T1,scenery),"rope limit rejected");
            system.MaxRopeLength = float.NaN;
            Check(!port.TryClip(T1,scenery),"invalid rope limit cannot fall through to vehicle range");
            system.MaxRopeLength = 0;
            system.MaxWinchRange = 0;
            Check(!port.TryClip(T1,scenery),"zero range without other limits");
            system.MaxWinchRange = 30;
            Check(Live.FreeWinchRange(system) == 30, "unspooled rope uses configured stock range");
            system.MaxRopeLength = 20;
            var ground = scenery with { Kind = TargetKind.Portable, ObjectId = 15 };
            Check(!port.TryClip(T1,ground), "unknown portable identity");
            var other = new NativeWinchPort(_ => system, _ => 16);
            Check(!other.TryClip(T1,ground) && !other.TryClip(T1,scenery), "portable cannot impersonate scenery or another anchor");
            system.carRigidbody = null;
            Check(!port.TryClip(T1,scenery), "missing body cannot produce a local socket");
            system.carRigidbody = new Body(new(float.NaN,0,0));
            Check(!port.TryClip(T1,scenery), "invalid local socket cannot reach the game");
            system.carRigidbody = new Body(new(0,0,0));
            Check(system.Committed == 0, "rejections issued no stock attach");
            system.MaxRopeLength = 0;
            Check(port.TryClip(T1,scenery) && system.Refreshes > 0 && system.Committed == 1, "stock attach with unit fallback and zero new entries");
            Check(!port.TryClip(T1,scenery) && system.Committed == 1, "repeat while stock attachment is outstanding");
            system.MaxRopeLength = 20;
            Check(port.TryRead(T1,out var stillFree) && stillFree == free, "no invented confirmation");
            system.WinchIsAttached = true;
            Check(port.TryRead(T1,out var loaded) && loaded.Cable != 0 && loaded.Attached && loaded.Slipping &&
                !loaded.Stalled && loaded.LengthM == 10 && loaded.NormalizedTension == .3f, "native readback including flags");
            Check(!port.TryClip(T1,scenery), "no double clip");
            system.RopeLength = 9;
            Check(port.TryRead(T1,out var moving) && moving == loaded with { LengthM = 9 }, "motion retains identity");
            system.WinchAnchorPoint = new(0,1,10);
            Check(!port.TryDetach(T1,loaded.Cable) && system.Detached == 0, "changed endpoint prevents stale release");
            Check(port.TryRead(T1,out var replaced) && replaced.Cable != loaded.Cable, "changed endpoint new identity");
            Check(port.TryDetach(T1,replaced.Cable) && system.Detached == 0, "reserve the release without predicting a local detach");
            Check(!port.TryDetach(T1,replaced.Cable) && system.Detached == 0, "release cannot replay while still attached");
            Check(port.TryRead(T1,out var pending) && pending == replaced, "await stock release");
            system.WinchIsAttached = false;
            Check(port.TryRead(T1,out var detached) && detached == free, "real detached state");
            system.WinchIsAttached = true;
            Check(port.TryRead(T1,out var later) && later.Cable != replaced.Cable, "same endpoint after detach new ID");
            system.NormalizedTension = float.PositiveInfinity;
            Check(!port.TryRead(T1,out _), "invalid load refused");
            system.NormalizedTension = .4f;
            Check(port.TryRead(T1,out var recovered) && recovered.Cable != later.Cable, "read gap retires cable identity");

            using var driver = new Peer(1,port);
            Control ctrl = new(T1,recovered.Cable,13,2);
            driver.Bus.Emit(ctrl);
            driver.Bus.Emit(new DriveWinch(T1,recovered.Cable,13,Direction.In,1400));
            var input = new NetworkInputData { Steering = -.7f, Throttle = .9f, Buttons = new Bits { Word = 0x201 } };
            NetworkInputData Merge(NetworkInputData sample)
            {
                object boxed = sample;
                driver.D.MergeNative(T1,boxed,1050);
                return (NetworkInputData)boxed;
            }
            var merged = Merge(input);
            Check(merged.Buttons.Word == (0x201 | 1 << 13) && merged.Steering == -.7f && merged.Throttle == .9f,
                "native struct retains driver axes and unrelated bits");
            driver.Bus.Emit(new DriveWinch(T1,recovered.Cable,13,Direction.Out,1500));
            Check(Merge(input).Buttons.Word == (0x201 | 1 << 24), "extend projected by name");
            var releaseSample = input;
            releaseSample.Buttons.Set(2,true);
            Check(Merge(releaseSample).Buttons.Word == 0x205 && driver.Sent.Last().Kind == ActionKind.Revoke,
                "stock ReleaseWinch overrides");
            driver.Bus.Emit(ctrl with { Grant = 14 });
            driver.Bus.Emit(new DriveWinch(T1,recovered.Cable,14,Direction.In,1500));
            driver.D.MergeNative(T1,new object(),1100);
            Check(driver.Sent.Last().Ref == 14 && Merge(input).Buttons.Word == 0x201, "unknown buttons revert to driver");
            driver.Bus.Emit(ctrl with { Grant = 15 });
            driver.Bus.Emit(new DriveWinch(T1,recovered.Cable,15,Direction.In,1500));
            system.WinchIsAttached = false;
            Check(Merge(input).Buttons.Word == 0x201 && driver.Sent.Last().Ref == 15, "loss between frame and tick");
            SoloReturn();
        }

        // Synthetic owner projections. A stock endpoint is compressed and car-local or
        // world-fixed. The walking target tolerance does not identify a live cable.
        private static void CableIdentity()
        {
            var rig = new SystemProjection { WinchIsAttached = true };
            var port = new NativeWinchPort(t => t == T1 ? rig : null);
            Check(!port.TryDetach(T1,1) && rig.Detached == 0, "detach requires a previously observed cable");
            Check(port.TryRead(T1,out var old), "attached stock cable");
            rig.WinchAttachPointInCar = new(.1f,1,0);
            Check(!port.TryDetach(T1,old.Cable) && port.TryRead(T1,out var shifted) && shifted.Cable != old.Cable,
                "changed socket inside walking tolerance retires prior cable");
            Check(port.TryRead(T1,out old), "read back current socket");
            rig.WinchAnchorPoint = new(0,1,8.1f);
            Check(!port.TryDetach(T1,old.Cable), "changed stock anchor inside walking tolerance retires prior cable");
            Check(port.TryRead(T1,out old), "read back current anchor");
            rig.IsStaticAnchor = false;
            Check(!port.TryDetach(T1,old.Cable), "a moving attachment cannot inherit the previous fixed cable");
            Check(port.TryRead(T1,out old), "observe changed attachment");
            rig.MountId++;
            Check(!port.TryDetach(T1,old.Cable), "same coordinates on another winch component");
            Check(port.TryRead(T1,out old), "observe replacement mount");
            rig.WinchAnchorPoint = new(float.NaN,1,8);
            Check(!port.TryDetach(T1,old.Cable) && !port.TryRead(T1,out _), "invalid endpoint is a read gap");
            rig.WinchAnchorPoint = new(0,1,8.1f);
            Check(port.TryRead(T1,out var recovered) && recovered.Cable != old.Cable && rig.Detached == 0,
                "no stale release through endpoint loss");
            rig.RopeLength = float.NaN;
            Check(!port.TryDetach(T1,recovered.Cable), "release rechecks load");
            rig.RopeLength = 10;
            Check(!port.TryDetach(T1,recovered.Cable) && rig.Detached == 0,
                "a failed detach read retires identity even without a frame sample");
        }

        private static void ManualIdentity()
        {
            void Probe(float shift, bool portable, bool expected, bool overlap = false, uint reference = 1)
            {
                var rig = new SystemProjection();
                var at = new Vector3(shift,1,8);
                var target = portable ? scenery with { Kind = TargetKind.Portable, ObjectId = 92 } : scenery;
                rig.WorldAnchorPoints[0] = new Anchor(at, portable)
                {
                    Collider = portable ? new { attachedRigidbody = new Body(at) } : new object()
                };
                if (overlap) rig.WorldAnchorPoints.Add(new Anchor(new Vector3(.15f,1,8)));
                var port = new NativeWinchPort(_ => rig, _ => portable ? 92u : null);
                var request = new Request(1,2,1,new Intent(ActionKind.Clip,T1,Target: target,Ref: reference));
                Check(Live.Call(port,"TryClip",request) is bool issued && issued == expected &&
                    rig.Committed == (expected ? 1 : 0),
                    $"owner point precision for {target.Kind}, shift {shift}, overlap {overlap}, Ref {reference}");
            }
            Probe(0,false,true);
            Probe(.12f,false,false);
            Probe(.0001f,false,false);
            Probe(.12f,false,true,reference: 0);
            Probe(.0008f,true,true);
            Probe(.0021f,true,false);
            Probe(0,false,false,overlap: true);
            Probe(0,true,false,overlap: true);
        }

        // The projection in this file models a fixed collider. Terrain trees
        // come from the colliderless stock manager in tests/Hooks.
        private static Target scenery => tree with { Kind = TargetKind.World };

        private static void ClipReadback()
        {
            static bool Matches(NativeWinchPort port, uint cable) =>
                Live.Call(port,"MatchesClip",T1,cable) is true;

            void Observe(Action<SystemProjection> change, bool expected, string label)
            {
                var rig = new SystemProjection { carRigidbody = new Body(new(8,0,-3)) };
                var port = new NativeWinchPort(_ => rig);
                Check(port.TryClip(T1,scenery) && !Matches(port,1), "selection alone cannot confirm a clip");
                rig.WinchAttachPointInCar = new(-8,1,3);
                rig.WinchIsAttached = true;
                change(rig);
                Check(port.TryRead(T1,out var actual) && actual.Attached &&
                    Matches(port,actual.Cable) == expected && !Matches(port,actual.Cable+1), label);
                rig.WinchIsAttached = false;
                Check(port.TryRead(T1,out _) && !Matches(port,actual.Cable), "detachment retires the clip");
                rig.WinchIsAttached = rig.IsStaticAnchor = true;
                rig.WinchAttachPointInCar = new(-8,1,3);
                rig.WinchAnchorPoint = new(0,1,8);
                Check(port.TryRead(T1,out var next) && !Matches(port,next.Cable),
                    "later attachment cannot confirm a previous selection");
            }
            Observe(_ => {}, true, "stock fixed attachment matches rigidbody-local socket");
            Observe(r => r.WinchAnchorPoint = new(.12f,1,8), true, "compressed readback keeps its independent tolerance");
            Observe(r => r.WinchAttachPointInCar = new(0,1,0), false, "world socket cannot masquerade as car-local");
            Observe(r => r.WinchAnchorPoint = new(0,1,8.3f), false, "wrong stock anchor");
            Observe(r => r.IsStaticAnchor = false, false, "moving stock attachment does not confirm a scenery");
            Observe(r => r.MountId++, false, "changed stock component before attachment");
            PortableReadback();
        }

        // Stock build 27598189. The collider sits at the hook. The cable
        // references the network root at ground level, 0.943 m lower.
        // Coordinates translated to put the rear socket at the origin.
        private static void PortableReadback()
        {
            var registry = Il2Cpp.MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject;
            var target = new Target(2, TargetKind.Portable, new Vec(-8.7686f,.37609f,-2.03356f), 92);
            var hook = new Body(new(target.World.X,target.World.Y,target.World.Z), 46);
            var body = new Body(new(-8.7686f,-.56691f,-2.03356f), 47);
            static object Registered(uint id) => new { IsValid = true, Id = new { Raw = id } };
            void Observe(Action<SystemProjection,AnchorBody> change, bool expected, string label, bool swapBody = false)
            {
                var mount = new AnchorBody(body, Registered(target.ObjectId));
                registry[2] = mount.Object;
                var rig = new SystemProjection { ExpectedSlot = 1, carRigidbody = new(new(0,-.486f,1.87f)) };
                rig.CarWinchPoints[1] = new(default);
                rig.WorldAnchorPoints[0] = new Anchor(hook.position, true)
                    { Collider = new { attachedRigidbody = hook } };
                var port = new NativeWinchPort(_ => rig, _ => 92);
                Check(port.TryClip(T1,target) && rig.Committed == 1, "registered stock portable issued once");
                rig.WorldAnchorPoints.Clear();
                rig.WinchIsAttached = true;
                rig.IsStaticAnchor = false;
                rig.WinchState = "AttachedToMovableObject";
                rig.WinchedMovableObjectRigidbody = mount;
                rig.WinchAttachPointInCar = new(0,.48632812f,-1.8701172f);
                rig.WinchAnchorPoint = new(0,.9433594f,0);
                rig.RopeLength = 9.009129f;
                change(rig,mount);
                bool read = port.TryRead(T1,out var attached);
                Check(read && attached.Attached && attached.Cable != 0 &&
                    (Live.Call(port,"MatchesClip",T1,attached.Cable) is true) == expected,label);
                if (expected)
                {
                    Check(attached.LengthM == rig.RopeLength && port.TryRead(T1,out var again) &&
                        again.Cable == attached.Cable, "portable stays matched after the menu cache clears");
                    if (swapBody)
                        rig.WinchedMovableObjectRigidbody = mount with { Rigidbody = body with { Instance = 48 } };
                    else registry.Clear();
                    Check(port.TryRead(T1,out var changed) && changed.Cable != attached.Cable &&
                        Live.Call(port,"MatchesClip",T1,changed.Cable) is false,
                        "losing registration or replacing the root invalidates the active cable");
                }
                registry.Clear();
            }
            Observe((_,_) => {}, true, "distinct registered root resolves the body-local endpoint to the hook");
            Observe((r,m) => r.WinchedMovableObjectRigidbody = m with { Rigidbody = body with {} }, true,
                "a fresh managed wrapper for the same live body retains identity", swapBody: true);
            Observe((_,_) => registry.Clear(), false, "unregistered portable");
            Observe((r,m) => r.WinchedMovableObjectRigidbody = m with { Object = Registered(92) }, false,
                "matching ID on a different network object");
            Observe((r,m) =>
            {
                registry[2] = Registered(93);
                r.WinchedMovableObjectRigidbody = m with { Object = registry[2] };
            }, false, "same spot occupied by a new registered anchor");
            Observe((r,m) => r.WinchedMovableObjectRigidbody = m with { Rigidbody = hook },
                false, "using the child collider body instead of the ground root projects to the wrong point");
            Observe((r,m) => r.WinchedMovableObjectRigidbody = m with { Rigidbody = body with { isKinematic = false } },
                false, "loose body");
            Observe((r,_) => r.WinchState = "AttachedToPlayerCar", false, "wrong stock attachment kind");
            Observe((r,_) => r.WinchAnchorPoint = new(0,.543f,0), false, "anchor offset mismatch after ToWorld");
            Observe((r,_) => r.WinchAnchorPoint = new(target.World.X,target.World.Y,target.World.Z), false,
                "a body-local anchor cannot use the world endpoint verbatim");
            Observe((r,_) =>
            {
                r.IsStaticAnchor = true;
                r.WinchState = "AttachedToStaticObject";
                r.WinchAnchorPoint = new(target.World.X,target.World.Y,target.World.Z);
            }, false, "an unrelated static cable cannot confirm a portable");
        }

        private static void SoloReturn()
        {
            var port = new Port();
            using var bus = new CrewBus(new Frame(1,1,true,1000,0));
            bus.Register<IWinchPort>(port);
            using var net = new NetworkModule();
            using var d = new WinchModule();
            net.Bind(bus);
            d.Bind(bus);
            CrewState current = default;
            bus.On<CrewState>(s => current = s);
            bus.Emit(new TruckView(T1,1,default,0));
            bus.Advance(bus.Current);
            bus.Emit(new ExitCheck(T1,0,true,new Vec(1,0,0)));
            bus.Emit(new Intent(ActionKind.Exit,T1));
            Check(current.Mode == Mode.Walking, "solo on foot");
            bus.Emit(new Input(ActionKind.ReelIn,true));
            Check(d.MergeInput(T1,7,default,1001) == pull, "solo operation");
            bus.Emit(new Intent(ActionKind.ReturnHome,T1));
            Check(current.Mode == Mode.Driving && d.MergeInput(T1,7,default,1002) == default &&
                d.MergeInput(T1,7,pay,1003) == pay && port.Releases == 0, "solo re-entry, attached and stock controls restored");
        }
    }
}
