#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Hooks;

// Temporary world-space line renderers. Never instantiate a collider, physics
// joint, native winch or tracked network object. Destroy only our own objects.
internal sealed class HookRenderer
{
    private readonly ICrew? bus;
    internal HookRenderer() { }
    internal HookRenderer(ICrew bus) => this.bus = bus;

    private sealed record Stroke(object Owner, object Renderer);
    private sealed class Rope
    {
        internal Stroke? Line;
        internal Stroke? Marker;
    }

    private readonly Dictionary<int, Rope> ropes = new();
    private Stroke? pickup;
    private object? material;
    private object? yellow;
    private object? green;
    private object? orange;
    private readonly Type lineType = Live.TypeOf("UnityEngine.LineRenderer");
    private readonly Type unityObject = Live.TypeOf("UnityEngine.Object");

    private static object New(string name, params object[] args)
    {
        Type? type = Live.TypeOf("UnityEngine." + name);
        if (type == null) throw new TypeLoadException(name);
        return Activator.CreateInstance(type, args) ?? throw new InvalidOperationException(name);
    }

    private void Init()
    {
        if (Live.Alive(material)) return;
        var shader = Live.Call(Live.TypeOf("UnityEngine.Shader"), "Find", "Sprites/Default");
        if (!Live.Alive(shader)) throw new InvalidOperationException("No unlit line shader");
        yellow = New("Color", 1f, .78f, .22f, 1f);
        green = New("Color", .25f, 1f, .51f, 1f);
        orange = New("Color", 1f, .4f, .14f, 1f);
        material = New("Material", shader);
    }

    private object Ensure(ref Stroke? stroke, string name, int count, float width)
    {
        Init();
        if (stroke != null && Live.Alive(stroke.Renderer)) return stroke.Renderer;
        Remove(ref stroke);
        var go = New("GameObject", "HillCrew " + name);
        try
        {
            var type = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", lineType) ?? lineType;
            var component = Live.Call(go, "AddComponent", type);
            var line = lineType.IsInstanceOfType(component) ? component : Live.Component(go, lineType);
            if (!Live.Alive(line) || !Live.Set(line, "useWorldSpace", true) ||
                !Live.Set(line, "positionCount", count) || !Live.Set(line, "sharedMaterial", material) ||
                !Live.Set(line, "startWidth", width) || !Live.Set(line, "endWidth", width))
                throw new InvalidOperationException("No line renderer");
            stroke = new Stroke(go, line);
            return line;
        }
        catch
        {
            Live.Call(unityObject, "Destroy", go);
            throw;
        }
    }

    private static void Paint(object line, object? color)
    {
        Live.Set(line, "startColor", color);
        Live.Set(line, "endColor", color);
    }

    private void Ring(ref Stroke? stroke, Vec point, object? color)
    {
        const int segments = 12;
        var line = Ensure(ref stroke, "hook target", segments + 1, .026f);
        Paint(line, color);
        for (int i = 0; i <= segments; i++)
        {
            float t = 2 * MathF.PI * i / segments;
            var v = new Vec(point.X + .13f * MathF.Cos(t), point.Y + .045f, point.Z + .13f * MathF.Sin(t));
            Live.Call(line, "SetPosition", i, Live.Vector(v));
        }
    }

    internal void Hint(Vec? world)
    {
        if (!world.HasValue) { Remove(ref pickup); return; }
        Init();
        Ring(ref pickup, world.Value, yellow);
    }

    internal void Show(HookLine hint)
    {
        if (!ropes.TryGetValue(hint.Hand.Player, out var rope)) ropes[hint.Hand.Player] = rope = new Rope();
        Span<Vec> path = stackalloc Vec[13];
        hint.Sample(path);
        if ((bus as IServiceProvider)?.GetService(typeof(Equipment)) is Equipment equipment &&
            equipment.CarryGrip(hint.Hand.Player, out var grip, out _)) path[^1] = grip;
        var line = Ensure(ref rope.Line, "carried line", path.Length, .022f);
        Paint(line, hint.CanClip ? green : orange);
        for (int i = 0; i < path.Length; i++)
            Live.Call(line, "SetPosition", i, Live.Vector(path[i]));
        if (hint.CanClip) Ring(ref rope.Marker, hint.Target.World, green);
        else if (hint.PlantSpot.HasValue) Ring(ref rope.Marker, hint.PlantSpot.Value, yellow);
        else Remove(ref rope.Marker);
    }

    private void Remove(ref Stroke? stroke)
    {
        var old = stroke;
        stroke = null;
        if (old != null && Live.Alive(old.Owner)) Live.Call(unityObject, "Destroy", old.Owner);
    }

    internal void Hide(int player)
    {
        if (!ropes.Remove(player, out var rope)) return;
        Remove(ref rope.Line);
        Remove(ref rope.Marker);
    }

    internal void Clear()
    {
        foreach (var player in new List<int>(ropes.Keys)) Hide(player);
        Remove(ref pickup);
        if (Live.Alive(material)) Live.Call(unityObject, "Destroy", material);
        material = yellow = orange = green = null;
    }
}
