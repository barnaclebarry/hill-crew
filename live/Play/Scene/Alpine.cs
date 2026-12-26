#nullable enable
using System;
using System.Windows.Media.Media3D;
using V = System.Numerics.Vector3;
using static System.MathF;
using static HillCrew.Play.Mesh;

namespace HillCrew.Play;

internal static class Alpine
{
    private const uint Fir = 0x21615B, Moss = 0x46765C, Mint = 0x689358,
        Bark = 0x7F553F, Chalk = 0xFFEBBA, Gravel = 0xD4AB76, Grass = 0x93AB58;
    private static readonly uint[] Stones = { 0xC49C70, 0xE5C38F, 0xB68B5F, 0xDBC192 };
    private static readonly uint[] Slopes = { 0x73979A, 0x75949F, 0x87A5A8, 0x537E8F };

    // Safe to share between both cameras. All returned static models are frozen.
    internal static readonly Model3D Ground = Pad();
    internal static readonly Model3D[] Border = { Edge(0), Edge(1), Edge(2), Edge(3) };

    private static Model3D Pad()
    {
        var m = new Mesh();
        var rng = new Random(731);
        float Roll(float lo, float hi) => lo + (hi - lo) * rng.NextSingle();
        V x = V.UnitX, z = V.UnitZ, y = V.UnitY;
        // Keep grass out from under the pad, avoiding z fighting on lower-precision GPUs.
        for (int side = 0; side < 4; ++side)
        {
            V n = V.Transform(z, Turn(90 * side)), w = V.Cross(y, n);
            m.Quad(Grass, 17 * (n - w), 17 * (n + w), 94 * (n + w), 94 * (n - w), y);
        }
        m.Quad(Gravel, -17 * x - 17 * z + .001f * y, 17 * x - 17 * z + .001f * y, 17 * x + 17 * z + .001f * y, -17 * x + 17 * z + .001f * y, y);
        // Roughened edge, washed gravel patches and scuffs on the launch lanes.
        for (int side = 0; side < 4; side++)
        {
            V n = V.Transform(z, Turn(90 * side)), w = V.Cross(y, n);
            for (int i = -34; i <= 34; i++)
            {
                V p = n * 16.9f + w * (i * .5f);
                m.Oval(i % 3 == 0 ? 0x9CAF5Bu : Grass, p + y * Roll(.003f, .009f), Roll(.8f, 2.2f), Roll(.8f, 2.2f), 7);
                if (Abs(i) <= 27 && i % 2 == 0)
                {
                    V c = n * 14 + w * (i * .5f) + y * .018f;
                    m.Quad(Chalk, c - .037f * n - .33f * w, c - .037f * n + .33f * w, c + .037f * n + .33f * w, c + .037f * n - .33f * w, y);
                }
            }
        }
        for (int i = 0; i < 290; i++)
        {
            V p = new(Roll(-14.6f, 14.6f), Roll(.002f, .004f), Roll(-14.6f, 14.6f));
            m.Oval(i % 3 == 0 ? 0xDBB682u : 0xCFA573u, p, Roll(.17f, 1.33f), Roll(.18f, .85f), 7);
        }
        for (int i = 0; i < 1500; i++)
        {
            V p = new(Roll(-15, 15), Roll(.004f, .006f), Roll(-15, 15));
            float r = Roll(.013f, .072f);
            m.Tri(Stones[i % 4], p - r * x, p + r * x, p + r * (z + .24f * x), y);
        }
        foreach (float cx in new[] { 0, 3.1f })
        {
            foreach (int s in new[] { -1, 1 })
            {
                float ox = cx + .868f * s;
                for (int t = 0; t < 56; t++)
                {
                    float d = -1.25f - .185f * t;
                    V p = new(ox + .20f * Sin(.42f * d), .007f, d);
                    m.Quad(0xBB9265, p - .16f * x, p - .16f * x + .08f * z, p + .16f * x + .14f * z, p + .16f * x + .06f * z, y);
                }
                V c = new(cx + s * 1.19f, .019f, -2.31f);
                m.Quad(Chalk, c, c - s * .43f * x, c - s * .43f * x + .067f * z, c + .067f * z, y);
                m.Quad(Chalk, c, c + .61f * z, c + .61f * z - .067f * s * x, c - .067f * s * x, y);
            }
        }
        // Jagged snowy skyline behind two layers of blue foothills.
        for (int i = 0; i < 35; i++)
        {
            V radial = V.Transform(z, Turn(i * 360f / 35));
            V w = V.Cross(y, radial);
            V basePoint = radial * Roll(65, 75);
            V top = basePoint + y * Roll(5.2f, 12.8f) + w * Roll(-7, 7);
            V a = basePoint - w * Roll(17, 28), b = basePoint + w * Roll(17, 28), foot = basePoint - radial * 18;
            m.Tri(Slopes[i % 4], a, foot, top, -radial);
            m.Tri(Slopes[(i + 2) % 4], foot, b, top, -radial);
            V drift = V.Lerp(top, foot, .36f) - .08f * radial;
            m.Tri(0xE8EBDE, V.Lerp(top, a, .22f) - .08f * radial, drift, top, -radial);
            m.Tri(0xD3E2DC, V.Lerp(top, b, .26f) - .08f * radial, drift, top, -radial);
            m.Tube(i % 2 == 0 ? 0x77A496u : 0x709988u, 44 * radial - 4 * y, 49 * radial + Roll(1.9f, 4.2f) * y,
                Roll(13, 21), 7, 1);
        }
        for (int i = 0; i < 87; i++)
        {
            V radial = V.Transform(z, Turn(i * 360f / 87));
            V p = radial * Roll(34, 39);
            m.Tube(0x477964, p, p + y * Roll(2, 5.4f), Roll(1.1f, 2.9f), 6, 0);
        }
        return m.Finish();
    }

    private static Model3D Edge(int side)
    {
        var m = new Mesh();
        var rng = new Random(910 + side);
        float Roll(float lo, float hi) => lo + (hi - lo) * rng.NextSingle();
        V y = V.UnitY, n = V.Transform(V.UnitZ, Turn(side * 90)), w = V.Cross(y, n);
        V At(float u, float v) => w * u + n * v;
        for (int i = 0; i < 22; i++)
        {
            V root = At(Roll(-22, 22), Roll(19.5f, 28));
            float h = Roll(2.3f, 5.3f);
            m.Oval(0x718543, root + y * .015f, .33f * h, .25f * h);
            m.Tube(Bark, root, root + 1.6f * y, .18f, 5);
            Crown(m, root + y * .65f, h, .243f * h, i % 3 == 0);
        }
        for (int k = -7; k <= 7; k++)
        {
            V p = At(k * 2.5f, 17.85f);
            m.Box(Bark, p + .44f * y, new(.15f, .91f, .15f));
            m.Box(Chalk, p + .85f * y, new(.16f, .14f, .16f));
            if (k < 7)
            {
                V a = p + y * .74f;
                V b = a + w * 2.5f;
                m.Tube(0x7D6850, a, b, .045f, 5);
                m.Tube(0x7D6850, a - .32f * y, b - .32f * y, .045f, 5);
                if (k is -2 or -1 or 0 or 1)
                {
                    for (int j = 0; j < 5; j++)
                    {
                        V c = a + .1f * n + w * (.25f + j * .50f);
                        m.Tri(j % 2 == 0 ? 0xEF6735u : Chalk, c - .18f * w, c + .18f * w, c - .25f * y, -n);
                    }
                }
            }
        }
        for (int i = 0; i < 100; i++)
        {
            V p = At(Roll(-17.6f, 17.6f), Roll(15.8f, 19.4f));
            if (i % 6 == 0)
            {
                float r = Roll(.23f, .8f);
                m.Oval(0x757842, p + .021f * y + .16f * r * V.UnitX, 1.28f * r, 1.15f * r);
                m.Tube(0x978F77, p, p + y * r, r, 6, r * .6f);
            }
            else
            {
                uint c = i % 2 == 0 ? 0x879E40u : 0xBBBF55u;
                m.Tube(c, p, p + y * .26f + w * .13f, .083f, 4, 0);
                m.Tube(c, p, p + y * .38f - w * .05f, .085f, 4, 0);
            }
        }
        return m.Finish();
    }

    private static void Crown(Mesh m, V p, float h, float r, bool warm)
    {
        m.Tube(warm ? Moss : Fir, p, p + V.UnitY * h * .69f, r, 7, 0);
        m.Tube(warm ? Mint : Moss, p + V.UnitY * h * .25f, p + V.UnitY * h * .86f, r * .77f, 7, 0);
        m.Tube(warm ? 0x8BAD56u : Mint, p + V.UnitY * h * .51f, p + V.UnitY * h, r * .56f, 7, 0);
    }

    internal static Model3D Anchor(bool portable, float height)
    {
        var m = new Mesh();
        V y = V.UnitY, x = V.UnitX, z = V.UnitZ;
        const uint stripe = 0xFE5E28, steel = 0x34454D;
        if (portable)
        {
            m.Oval(0x967454, y * .011f, .49f, .37f);
            m.Tube(steel, V.Zero, height * y, .085f, 6);
            for (int i = 0; i < 3; i++)
            {
                V foot = V.Transform(z, Turn(120 * i)) * .42f;
                m.Tube(0xF49C22, y * (height - .16f), foot, .047f, 6);
                m.Box(steel, foot, new(.20f, .082f, .20f));
            }
            m.Arc(stripe, height * y, x, y, .159f, .045f);
            m.Arc(stripe, height * y, z, y, .159f, .045f);
        }
        else
        {
            m.Oval(0xAA8058, new(1.39f, .010f, .81f), 1.48f, .93f);
            m.Oval(0x98704E, new(.56f, .012f, .32f), .96f, .55f);
            m.Oval(0x886745, y * .015f, .58f, .49f);
            m.Tube(Bark, V.Zero, 1.46f * y, .23f, 8, .19f);
            for (int i = 0; i < 5; i++)
            {
                V root = V.Transform(z, Turn(72 * i));
                m.Tube(Bark, y * .36f, root * .45f, .14f, 5, .055f);
                m.Tube(Moss, root * .44f, root * .53f + y * .24f, .063f, 4, 0);
            }
            m.Tube(stripe, (height - .21f) * y, (height + .21f) * y, .24f, 10);
            m.Tube(Chalk, (height - .08f) * y, (height + .08f) * y, .255f, 10);
            m.Arc(steel, height * y - .26f * z, x, y, .125f, .032f);
        }
        return m.Finish();
    }

    internal static Model3D Treetop()
    {
        var m = new Mesh();
        m.Tube(Bark, V.UnitY * 1.46f, V.UnitY * 3.2f, .19f, 8, .15f);
        Crown(m, 2.47f * V.UnitY, 3.83f, 1.18f, false);
        return m.Finish();
    }
}
