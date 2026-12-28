#nullable enable
using System;
using System.Numerics;

namespace HillCrew.Hands;

internal enum GearPart { Hook, Case, In, Out, Trigger, Latch, Pilot, Gate }

internal static class RecoveryKit
{
    // Deep petrol rubber, oiled alloy and safety enamel echo the cap and coat.
    private const uint Seal = 0x14232B, Rubber = 0x223744, Rib = 0x354D58, Blue = 0x116172,
        Brass = 0xD7953E, Yellow = 0xFFB849, Cream = 0xFFF3CF, Iron = 0x49595F,
        Steel = 0x829598, Edge = 0xC1CCBE, Red = 0xBE3C29, Scarlet = 0xF25529;

    internal static GearMesh Create(GearPart part)
    {
        var m = new GearMesh();
        switch (part)
        {
            case GearPart.Hook: Hook(m); break;
            case GearPart.Gate: Gate(m); break;
            case GearPart.Case: Case(m); break;
            case GearPart.In: Key(m, true); break;
            case GearPart.Out: Key(m, false); break;
            case GearPart.Trigger: Trigger(m); break;
            case GearPart.Latch: Latch(m); break;
            case GearPart.Pilot: m.Slab(0xFFFFFF, 12, 41, -17, -15, 15, 5, 2, .6f); break;
        }
        return m;
    }

    internal static Vector3 Stroke(GearPart part, HandPose pose) => Vector3.UnitZ * HandSpace.Stroke *
        (part switch
        {
            GearPart.In => pose.InTravel,
            GearPart.Out => pose.OutTravel,
            GearPart.Trigger => -pose.ReleaseTravel,
            GearPart.Latch => pose.ReleaseTravel,
            _ => 0
        });

    private static void Hook(GearMesh m)
    {
        // A folded, edge-stitched pull loop. Only cloth goes through the
        // glove. Its two ends flatten beside the cheeks of the forging.
        const uint Enamel = 0xE66527, Rim = 0xFF9844, Shadow = 0xA53C1B;
        const uint Cord = 0xD66F33, Canvas = 0xE2A946;
        m.Webbing(Canvas, 0x8D5631, 0xFFEABC,
            (new(-86, -30, -26), 12, 3), (new(-73, -26, -31), 12, 3),
            (new(-43, -14, -51), 12, 3), (new(-20, -6, -62), 12, 4),
            (new(-6, -1, -61), 12, 5), (new(0, 0, -52), 13, 7),
            (new(0, 0, -37), 13, 9), (new(0, 0, 37), 13, 9),
            (new(0, 0, 52), 13, 7), (new(-6, -1, 61), 12, 5),
            (new(-20, -6, 62), 12, 4), (new(-43, -14, 51), 12, 3),
            (new(-73, -26, 31), 12, 3), (new(-86, -30, 26), 12, 3));

        // The cable continues through a short swage and round the steel
        // thimble. The line endpoint sits inside the mouth of the swage.
        var eye = HandSpace.Swivel * 1000;
        m.Sweep(Seal, Vector3.UnitZ, 10, (eye, 8.5f), (new(-159, -20, 0), 9),
            (new(-146, -21, 0), 9));
        m.Sweep(Steel, Vector3.UnitZ, 10, (new(-153, -20, 0), 9), (new(-150, -20, 0), 11.5f),
            (new(-134, -22, 0), 11.5f), (new(-131, -22, 0), 9));
        m.Rod(Iron, new(-144, -21, 0), new(-141, -21.4f, 0), 11.65f, 10);
        m.Sweep(Edge, Vector3.UnitZ, 10, (new(-133, -21, 0), 4), (new(-106, -15, 0), 5),
            (new(-87, -15, 0), 5.5f), (new(-75, -20, 0), 5), (new(-71, -30, 0), 5),
            (new(-75, -41, 0), 5), (new(-85, -45, 0), 5), (new(-105, -39, 0), 5),
            (new(-132, -25, 0), 4));
        m.Sweep(Cord, Vector3.UnitZ, 10, (new(-134, -17, 0), 6), (new(-106, -7.5f, 0), 6.6f),
            (new(-86, -7, 0), 7), (new(-69, -14, 0), 7), (new(-63, -31, 0), 7),
            (new(-70, -47, 0), 7), (new(-85, -52, 0), 7), (new(-107, -46, 0), 7),
            (new(-134, -27, 0), 6));

        // Broad shoulders, deep lower bowl and a tapered, slightly set-in
        // tip. The open throat is wider than the neck at the hinge.
        m.Sweep(Enamel, Vector3.UnitZ, 10, (new(-83, -49, 0), 15), (new(-76, -63, 0), 18),
            (new(-68, -80, 0), 14), (new(-65, -99, 0), 14), (new(-69, -114, 0), 16),
            (new(-82, -126, 0), 17), (new(-99, -130, 0), 16), (new(-115, -125, 0), 15),
            (new(-128, -115, 0), 13), (new(-136, -99, 0), 11), (new(-138, -85, 0), 9),
            (new(-136, -77, 0), 7), (new(-131, -70, 0), 3.5f));
        for (int s = -1; s <= 1; s += 2)
        {
            float front = s < 0 ? -24 : 9;
            m.Slab(Enamel, -85, -40, front, front + 15, 32, 52, 14, 2.5f, Rim);
            m.Rod(Shadow, new(-85, -30, 23 * s), new(-85, -30, 27 * s), 14, 12);
            m.Rod(Iron, new(-85, -30, 27 * s), new(-85, -30, 31 * s), 11.5f, 12);
            m.Rod(Steel, new(-85, -30, 31 * s), new(-85, -30, 33 * s), 9, 8);
            m.Rod(Edge, new(-85, -30, 33 * s), new(-85, -30, 34 * s), 5.5f, 6);
            m.Sweep(Rim, Vector3.UnitZ, 7, (new(-67, -101, 13 * s), 1.3f),
                (new(-72, -114, 15 * s), 1.6f), (new(-83, -126, 16 * s), 1.6f),
                (new(-101, -129, 15 * s), 1.7f), (new(-115, -124, 14 * s), 1.6f),
                (new(-128, -113, 12 * s), 1.3f));
        }
        m.Rod(Steel, new(-85, -30, -26), new(-85, -30, 26), 9, 10);
        var pivot = HandSpace.Hinge * 1000;
        m.Rod(Iron, pivot - Vector3.UnitZ * 22, pivot + Vector3.UnitZ * 22, 7, 12);
        m.Rod(Brass, pivot - Vector3.UnitZ * 23, pivot + Vector3.UnitZ * 23, 4, 8);
    }

    private static void Gate(GearMesh m)
    {
        // Built in the hinge frame. The two folded edges rotate together.
        m.Sweep(Steel, Vector3.UnitZ, 8, (new(0, 0, 0), 6), (new(-15, -3, 0), 5.4f),
            (new(-36, -8, 0), 4.8f), (new(-47, -11, 0), 3.4f));
        for (int s = -1; s <= 1; s += 2)
        {
            m.Rod(Edge, new(-10, -1, 4 * s), new(-44, -9.5f, 3 * s), 1.25f, 6);
            m.Rod(Iron, new(-10, -5, 4 * s), new(-44, -13, 3 * s), 1.1f, 6);
            m.Rod(Steel, new(0, 0, 16 * s), new(0, 0, 20 * s), 8.8f, 10);
        }
    }

    private static void Case(GearMesh m)
    {
        m.Slab(Rubber, 0, 0, -13, 15, 70, 120, 13, 4, Rib);
        m.Slab(Seal, 0, 0, 2, 6, 71, 120.5f, 12, 1);
        m.Slab(Brass, 0, 11, -13.6f, -5, 65, 88, 10, 2.4f);
        m.Slab(Yellow, 0, 12, -14.4f, -10, 62, 84, 9, 1.6f);
        m.Slab(Seal, 0, 41, -16, -13, 47, 16, 5, 1.4f, Iron);
        // Small twin peak stamp, paired with the patch on the operator's hat.
        m.Ink(Yellow, -18, 39, -14, 42.5f, 1.65f, -16.3f);
        m.Ink(Yellow, -14, 42.5f, -10, 39, 1.65f, -16.3f);
        m.Ink(Yellow, -10, 39, -5, 44, 1.65f, -16.3f);
        m.Ink(Yellow, -5, 44, 0, 39, 1.65f, -16.3f);
        for (int s = -1; s <= 1; s += 2)
        {
            m.Slab(Seal, s * 15, 16, -15.3f, -13, 28.5f, 30, 6, .8f);
            m.Slab(Rib, s * 32, -12, -9, 12, 10, 65, 4, 1.5f);
            for (int i = 0; i < 6; ++i)
                m.Slab(Seal, s * 33, -38 + 7 * i, -10, 12, 10, 4, 1.7f, .7f);
            m.Slab(Rib, s * 26, 50, -11, 14, 18, 20, 7, 2);
            m.Slab(Rib, s * 25, -50, -12, 12, 17, 19, 6, 3);
            foreach (float y in new[] { -42f, 48f })
            {
                float x = s * 24;
                m.Rod(Iron, new(x, y, -15.5f), new(x, y, -11), 3.35f, 10);
                m.Rod(Edge, new(x, y, -15.85f), new(x, y, -15), 2.4f, 6);
                m.Ink(Seal, x - 1, y - .4f, x + 1, y + .4f, .8f, -16);
            }
        }
        // Recessed emergency paddle. The grooves remain visible around the
        // glove and the guard leaves the release distinct from both arrows.
        m.Slab(Seal, 0, -14, -15.6f, -13, 55, 22, 5, .8f);
        for (int s = -1; s <= 1; s += 2)
            m.Slab(Iron, s * 24.5f, -14, -18.5f, -13, 4.2f, 17, 1.5f, .8f, Edge);
        m.Slab(Rib, 0, -41, -13.6f, -12, 31, 15, 4);
        for (int i = 0; i < 3; ++i)
            m.Slab(Seal, 0, -45 + i * 4, -14.3f, -13, 19 + i * 2, 2, .8f);
        // Rear trigger surround with protective flanges, A/B battery cover and short antenna.
        m.Slab(Seal, 16, 4, 12, 16.7f, 27, 26, 5, 1);
        m.Slab(Iron, 0, -29, 13, 16, 46, 32, 7, 1);
        m.Slab(Rubber, 0, -29, 14, 17, 44, 30, 6, 1);
        m.Rod(Seal, new(-18, 56, 0), new(-18, 65, 0), 6, 10);
        m.Rod(Brass, new(-18, 63, 0), new(-18, 65.5f, 0), 5, 10);
        m.Sweep(Rubber, Vector3.UnitZ, 10, (new(-18, 65, 0), 4),
            (new(-18, 81, 0), 3.7f), (new(-18, 83, 0), 3));
        for (int i = 0; i < 3; ++i)
            m.Rod(Seal, new(-18, 67 + i * 3, 0), new(-18, 68 + i * 3, 0), 4.3f, 10);
        // Steel lanyard bail below the grip.
        m.Sweep(Iron, Vector3.UnitZ, 7, (new(-10, -55, 0), 2.5f), (new(-10, -63, 0), 2.5f),
            (new(-6, -67, 0), 2.5f), (new(6, -67, 0), 2.5f), (new(10, -63, 0), 2.5f), (new(10, -55, 0), 2.5f));
    }

    private static void Key(GearMesh m, bool pull)
    {
        float x = pull ? -15 : 15;
        m.Slab(pull ? Blue : Red, x, 16, -21, -13, 25, 26, 4.2f, 1.8f);
        const float z = -21.24f;
        void Ink(float a, float b, float c, float d, float w = 1.5f) =>
            m.Ink(Cream, x + a, b, x + c, d, w, z);
        // IN / OUT. Bold, intentionally sparse marks survive minification at arm's length.
        if (pull)
        {
            Ink(-5, 10, -5, 16, 2);
            Ink(-1, 10, -1, 16);
            Ink(-1, 16, 4, 10);
            Ink(4, 10, 4, 16);
        }
        else
        {
            Ink(-9, 10, -9, 16); Ink(-5, 10, -5, 16);
            Ink(-9, 10, -5, 10); Ink(-9, 16, -5, 16);
            Ink(-2, 10, -2, 16); Ink(2, 10, 2, 16); Ink(-2, 10, 2, 10);
            Ink(5, 16, 9, 16); Ink(7, 10, 7, 16);
        }
        float e = pull ? 23 : 20, f = pull ? 20 : 23;
        Ink(-5, e, 0, f, 2); Ink(0, f, 5, e, 2);
    }

    private static void Trigger(GearMesh m)
    {
        m.Slab(Red, 16, 4, 14, 22, 21, 18, 4, 1.8f);
        for (int i = 0; i < 3; ++i)
            m.Slab(Scarlet, 16, -1 + 5 * i, 20.8f, 22.2f, 14, 2, .7f);
    }

    // Squeeze between the thumb and index finger. One existing detach
    // action moves both faces, with no extra key or motor instruction.
    private static void Latch(GearMesh m)
    {
        m.Slab(Scarlet, 0, -14, -21, -13, 42, 18, 3.6f, 1.8f, Red);
        m.Ink(Cream, -10, -18, -2, -10, 2.7f, -21.25f);
        m.Ink(Cream, -10, -10, -2, -18, 2.7f, -21.25f);
        for (int i = 0; i < 3; ++i)
            m.Ink(Red, 2 + i * 4, -18, 6 + i * 4, -10, 1.8f, -21.25f);
    }
}
