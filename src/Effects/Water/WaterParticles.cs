#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Effects;

// Two session-owned emitters. A truck can supply its existing billboard
// materials, never the emitters themselves or their vehicle-speed scripts.
internal sealed class WaterParticles : IDisposable
{
    private readonly List<object> owned = new(6);
    private readonly object rim, mist;
    private readonly Type system, renderer, color;
    internal bool StockRipple { get; }
    internal bool StockSpray { get; }

    internal WaterParticles(object? truck)
    {
        try
        {
            system = Live.TypeOf("UnityEngine.ParticleSystem") ??
                Assembly.Load("UnityEngine.ParticleSystemModule").GetType("UnityEngine.ParticleSystem", true)!;
            renderer = ParticleType("ParticleSystemRenderer");
            color = Kind("Color32");
            var source = VehicleParticles(truck);
            (rim, StockRipple) = Make(source, true);
            (mist, StockSpray) = Make(source, false);
        }
        catch { Dispose(); throw; }
    }

    private static Type Kind(string name) => Live.TypeOf("UnityEngine." + name) ?? throw new TypeLoadException(name);
    private Type ParticleType(string name) => system.Assembly.GetType("UnityEngine." + name, true)!;
    private static object Native(Type type) => Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", type) ?? type;

    private static object? VehicleParticles(object? truck)
    {
        var type = Live.TypeOf("Il2Cpp.WaterParticlesManager");
        if (!Live.Alive(truck) || type == null) return null;
        var source = Live.Component(truck, type) ??
            Live.Project(Live.Call(truck, "GetComponentInChildren", Native(type), true), type);
        return Live.Alive(source) ? source : null;
    }

    private object Own(string kind, params object[] args)
    {
        object item = Activator.CreateInstance(Kind(kind), args)!;
        owned.Add(item);
        return item;
    }

    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Water emitter binding");
    }

    private (object, bool) Make(object? source, bool ripple)
    {
        object go = Own("GameObject", ripple ? "HillCrew Ripple" : "HillCrew Spray");
        var particles = Live.Project(Live.Call(go, "AddComponent", Native(system)), system);
        Require(Live.Invoke(particles, "Stop", out _) && Live.Invoke(particles, "Clear", out _) &&
            Live.Set(particles, "playOnAwake", false) && Live.Set(particles, "enableEmission", false) &&
            Live.Set(particles, "loop", true) && Live.Set(particles, "maxParticles", 128) &&
            Live.Set(particles, "simulationSpace", Enum.Parse(ParticleType("ParticleSystemSimulationSpace"), "World")) &&
            Live.Set(particles, "gravityModifier", ripple ? 0f : 1f));
        var draw = Live.Component(go, renderer);
        string mode = ripple ? "HorizontalBillboard" : "Billboard";
        var src = Live.Get(source, ripple ? "waterRipplesParticleSystem" : "waterSplashingParticleSystem");
        var stock = Live.Alive(src) ? Live.Component(src, renderer) : null;
        var material = Live.Get(stock, "renderMode")?.ToString() == mode ? Live.Get(stock, "sharedMaterial") : null;
        bool reuse = Live.Alive(material);
        Require(Live.Set(draw, "renderMode", Enum.Parse(ParticleType("ParticleSystemRenderMode"), mode)) &&
            Live.Set(draw, "sharedMaterial", reuse ? material : Material(ripple)) &&
            Live.Invoke(particles, "Play", out _));
        return (particles, reuse);
    }

    private object Material(bool ring)
    {
        var shader = Live.Call(Kind("Shader"), "Find", "Sprites/Default");
        Require(Live.Alive(shader));
        int size = ring ? 32 : 8;
        var texture = Own("Texture2D", size, size, Enum.Parse(Kind("TextureFormat"), "RGBA32"), false);
        var type = Kind("Color");
        for (int y = 0; y < size; ++y)
        for (int x = 0; x < size; ++x)
        {
            float u = (x + .5f) * 2 / size - 1, v = (y + .5f) * 2 / size - 1;
            float r = MathF.Sqrt(u * u + v * v);
            float alpha = ring ? 1 - MathF.Abs(r - .85f) * 10 : 1 - r;
            var tint = Activator.CreateInstance(type, 1f, 1f, 1f, Math.Max(0, alpha));
            Require(Live.Invoke(texture, "SetPixel", out _, x, y, tint));
        }
        var mat = Own("Material", shader);
        Require(Live.Invoke(texture, "Apply", out _, false, true) && Live.Set(mat, "mainTexture", texture));
        return mat;
    }

    private void Emit(object emitter, Vec at, Vec velocity, float size, float seconds, byte opacity)
    {
        var tint = Activator.CreateInstance(color, (byte)215, (byte)239, (byte)244, opacity);
        Require(Live.Invoke(emitter, "Emit", out _, Live.Vector(at with { Y = at.Y + .018f }),
            Live.Vector(velocity), size, seconds, tint));
    }

    internal void Ripple(Vec at, float diameter, byte opacity) => Emit(rim, at, default, diameter, .078f, opacity);

    internal int Spray(Vec at, float force, uint seed)
    {
        int count = 2 + (int)(force * 7);
        for (int i = 0; i < count; ++i)
        {
            float angle = (seed & 7) * .8f + i * 2.4f;
            float speed = .19f + .52f * force, up = (.82f + .29f * (i % 4)) * force;
            var v = new Vec(MathF.Sin(angle) * speed, up, MathF.Cos(angle) * speed);
            // Ballistic life ends at the surface instead of falling below the player.
            Emit(mist, at, v, .017f + .038f * force, (up + MathF.Sqrt(up * up + .353f)) / 9.81f, 183);
        }
        return count;
    }

    public void Dispose()
    {
        foreach (object ownedItem in owned) GearAssets.Destroy(ownedItem);
        owned.Clear();
    }
}
