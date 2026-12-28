using System;
using System.Numerics;
using HillCrew.Hands;

namespace HillCrew.Effects;

// All stations in mm along the optical axis. The 26 mm barrel fits
// inside the fingers, with a wider tail cap and flared reflector.
internal static class LampKit
{
    private const uint Grip = 0x24242B, Rib = 0x434447, Enamel = 0x226569, Dark = 0x153842;
    private const uint Steel = 0xAAB6AE, Brass = 0xE5AD52, Orange = 0xF46820, Cream = 0xFFE5A3;
    internal const float LensZ = .115f;

    internal static GearMesh Casing()
    {
        var m = new GearMesh();
        void Rim(uint tint, float a, float b, float r) => m.Rod(tint, new(0, 0, a), new(0, 0, b), r, 16);
        Rim(Grip, -51, 49, 12.7f);
        for (int i = -44; i <= 44; i += 8) Rim(Rib, i, i + 2, 13.3f);
        m.Sweep(Enamel, Vector3.UnitY, 16, (new(0, 0, -69), 15),
            (new(0, 0, -66), 18), (new(0, 0, -53), 18), (new(0, 0, -48), 13));
        Rim(Brass, -56, -53, 18.5f);
        Rim(Dark, -71, -68, 14);
        Rim(Grip, -72, -70, 10);
        Rim(Enamel, -73, -71, 8);
        for (int i = 0; i < 12; ++i)
        {
            float angle = i * MathF.Tau / 12;
            var p = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * 17;
            m.Rod(Dark, p - Vector3.UnitZ * 65, p - Vector3.UnitZ * 59, 1.8f, 6);
        }
        // Recessed saddle. Its separate orange plunger travels with the thumb.
        m.Sweep(Dark, Vector3.UnitY, 16, (new(0, 0, 47), 12.7f),
            (new(0, 0, 52), 16.5f), (new(0, 0, 68), 17), (new(0, 0, 72), 19));
        m.Slab(Grip, 3, 15, 47, 65, 23, 12, 3, 1.2f, Rib);
        m.Rod(Brass, new(4, 19, 54), new(4, 22, 54), 9, 12);
        m.Sweep(Enamel, Vector3.UnitY, 16, (new(0, 0, 70), 19),
            (new(0, 0, 84), 28), (new(0, 0, 101), 28), (new(0, 0, 107), 30));
        Rim(Dark, 69, 72, 20);
        Rim(Brass, 75, 78, 24);
        Rim(Cream, 79, 81, 26.5f);
        for (int i = 0; i < 3; ++i) Rim(Dark, 85 + 5 * i, 88 + 5 * i, 29.5f);
        Rim(Grip, 101, 113, 31);
        Rim(Enamel, 103, 107, 32);
        Rim(Steel, 112, 114, 28);
        Rim(Dark, 113, 114.5f, 25);
        return m;
    }

    internal static GearMesh Button()
    {
        var m = new GearMesh();
        m.Sweep(Orange, Vector3.UnitX, 12, (new(4, 20, 54), 7),
            (new(4, 25, 54), 7), (new(4, 26, 54), 5.6f));
        return m;
    }

    internal static GearMesh Lens()
    {
        var m = new GearMesh();
        m.Rod(Cream, new(0, 0, 114), new(0, 0, 115), 23, 20);
        return m;
    }

    // The outside view of the passenger's light stays at the window.
    internal static GearMesh Clamp()
    {
        var m = new GearMesh();
        m.Slab(Grip, -80, -42, -17, 17, 171, 17, 4, 1, Rib);
        m.Rod(Dark, new(0, -46, 0), new(0, 0, 0), 12);
        m.Rod(Brass, new(-8, 0, 0), new(8, 0, 0), 15);
        return m;
    }
}
