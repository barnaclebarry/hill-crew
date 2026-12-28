#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Hooks;

// One loose line per carrier. Screen-space point highlighting is owned by the HUD.
internal sealed class HookRenderer
{
    private readonly ICrew? bus;
    private readonly Equipment? equipment;
    internal HookRenderer() { }
    internal HookRenderer(ICrew bus)
    {
        this.bus = bus;
        // Resolve while the bus is alive. Late teardown can retire a rope
        // after its host has already discarded the service registry.
        equipment = (bus as IServiceProvider)?.GetService(typeof(Equipment)) as Equipment;
    }

    private sealed record Stroke(object Owner, object Renderer);
    private sealed class Rope
    {
        internal Stroke? Line;
        internal readonly CableDrape Drape = new();
    }

    private readonly Dictionary<int, Rope> ropes = new();
    private object? material;
    private object? braid;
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
        if (equipment != null && GearAssets.Supported)
        {
            try
            {
                (material, braid) = GearAssets.Weave();
                green = orange = GearAssets.Tint(0xFFFFFF);
                return;
            }
            catch (Exception) { bus?.Report("Equipment", "Braided cable unavailable, using plain line"); }
        }
        var shader = Live.Call(Live.TypeOf("UnityEngine.Shader"), "Find", "Sprites/Default");
        if (!Live.Alive(shader)) throw new InvalidOperationException("No unlit line shader");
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
            if (braid != null)
            {
                Live.Set(line, "generateLightingData", true);
                Live.Set(line, "numCornerVertices", 3);
                Live.Set(line, "numCapVertices", 3);
                var mode = Live.TypeOf("UnityEngine.LineTextureMode");
                if (mode != null) Live.Set(line, "textureMode", Enum.Parse(mode, "Tile"));
            }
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

    private readonly Type physics = Live.TypeOf("UnityEngine.Physics");
    private readonly Type hit = Live.TypeOf("UnityEngine.RaycastHit");
    private object? ignore;
    private int ground;
    private bool probesUnavailable;
    private Func<Vec, float?>? floor;

    // Match the walker ground probe. A truck's body can sit inside the sag
    // even when the entire deck is below the line between the two pins.
    internal static float? FloorHeight(object? hit) =>
        hit != null && !Live.Alive(Live.Get(hit, "rigidbody")) && Live.TryPosition(Live.Get(hit, "point"), out var point)
            ? point.Y : null;

    private float? Floor(Vec p)
    {
        if (probesUnavailable || physics == null || hit == null) return null;
        try
        {
            if (ignore == null)
            {
                ignore = Enum.Parse(Live.TypeOf("UnityEngine.QueryTriggerInteraction"), "Ignore");
                int water = Live.Call(Live.TypeOf("UnityEngine.LayerMask"), "NameToLayer", "Water") is int n ? n : -1;
                ground = ~((1 << 2) | (water < 0 ? 0 : 1 << water));
            }
            object?[] args = { Live.Vector(p with { Y = p.Y + .74f }), Live.Vector(new Vec(0, -1, 0)),
                Activator.CreateInstance(hit), 1.55f, ground, ignore };
            if (Live.Invoke(physics, "Raycast", out var result, args) && result is true)
                return FloorHeight(args[2]);
        }
        catch (Exception) { probesUnavailable = true; }
        return null;
    }

    internal void Hint(Vec? world) { }

    internal void Show(HookLine hint)
    {
        if (!ropes.TryGetValue(hint.Hand.Player, out var rope)) ropes[hint.Hand.Player] = rope = new Rope();
        Span<Vec> path = stackalloc Vec[CableDrape.Count];
        if (equipment != null)
        {
            var eye = hint.Hand.World;
            equipment.ShowHook(hint.Hand.Player, hint.CanClip);
            if (equipment.CarryGrip(hint.Hand.Player, out var grip, out var rotation))
                eye = HandSpace.Game(HandSpace.Point(grip) + Vector3.Transform(HandSpace.Swivel, rotation));
            rope.Drape.Update(hint, eye, bus!.Current.NowMs, path, floor ??= Floor);
        }
        else hint.Sample(path);
        var line = Ensure(ref rope.Line, "carried line", path.Length, equipment != null ? .017f : .022f);
        Paint(line, hint.CanClip ? green : orange);
        for (int i = 0; i < path.Length; i++)
            Live.Call(line, "SetPosition", i, Live.Vector(path[i]));
    }

    private void Remove(ref Stroke? stroke)
    {
        var old = stroke;
        stroke = null;
        if (old != null && Live.Alive(old.Owner))
        {
            // Destroy is deferred. Disable first so no frame ever displays both loose and loaded lines.
            Live.Set(old.Renderer, "enabled", false);
            Live.Call(unityObject, "Destroy", old.Owner);
        }
    }

    internal void Hide(int player)
    {
        equipment?.ReleaseHook(player);
        if (!ropes.Remove(player, out var rope)) return;
        Remove(ref rope.Line);
    }

    internal void Clear()
    {
        foreach (var player in new List<int>(ropes.Keys)) Hide(player);
        if (Live.Alive(material)) Live.Call(unityObject, "Destroy", material);
        GearAssets.Destroy(braid);
        braid = material = orange = green = null;
    }
}
