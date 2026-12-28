using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Hands;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

// Minimal signatures for the private projected runtime. Deliberately isolated
// from the other suites. No copied assets, loader dependency or game process.
namespace UnityEngine
{
    public readonly record struct Vector3(float x, float y, float z);
    public readonly record struct Vector2(float x, float y);
    public readonly record struct Quaternion(float x, float y, float z, float w);
    public readonly record struct Color(float r, float g, float b, float a);
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Point }
    public enum LineTextureMode { Tile }
    public class Object
    {
        public static readonly HashSet<Object> Alive = new();
        protected Object() => Alive.Add(this);
        public static implicit operator bool(Object obj) => Alive.Contains(obj);
        public static void Destroy(Object o)
        {
            if (o is GameObject owner)
            {
                foreach (var child in owner.transform.Children) Destroy(child);
                foreach (var part in owner.Components) Destroy(part);
            }
            Alive.Remove(o);
        }
    }
    public sealed class Texture2D : Object
    {
        public FilterMode filterMode;
        public readonly Color[,] pixels;
        public Texture2D(int w, int h, TextureFormat format, bool mip) => pixels = new Color[w, h];
        public void SetPixel(int x, int y, Color c) => pixels[x, y] = c;
        public void Apply(bool update, bool unreadable) { }
    }
    public sealed class Shader
    {
        public static Shader Find(string name) => new();
        public bool isSupported => true;
    }
    public sealed class Material : Object
    {
        public Material(Shader shader) { }
        public Texture2D mainTexture;
        public Vector2 mainTextureScale;
        public Color color;
    }
    public sealed class ProjectedArray<T>
    {
        public readonly T[] Values;
        public ProjectedArray(T[] values) => Values = values;
    }
    public sealed class Mesh : Object
    {
        public ProjectedArray<Vector3> vertices { get; set; }
        public ProjectedArray<Vector2> uv { get; set; }
        public ProjectedArray<int> triangles { get; set; }
        public void RecalculateNormals()
        {
            if (vertices.Values.Length != uv.Values.Length || triangles.Values.Length == 0)
                throw new Exception("Incomplete upload");
        }
        public void RecalculateBounds() { }
    }
    public sealed class MeshFilter : Object { public Mesh sharedMesh; }
    public sealed class MeshRenderer : Object { public Material sharedMaterial; }
    public sealed class LineRenderer : Object
    {
        public bool enabled = true, useWorldSpace, generateLightingData;
        public int positionCount, numCornerVertices, numCapVertices;
        public float startWidth, endWidth;
        public Material sharedMaterial;
        public LineTextureMode textureMode;
        public readonly Vector3[] Path = new Vector3[13];
        public void SetPosition(int i, Vector3 v) => Path[i] = v;
    }
    public sealed class Transform
    {
        public GameObject owner;
        public Vector3 position, localPosition;
        public Quaternion rotation, localRotation;
        public readonly List<GameObject> Children = new();
        public void SetParent(Transform parent, bool keepWorld) => parent.Children.Add(owner);
        public void SetPositionAndRotation(Vector3 v, Quaternion q) { position = v; rotation = q; }
    }
    public sealed class GameObject : Object
    {
        public readonly string name;
        public readonly Transform transform = new();
        public readonly List<Object> Components = new();
        public GameObject(string title) { name = title; transform.owner = this; }
        public Object AddComponent(Type t)
        {
            var instance = (Object)Activator.CreateInstance(t);
            Components.Add(instance);
            return instance;
        }
        public void SetActive(bool value) { }
    }
}

internal static class Projection
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("Projected equipment: " + message);
    }

    public static void Main()
    {
        int checks = HandTests.Run();
        Replay(7);
        Replay(9);
        Console.WriteLine($"PASS {checks} equipment checks at 30, 60 and 120 fps and projected mesh lifecycle");
    }

    private static void Replay(int player)
    {
        Require(UnityEngine.Object.Alive.Count == 0, "replay leaked a Unity object");
        static T[] All<T>() => UnityEngine.Object.Alive.OfType<T>().ToArray();
        static Vector3 Key(string name) => All<GameObject>().Single(o => o.name == "HillCrew " + name)
            .transform.localPosition;
        using var bus = new CrewBus(new Frame(2, 7, false, 1000, .02f),
            (area, text) => throw new Exception(area + " " + text));
        using var equipment = new Equipment(bus);
        bus.Register(equipment);
        var renderer = new HookRenderer(bus);
        var truck = new Truck(4, 1);
        bool partner = player != bus.Current.Me;
        if (partner) bus.Emit(new CrewState(bus.Current.Me, Mode.Driving, truck, truck, 0, default));
        var pose = new Pose(player, default, 0, 0, false);
        var hint = new HookLine(new Hand(player, new(1, 1, 1)), new(truck, 1, new(0, .3f, 0), 14), default, HookProblem.NoAnchor);
        var grip = new Vec(.22f, 1.328f, .45f);
        var rotation = System.Numerics.Quaternion.Identity;
        uint sequence = 0;
        void Act(ActionKind action, uint cable = 0)
        {
            var intent = new Intent(action, truck, Cable: cable);
            if (partner || action is ActionKind.TakeHook or ActionKind.Clip)
                bus.Emit(new Decision(new Request(2, player, ++sequence, intent), true, ""));
            else bus.Emit(intent);
        }
        void Wait(int frames)
        {
            for (int n = 0; n < frames; n++)
            {
                bus.Advance(bus.Current with { NowMs = bus.Current.NowMs + 20 });
                var p = equipment.Prepare(pose, !partner, 0, false);
                equipment.Display(player, grip, rotation, p.ThumbPad, p.IndexPad);
            }
        }
        void CheckHook()
        {
            var body = All<GameObject>().Single(o => o.name == "HillCrew Hook").transform;
            var gate = All<GameObject>().Single(o => o.name == "HillCrew Gate");
            var cable = All<LineRenderer>().Single();
            Require(All<MeshRenderer>().Length == 2 && body.Children.Single() == gate &&
                gate.transform.localPosition == new Vector3(-.086f, -.058f, 0), "one hook with one pinned latch");
            Require(body.position == new Vector3(grip.X, grip.Y, grip.Z), "hook left the glove");
            // Measure against the actual uploaded hook transform. Reading the
            // equipment solver again would miss a one-frame stale placement.
            var q = body.rotation;
            var offset = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(-.168f, -.019f, 0),
                new System.Numerics.Quaternion(q.x, q.y, q.z, q.w));
            var end = cable.Path[^1];
            Require(cable.enabled && cable.positionCount == 13 && cable.Path[0] == new Vector3(0, .3f, 0) &&
                MathF.Abs(end.x - grip.X - offset.X) < .0001f && MathF.Abs(end.y - grip.Y - offset.Y) < .0001f &&
                MathF.Abs(end.z - grip.Z - offset.Z) < .0001f, "line pins miss the moving rope eye");
        }
        Wait(1);
        Act(ActionKind.TakeHook);
        renderer.Show(hint);
        CheckHook(); // pickup reaches the glove before the next walking pose
        pose = pose with { Carrying = true };
        Wait(2);
        renderer.Hide(player);
        Wait(4); // Guest trace, cancel entered 79 ms before the host confirmation.
        Require(All<LineRenderer>().Length == 0 && All<MeshRenderer>().Length == 0 &&
            !equipment.CarryGrip(player, out _, out _), "stale carry pose revived a cancelled hook");
        pose = pose with { Carrying = false };
        Wait(2);
        Act(ActionKind.TakeHook);
        renderer.Show(hint);
        pose = pose with { Carrying = true };
        Wait(1);
        var line = All<LineRenderer>().Single();
        Require(line.generateLightingData, "braided line shading");
        for (int tick = 0; tick < 32; tick++)
        {
            bool near = tick is >= 6 and < 22;
            equipment.ShowHook(player, near);
            grip = grip with { X = .24f + .01f * tick, Y = 1.3f - .015f * tick };
            rotation = System.Numerics.Quaternion.CreateFromYawPitchRoll(.035f * tick, .04f * tick, .15f);
            pose = pose with { Crouched = tick >= 11 };
            Wait(1);
            renderer.Show(hint);
            CheckHook();
            float z = All<GameObject>().Single(o => o.name == "HillCrew Gate").transform.localRotation.z;
            if (tick == 7) Require(z is > 0 and < .4f, "latch failed to move progressively");
            if (tick == 17) Require(z > .4f, "latch did not swing inward");
            if (tick == 29) Require(z == 0, "spring did not close the gate");
        }
        // Match both observed endpoints while the partner moves and turns.
        if (partner)
        {
            pose = pose with { Position = new(1.48f, 0, 1), Yaw = 90 };
            grip = new(1.86f, 1.18f, .8f);
            rotation = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, MathF.PI / 2);
            Wait(1);
            renderer.Show(hint);
            CheckHook();
        }
        Act(ActionKind.Clip);
        bus.Emit(new WinchReadback(truck, 8, true, 3, 0, false, false));
        renderer.Hide(player);
        pose = pose with { Carrying = false };
        Wait(20);
        Require(!line.enabled && All<LineRenderer>().Length == 0 && All<MeshRenderer>().Length == 6, "handoff");
        Act(ActionKind.ReelIn, 8);
        Wait(10);
        Require(Key("In").z == .004f && Key("Out").z == 0, "IN");
        Act(ActionKind.PayOut, 8);
        Wait(12);
        Require(Key("Out").z == .004f && Key("In").z == 0, "OUT");
        Act(ActionKind.Detach, 8);
        Wait(10);
        Require(Key("Trigger").z == -.004f && Key("Latch").z == .004f && Key("Out").z == 0,
            "release paddle pinched between thumb and index");
        if (partner)
        {
            bus.Emit(new WinchReadback(truck, 0, false, 0, 0, false, false));
            Wait(30);
            Require(All<MeshRenderer>().Length == 0, "partner remote did not stow");
        }
        renderer.Clear();
        bus.Emit(new Reset(3, "travel"));
        Require(UnityEngine.Object.Alive.Count == 0, "reset leaked a Unity object");
    }
}
