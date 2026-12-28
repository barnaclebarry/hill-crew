#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Host;

namespace HillCrew.Hands;

// Static meshes, one atlas and one lit shared surface per session. Unity types
// stay behind the same projection boundary as vehicles and the walking controller.
internal sealed class GearAssets : IDisposable
{
    private readonly Dictionary<string, object> meshes = new();
    private readonly Dictionary<uint, object> palette = new();
    private readonly object atlas, shader, enamel;
    internal static bool Supported => Live.TypeOf("UnityEngine.MeshFilter") != null &&
        Live.TypeOf("UnityEngine.MeshRenderer") != null;
    private static Type Type(string name) => Live.TypeOf("UnityEngine." + name) ?? throw new TypeLoadException(name);
    private static object New(string name, params object[] args) =>
        Activator.CreateInstance(Type(name), args) ?? throw new TypeLoadException(name);
    internal static void Require(bool ok, string binding)
    {
        if (!ok) throw new InvalidOperationException("Equipment binding " + binding);
    }

    internal static object Tint(uint rgb) => New("Color", (rgb >> 16) / 255f,
        (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1f);

    internal static void Destroy(object? obj)
    {
        if (!Live.Alive(obj)) return;
        Live.Invoke(obj, "SetActive", out _, false);
        Live.Call(Type("Object"), "Destroy", obj);
    }

    private static object Shader()
    {
        bool headless = Live.Get(Live.TypeOf("UnityEngine.SystemInfo"), "graphicsDeviceType")?.ToString() == "Null";
        foreach (var name in new[] { "Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit",
                     "Universal Render Pipeline/Unlit", "Sprites/Default" })
        {
            var shader = Live.Call(Type("Shader"), "Find", name);
            if (Live.Alive(shader) && (headless || Live.Get(shader, "isSupported") is true)) return shader;
        }
        throw new InvalidOperationException("No supported equipment shader");
    }

    private static object Texture(int width, int height, bool point)
    {
        var map = New("Texture2D", width, height, Enum.Parse(Type("TextureFormat"), "RGBA32"), false);
        if (point) Live.Set(map, "filterMode", Enum.Parse(Type("FilterMode"), "Point"));
        return map;
    }

    private static void Map(object material, object texture)
    {
        Require(Live.Set(material, "mainTexture", texture), "mainTexture");
        if (Live.Call(material, "HasProperty", "_BaseMap") is true)
            Live.Call(material, "SetTexture", "_BaseMap", texture);
    }

    private static void Surface(object material, float smoothness, float metallic)
    {
        if (Live.Call(material, "HasProperty", "_Smoothness") is true)
            Live.Call(material, "SetFloat", "_Smoothness", smoothness);
        if (Live.Call(material, "HasProperty", "_Metallic") is true)
            Live.Call(material, "SetFloat", "_Metallic", metallic);
    }

    // One tile per 32 cm of line. A contrasting safety tracer crosses the two
    // directions of braid. Texture coordinates follow length as the player moves.
    internal static (object Material, object Braid) Weave()
    {
        object? mat = null, braid = null;
        try
        {
            mat = New("Material", Shader());
            braid = Texture(64, 8, false);
            var tracer = Tint(0xFFDA8B);
            var thread = new[] { Tint(0x974525), Tint(0xDE6331), Tint(0xFF9C48), Tint(0xED8136) };
            for (int x = 0; x < 64; ++x)
            for (int y = 0; y < 8; ++y)
            {
                int turn = (x + (y < 4 ? y : 7 - y)) & 3;
                var color = (x + y) % 16 < 2 ? tracer : thread[turn];
                Require(Live.Invoke(braid, "SetPixel", out _, x, y, color), "rope texture");
            }
            Require(Live.Invoke(braid, "Apply", out _, false, true), "rope upload");
            Map(mat, braid);
            Live.Set(mat, "mainTextureScale", New("Vector2", 3.125f, 1f));
            Surface(mat, .19f, .03f);
            return (mat, braid);
        }
        catch { Destroy(mat); Destroy(braid); throw; }
    }

    internal GearAssets()
    {
        try
        {
            shader = Shader();
            atlas = Texture(16, 16, true);
            enamel = New("Material", shader);
            Map(enamel, atlas);
            Surface(enamel, .37f, .12f);
        }
        catch { Dispose(); throw; }
    }

    // The UV of every vertex lands at a palette texel centre. No mip chain, bleed or
    // dependency on an imported file. New colours upload once on first use of each tool.
    private object Uv(uint tint)
    {
        if (palette.TryGetValue(tint, out var uv)) return uv;
        int index = palette.Count;
        Require(index < 256 && Live.Invoke(atlas, "SetPixel", out _, index % 16, index / 16, Tint(tint)), "palette");
        return palette[tint] = New("Vector2", (index % 16 + .5f) / 16, (index / 16 + .5f) / 16);
    }

    private static void Put(object mesh, string field, Array array)
    {
        var type = mesh.GetType().GetProperty(field)?.PropertyType;
        var upload = type == null || type.IsArray ? array : Activator.CreateInstance(type, new object[] { array });
        Require(upload != null && Live.Set(mesh, field, upload), field);
    }

    private object Mesh(string part, Func<GearMesh> build)
    {
        if (meshes.TryGetValue(part, out var mesh)) return mesh;
        var data = build();
        int count = data.Vertices.Count, before = palette.Count;
        var vertices = Array.CreateInstance(Type("Vector3"), count);
        var uv = Array.CreateInstance(Type("Vector2"), count);
        for (int i = 0; i < count; ++i)
        {
            vertices.SetValue(Live.Vector(HandSpace.Game(data.Vertices[i])), i);
            uv.SetValue(Uv(data.Tints[i]), i);
        }
        if (palette.Count > before) Require(Live.Invoke(atlas, "Apply", out _, false, false), "atlas upload");
        mesh = New("Mesh");
        try
        {
            Live.Set(mesh, "name", "HillCrew " + part);
            Put(mesh, "vertices", vertices);
            Put(mesh, "uv", uv);
            Put(mesh, "triangles", data.Triangles.ToArray());
            Require(Live.Invoke(mesh, "RecalculateNormals", out _) &&
                Live.Invoke(mesh, "RecalculateBounds", out _), "mesh normals/bounds");
            return meshes[part] = mesh;
        }
        catch { Destroy(mesh); throw; }
    }

    internal object Pilot()
    {
        var mat = New("Material", shader);
        if (Live.Call(mat, "HasProperty", "_EmissionColor") is true)
            Live.Call(mat, "EnableKeyword", "_EMISSION");
        return mat;
    }

    internal static void Light(object material, Panel state)
    {
        var color = Tint(state switch
        {
            Panel.Stalled or Panel.Rejected or Panel.Release => 0xFF3523u,
            Panel.Slipping => 0xFFB13Du,
            Panel.In => 0x42E2BEu,
            Panel.Out => 0x78BFFFu,
            Panel.Ready => 0xA5DB77u,
            _ => 0x182E32u
        });
        Live.Set(material, "color", color);
        if (Live.Call(material, "HasProperty", "_EmissionColor") is true)
            Live.Call(material, "SetColor", "_EmissionColor", color);
    }

    internal static object Add(object go, string name)
    {
        var type = Type(name);
        var native = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", type);
        var c = Live.Call(go, "AddComponent", native ?? type);
        return type.IsInstanceOfType(c) ? c : Live.Component(go, type);
    }

    internal object Spawn(GearPart part, object? parent = null, object? material = null) =>
        Spawn(part.ToString(), () => RecoveryKit.Create(part), parent, material);

    internal object Spawn(string part, Func<GearMesh> build, object? parent = null, object? material = null)
    {
        var mesh = Mesh(part, build);
        var go = New("GameObject", "HillCrew " + part);
        try
        {
            var tr = Live.Get(go, "transform");
            if (parent != null)
                Require(Live.Invoke(tr, "SetParent", out _, parent, false), "tool parenting");
            Require(Live.Set(Add(go, "MeshFilter"), "sharedMesh", mesh) &&
                Live.Set(Add(go, "MeshRenderer"), "sharedMaterial", material ?? enamel), "tool mesh");
            return go;
        }
        catch { Destroy(go); throw; }
    }

    internal static object Rotation(Quaternion q) => New("Quaternion", q.X, q.Y, q.Z, q.W);

    public void Dispose()
    {
        foreach (var mesh in meshes.Values) Destroy(mesh);
        meshes.Clear();
        Destroy(enamel);
        Destroy(atlas);
    }
}
