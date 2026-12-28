#nullable enable
using System;
using System.Numerics;

namespace HillCrew.Hands;

internal enum GearPart { Hook, Case, In, Out, Trigger, Latch, Pilot }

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
        static Vector3 Shaft(float z) => new(0, 0, z);
        // Sliding sleeve, forged shoulder, retaining split and crimped swivel.
        m.Sweep(Iron, Vector3.UnitY, 10, (Shaft(-76), 12), (Shaft(-63), 15),
            (Shaft(53), 13), (Shaft(63), 16), (Shaft(66), 12));
        m.Rod(Rubber, Shaft(-54), Shaft(54), 14.5f, 10);
        for (int z = -50; z < 53; z += 10) m.Rod(Rib, Shaft(z - 1), Shaft(z + 1), 15.1f, 10);
        m.Sweep(Scarlet, Vector3.UnitY, 12, (Shaft(-71), 14), (Shaft(-68), 19),
            (Shaft(-54), 19), (Shaft(-52), 15));
        m.Rod(Brass, Shaft(-66), Shaft(-61), 19.6f, 12);
        m.Rod(Seal, Shaft(-59), Shaft(-57), 19.3f, 12);
        m.Rod(Steel, Shaft(-79), Shaft(-71), 14, 12);
        m.Rod(Edge, Shaft(-74), Shaft(-72), 14.4f, 12);
        m.Rod(Scarlet, Shaft(52), Shaft(63), 18, 12);
        m.Rod(Brass, Shaft(56), Shaft(59), 18.5f, 12);
        var swivel = HandSpace.Swivel * 1000;
        m.Sweep(Iron, Vector3.UnitX, 10, (Shaft(-78), 11), (new(0, -2, -85), 12),
            (new(0, -8, -96), 10.5f));
        m.Rod(Seal, swivel, new(0, -7.6f, -95.6f), 10, 10);
        m.Rod(Steel, new(-13, -2, -84), new(13, -2, -84), 5);
        m.Rod(Brass, new(-14, -2, -84), new(-12, -2, -84), 3.5f);

        // Wide, tapering bow and spring-loaded gate. The bend climbs above the
        // knuckles and returns toward the thumb for a readable first-person silhouette.
        var axis = Vector3.Normalize(new Vector3(-.23f, .44f, 1));
        m.Sweep(Scarlet, axis, 12, (new(0, 0, 60), 13), (new(0, 3, 75), 16),
            (new(-2, 14, 86), 17), (new(-10, 34, 90), 15), (new(-14, 55, 89), 14),
            (new(-22, 74, 84), 15), (new(-37, 86, 77), 16), (new(-57, 89, 70), 16),
            (new(-75, 83, 66), 14), (new(-88, 68, 65), 12), (new(-91, 51, 66), 9),
            (new(-86, 39, 67), 6.5f), (new(-79, 31, 67), 2.4f));
        m.Sweep(Steel, Vector3.UnitZ, 7, (new(-10, 22, 80), 6), (new(-32, 28, 73), 6),
            (new(-51, 32, 69), 5), (new(-82, 35, 67), 3.8f));
        m.Rod(Edge, new(-32, 29, 67.4f), new(-77, 35, 63.15f), 1.1f, 6);
        m.Rod(Iron, new(-15, 24, 68), new(-15, 24, 101), 7, 10);
        m.Rod(Brass, new(-15, 24, 66), new(-15, 24, 69), 5, 6);
        m.Rod(Seal, new(-15, 24, 65), new(-15, 24, 67), 2, 6);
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
