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

    // Target envelope for the forged body, in mm: 129 x 87, 29 clear
    // throat and an 11 diameter clevis pin. Only the grip, pigment and
    // edge highlights are exaggerated for readability in a small viewport.
    internal const uint Forging = 0xDF5423;
    internal const float PinRadius = 5.5f;
    internal static readonly Vector3 Pin = new(-97,-29,0);
    internal static readonly Vector3 Nose = new(-130.6f,-68,0);
    internal static readonly Vector3 Catch = new(-43.6f,-11,0);

    private static void Hook(GearMesh m)
    {
        const uint Rim = 0xFF8E3B, Shadow = 0x9F381E, Cord = 0xD66F33, Canvas = 0xE2A946;
        // The pull loop goes all the way around the back of the shank.
        // The narrow doubled section parts again around the glove. It
        // never shares the rope eye, retaining pin or spring hinge.
        m.Webbing(Canvas, 0x8D5631, 0xFFEABC,
            (new(-88,-89,0), 9, 1.5f), (new(-85,-89,-9), 9, 1.5f),
            (new(-79,-89,-15), 9, 1.5f), (new(-70,-88,-16), 9, 1.5f),
            (new(-61,-83,-14), 9, 1.5f), (new(-53,-75,-9), 9, 1.5f),
            (new(-44,-63,-2), 9, 1.6f), (new(-37,-53,-2), 9, 1.6f),
            (new(-32,-41,-9), 10, 2), (new(-29,-24,-35), 11, 2),
            (new(-21,-13,-55), 11, 2), (new(-10,-5,-62), 11, 3),
            (new(-3,-1,-60), 12, 4), (new(0,0,-51), 13, 7),
            (new(0,0,-37), 13, 9), (new(0,0,37), 13, 9),
            (new(0,0,51), 13, 7), (new(-3,-1,60), 12, 4),
            (new(-10,-5,62), 11, 3), (new(-21,-13,55), 11, 2),
            (new(-29,-24,35), 11, 2), (new(-32,-41,9), 10, 2),
            (new(-37,-53,2), 9, 1.6f), (new(-44,-63,2), 9, 1.6f),
            (new(-53,-75,9), 9, 1.5f), (new(-61,-83,14), 9, 1.5f),
            (new(-70,-88,16), 9, 1.5f), (new(-79,-89,15), 9, 1.5f),
            (new(-85,-89,9), 9, 1.5f));
        for (int s=-1;s<=1;s+=2)
        {
            m.Rod(0xFFF0BA,new(-43,-51,3.7f*s),new(-38,-65,3.7f*s),.64f,5);
            m.Rod(0xFFF0BA,new(-33,-58,3.7f*s),new(-48,-58,3.7f*s),.64f,5);
        }

        // Cable eye and wear thimble sit between the two fork ears.
        var end = HandSpace.Swivel * 1000;
        m.Sweep(Seal, Vector3.UnitZ, 10, (end, 8.5f), (new(-160,-20,0), 8),
            (new(-154,-21,0), 7));
        m.Sweep(Steel, Vector3.UnitZ, 10, (new(-158,-20,0), 8), (new(-155,-20.5f,0), 10.5f),
            (new(-139,-22,0), 10.5f), (new(-136,-22,0), 9.5f));
        m.Rod(Iron, new(-150,-21,0), new(-148,-21.2f,0), 10.7f, 10);
        m.Rod(Iron, new(-145,-21.5f,0), new(-143,-21.7f,0), 10.7f, 10);
        m.Sweep(Edge, Vector3.UnitZ, 10, (new(-136,-22,0), 2), (new(-109,-19,0), 2.5f),
            (new(-98,-19,0), 2.5f), (new(-92,-22,0), 2.5f), (new(-89,-29,0), 2.5f),
            (new(-93,-36,0), 2.5f), (new(-100,-38,0), 2.5f), (new(-112,-35,0), 2.5f),
            (new(-136,-24,0), 2));
        m.Sweep(Cord, Vector3.UnitZ, 10, (new(-139,-17,0), 5), (new(-111,-12,0), 5),
            (new(-97,-12,0), 5), (new(-87,-17,0), 5), (new(-82,-28,0), 5),
            (new(-87,-40,0), 5), (new(-98,-45,0), 5), (new(-112,-42,0), 5),
            (new(-139,-27,0), 5));

        // Forge a load seat directly under the pin. The shoulder broadens
        // into the heel and narrows again to a turned-in point at the mouth.
        m.Sweep(Forging, Vector3.UnitZ, 12, (new(-97,-48,0), 10), (new(-88,-54,0), 13),
            (new(-79,-63,0), 14.5f), (new(-73,-77,0), 13), (new(-71,-92,0), 13),
            (new(-73,-107,0), 14), (new(-81,-121,0), 15), (new(-97,-129.4f,0), 15),
            (new(-112,-128,0), 14), (new(-125,-122,0), 12), (new(-134,-111,0), 11),
            (new(-137,-96,0), 8), (new(-136,-82,0), 7), (new(-134,-73,0), 5),
            (Nose, 3));
        for (int s=-1;s<=1;s+=2)
        {
            float front=s<0 ? -18 : 7;
            m.Slab(Forging,-97,-34,front,front+11,28,38,13,2,Rim);
            m.Rod(Shadow,Pin+Vector3.UnitZ*(17*s),Pin+Vector3.UnitZ*(19*s),9.25f,12);
            m.Rod(Iron,Pin+Vector3.UnitZ*(19*s),Pin+Vector3.UnitZ*(20*s),8.25f,12);
            m.Sweep(Rim,Vector3.UnitZ,6,(new(-74,-104,13*s),1.2f),
                (new(-82,-120,14*s),1.3f),(new(-97,-127,14*s),1.5f),
                (new(-111,-126,13*s),1.4f),(new(-124,-120,11*s),1.3f),
                (new(-133,-109,10*s),1));
        }
        m.Rod(Steel,Pin-Vector3.UnitZ*22,Pin+Vector3.UnitZ*26,PinRadius,12);
        m.Rod(Edge, Pin-Vector3.UnitZ*20,Pin-Vector3.UnitZ*23,7.8f,12);
        // Plain head at one side, split retainer at the far end.
        m.Sweep(Edge,Vector3.UnitZ,6,(new(-92,-39,23),1),(new(-96,-34,23),1),
            (new(-96,-22,23),1),(new(-94,-20,23),1),(new(-97,-17,23),1),
            (new(-100,-20,23),1),(new(-98,-22,23),1),(new(-98,-34,23),1),(new(-103,-40,23),1));
        var pivot = HandSpace.Hinge * 1000;
        m.Rod(Iron,pivot-Vector3.UnitZ*17,pivot+Vector3.UnitZ*17,4.4f,12);
        m.Rod(Brass,pivot-Vector3.UnitZ*18,pivot+Vector3.UnitZ*18,2.8f,10);
    }

    private static void Gate(GearMesh m)
    {
        // A folded plate swings inside the bowl and seats behind the tip.
        m.Sweep(Steel,Vector3.UnitZ,8,(new(0,0,0),4),(new(-11,-2,0),4),
            (new(-31,-7,0),3.5f),(Catch,2.4f));
        for (int s=-1;s<=1;s+=2)
        {
            m.Rod(Edge,new(-8,0,3*s),new(-42,-9,2*s),1.1f,6);
            m.Rod(Iron,new(-8,-4,3*s),new(-42,-13,2*s),1,6);
            m.Rod(Steel,new(0,0,12*s),new(0,0,16*s),6.4f,12);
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
