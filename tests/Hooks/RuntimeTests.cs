#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;
using HillCrew.Host;
using HillCrew.Hooks;
using UnityEngine;

internal static partial class Program
{
    private readonly record struct ProjectedFlag(int Value)
    {
        public static implicit operator bool(ProjectedFlag flag) => flag.Value != 0;
    }

    private readonly struct NumericOnly
    {
        public readonly int Value;
        public NumericOnly(int value) => Value = value;
    }

    private static void TestRuntime()
    {
        var outgoing = new List<Intent>();
        var messages = new List<string>();
        using var bus = new CrewBus(new Frame(1, 2, false, 0, .016f), (_, s) => messages.Add(s));
        var winch = new Il2Cpp.VehicleWinchSystem();
        var socket = new Transform { position = new Vector3(0, 1, 0) };
        winch.CarWinchPoints = new Transform?[] { null, socket };
        var anchor = new Il2Cpp.AnchorPoint { Position = new Vector3(8, 1, 1) };
        winch.WorldAnchorPoints.Add(anchor);
        bus.Track(T1, winch);
        using var module = new HookModule();
        module.Bind(bus);
        bus.On<Intent>(outgoing.Add);
        void Press(ActionKind k)
        {
            bus.Emit(new Input(k, true));
            bus.Emit(new Input(k, false));
        }
        bus.Emit(new TruckView(T1, 1, default, 0));
        bus.Emit(new CrewState(2, Mode.Walking, T2, default, -1, default));
        bus.Emit(NearSocket);
        bus.Advance(bus.Current with { NowMs = 1 });
        int Ropes() => GameObject.All.Count(g => g.Line?.Positions.Length == 13 &&
            g.Line.Positions[0] == socket.position);
        Check(module.Pickup?.Index == 2 && module.Pickup?.MaxRange == 10 && Ropes() == 0, "unfiltered index before pickup");
        module.Highlight(null);
        Check(GameObject.All.Count == 0, "aimed door suppresses the nearest hook marker");
        module.Highlight(new Intent(ActionKind.TakeHook, T1, Target: module.Pickup!.Value.Pickup));
        Check(Ropes() == 0, "aiming alone never spawns a cable");
        Press(ActionKind.TakeHook);
        Check(outgoing.Count == 1 && outgoing[0].Target.Socket == 2, "native pickup intent");
        bus.Emit(new Decision(new Request(1, 2, 1, outgoing[0]), true, ""));
        Check(module.Pickup == null && module.Preview?.CanClip == false && winch.Updates == 1, "stock query");
        Check(GameObject.All.Count == 1 && GameObject.All[0].Line?.Positions.Length == 13, "one slack line");
        bus.Emit(NearTree);
        Check(module.Preview?.CanClip == true && GameObject.All.Count == 1, "carried rope alone while no clip is highlighted");
        module.Highlight(new Intent(ActionKind.Clip, T1, Target: module.Preview!.Value.Target));
        Check(Ropes() == 1, "one cable while highlighting a stock target");
        var rope = GameObject.All[0].Line!;
        Check(rope.Positions[0] == socket.position && rope.Positions[^1] == new Vector3(7.5f, 1, 1), "line follows rendered hand");
        Physics.Blocker = new Collider();
        module.Highlight(null);
        Press(ActionKind.Clip);
        Check(outgoing.Count == 1 && module.Preview?.Problem == HookProblem.Obstructed && GameObject.All.Count == 1, "obstruction");
        Physics.Blocker = anchor.Collider;
        winch.InRange = false;
        Press(ActionKind.Clip);
        Check(outgoing.Count == 1 && module.Preview?.Problem == HookProblem.BeyondCable, "native range");
        winch.InRange = true;
        anchor.IsRigidbody = true;
        Press(ActionKind.Clip);
        Check(outgoing.Count == 1 && module.Preview?.Problem == HookProblem.NoAnchor, "dynamic target excluded");
        anchor.IsRigidbody = new ProjectedFlag(0);
        bus.Emit(NearTree);
        Check(module.Preview?.CanClip == true, "implicit false allows a static anchor despite numeric Value");
        anchor.IsRigidbody = new ProjectedFlag(1);
        bus.Emit(NearTree);
        Check(module.Preview?.Problem == HookProblem.NoAnchor, "implicit true excludes a dynamic anchor");
        foreach (int number in new[] { 0, 1 })
        {
            anchor.IsRigidbody = new NumericOnly(number);
            bus.Emit(NearTree);
            Check(module.Preview?.Problem == HookProblem.NoAnchor, "numeric field alone cannot establish a static anchor");
        }
        anchor.IsRigidbody = false;
        bus.Advance(bus.Current with { NowMs = 150 });
        Check(winch.Updates == 2 && module.Preview?.CanClip == true, "throttled refresh");
        winch.CanRefresh = false;
        bus.Advance(bus.Current with { NowMs = 300 });
        Press(ActionKind.Clip);
        Check(outgoing.Count == 1 && module.Preview?.CanClip == false, "failed refresh rejects stale anchor list");
        winch.CanRefresh = true;
        Press(ActionKind.Clip);
        Check(outgoing.Count == 2 && outgoing[1].Target == A1.At(2) with { Kind = TargetKind.World }, "hitting the selected stock scenery collider allowed");
        bus.Emit(new Decision(new Request(1, 2, 2, outgoing[1]), true, ""));
        // The native vehicle can render its cable before the message for the
        // operator arrives. A busy preview alone is not an attachment.
        winch.ManualPointSelectionState = "SelectingWorldWinchPoint";
        bus.Emit(NearTree);
        Check(Ropes() == 1, "a busy menu alone leaves the hook in the hand");
        winch.ManualPointSelectionState = "None";
        winch.WinchIsAttached = true;
        module.Highlight(outgoing[1]); // Retained preview from before the native change.
        Check(Ropes() == 0, "a stale highlight cannot redraw a loose rope over the native cable");
        bus.Emit(NearTree);
        Check(Ropes() == 0, "hide loose line on stock attachment before the bus catches up");
        winch.WinchIsAttached = false;
        bus.Emit(NearTree);
        Check(Ropes() == 1 && outgoing.Count == 2, "a reverted stock prediction restores the carry without a second clip");
        winch.WinchIsAttached = true;
        bus.Emit(NearTree);
        Check(outgoing.Count == 2 && module.Preview != null, "busy socket cannot cancel a pending confirmation");
        bus.Emit(new WinchReadback(T1, 1, true, 8, 0, false, false));
        Check(module.Preview == null && GameObject.All.Count == 0, "stock cable replaces all temporary lines");
        bus.Restart(bus.Current with { Epoch = 2 }, "scene");
        Check(Material.Alive == 0 && GameObject.All.Count == 0, "scene cleanup");
        Check(messages.Count == 0, "no binding errors");
        Physics.Blocker = null;
    }
}

// Small API doubles in the test executable only. The shipping project only includes src/.
namespace Il2Cpp
{
    public readonly record struct NetworkFlag(bool Value)
    {
        public static implicit operator NetworkFlag(bool value) => new(value);
    }
    public sealed class VehicleWinchSystem
    {
        public NetworkFlag WinchIsAttached { get; set; }
        public float MaxWinchRange = 12, MaxRopeLength = 10;
        public float verticalTolerance = 20;
        public string ManualPointSelectionState = "None";
        public bool WinchPointsDisabled, awaitingWinchAttachment;
        public bool IsStaticAnchor = true, IsStalled, IsSlipping;
        public float NormalizedTension = .1f, RopeLength = 2.45f;
        public Vector3 WinchAttachPointInCar, WinchAnchorPoint;
        public string? WinchState;
        public TowPlayer WinchedCarPlayerRef;
        public TowMount? WinchedMovableObjectRigidbody;
        public Transform carRigidbody = new();
        public int GetInstanceID() => 73;
        public static Vector3 ToLocal(Transform body, Vector3 world)
        {
            float x = world.x-body.position.x, y = world.y-body.position.y, z = world.z-body.position.z;
            if (body.Roll != 0)
                return body.Roll switch { 1 => new(y,-x,z), 2 => new(-x,-y,z), _ => new(-y,x,z) };
            return body.QuarterTurn ? new Vector3(-z,y,x) : new Vector3(x,y,z);
        }
        internal int ExpectedSlot = 1, Committed;
        internal AnchorPoint? IssuedAnchor;
        public Transform?[] CarWinchPoints { get; set; } = Array.Empty<Transform?>();
        public List<AnchorPoint> WorldAnchorPoints { get; } = new();
        internal int Updates;
        internal bool CanRefresh = true;
        internal bool InRange = true;
        public bool IsAnchorInRange(AnchorPoint candidate, Vector3 point) =>
            (WorldAnchorPoints.Contains(candidate) || TerrainTreeManager.Instance?.Trees.Contains(candidate) == true) &&
            point == CarWinchPoints[ExpectedSlot]!.position && InRange;
        public int UpdatePotentialAnchorPoints(Transform point, bool flag, Vector3 forward)
        {
            if (point != CarWinchPoints[ExpectedSlot] || flag || forward != new Vector3(1,0,0)) throw new InvalidOperationException();
            ++Updates;
            return CanRefresh ? 0 : -1;
        }
        // In the paired field trial the manual selection callbacks fired but
        // had no UI listener. The stock attach takes a rigidbody-local socket.
        public void AttachToAnchorPoint(AnchorPoint point, Vector3 local)
        {
            if (local != ToLocal(carRigidbody,CarWinchPoints[ExpectedSlot]!.position))
                throw new InvalidOperationException("Wrong stock winch socket");
            IssuedAnchor = point;
            Committed++;
        }
    }
    public sealed class AnchorPoint
    {
        public Vector3 Position { get; set; }
        public Collider? Collider { get; set; } = new();
        public object IsRigidbody { get; set; } = false;
    }
}

namespace UnityEngine
{
    public readonly record struct Vector3(float x, float y, float z);
    public readonly record struct Color(float r, float g, float b, float a);
    public class Object
    {
        public static void Destroy(Object o)
        {
            if (o is GameObject go) GameObject.All.Remove(go);
            if (o is Material) Material.Alive--;
        }
    }
    public sealed class Transform : Object
    {
        public Vector3 position { get; set; }
        public Vector3 forward => new(3,0,0);
        public int GetInstanceID() => GetHashCode();
        public bool QuarterTurn;
        public int Roll;
        public Transform? Display;
        public Transform transform => Display ?? this;
        public Vector3 InverseTransformPoint(Vector3 world) => Il2Cpp.VehicleWinchSystem.ToLocal(this, world);
        public Il2Cpp.CarWinchPoint? Marker;
        public object? GetComponent(Type type) => type == typeof(Il2Cpp.CarWinchPoint) ? Marker : null;
    }
    public sealed class Camera
    {
        public static Camera main { get; } = new();
        public Transform transform { get; } = new();
    }
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }
    public class Collider : Object
    {
        public bool isTrigger { get; set; }
        public object? attachedRigidbody { get; set; }
        public Transform? transform;
        public virtual object? GetComponent(Type type) => transform?.GetComponent(type);
    }
    public readonly record struct RaycastHit(Collider? collider, Vector3 point = default, Vector3 normal = default);
    public static class Physics
    {
        internal static Collider? Blocker;
        internal static Func<Vector3,Vector3,RaycastHit>? Contact;
        internal static Vector3? BlockFrom;
        internal static RaycastHit? Solid;
        public static bool Linecast(Vector3 a, Vector3 b, out RaycastHit hit, int mask, QueryTriggerInteraction triggers)
        {
            if (mask!=~(1<<2) || triggers!=QueryTriggerInteraction.Ignore)
                throw new InvalidOperationException("Wrong Unity obstruction query");
            hit=Solid ?? default;
            return hit.collider!=null;
        }
        public static bool Linecast(Vector3 a, Vector3 b, out RaycastHit hit)
        {
            hit = Contact?.Invoke(a,b) ?? new RaycastHit(BlockFrom == null || BlockFrom == a ? Blocker : null);
            return hit.collider != null;
        }
    }
    public sealed class Shader : Object
    {
        public static Shader Find(string name) => new();
    }
    public sealed class Material : Object
    {
        internal static int Alive;
        public Material(Shader shader) => ++Alive;
    }
    public sealed class GameObject : Object
    {
        internal static readonly List<GameObject> All = new();
        internal LineRenderer? Line;
        public GameObject(string name) => All.Add(this);
        public object AddComponent(Type type) => Line = new LineRenderer();
    }
    public sealed class LineRenderer : Object
    {
        internal Vector3[] Positions = Array.Empty<Vector3>();
        public bool useWorldSpace { get; set; }
        public int positionCount { set => Positions = new Vector3[value]; }
        public float startWidth { get; set; }
        public float endWidth { get; set; }
        public Color startColor { get; set; }
        public Color endColor { get; set; }
        public Material? sharedMaterial { get; set; }
        public void SetPosition(int index, Vector3 value) => Positions[index] = value;
    }
}
