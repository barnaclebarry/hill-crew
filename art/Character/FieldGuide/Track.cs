using System;
using HillCrew.Hands;
using static System.MathF;
using static HillCrew.Foot.Skeleton;
using V = System.Numerics.Vector3;

namespace HillCrew.Foot.Studio;

internal sealed partial class Plate
{
    private void Mesh(GearMesh geometry, Link root, V offset = default)
    {
        var order = geometry.Triangles;
        V At(int index) => root.Point(geometry.Vertices[order[index]] + offset);
        for (int i = 0; i < order.Count; i += 3)
        {
            V p = At(i), q = At(i + 1), r = At(i + 2);
            V n = V.Normalize(V.Cross(q - p, r - p));
            if (float.IsFinite(n.X))
                faces.Add(new(new(p, n), new(q, n), new(r, n), geometry.Tints[order[i]]));
        }
    }

    // Generic illustration prop. All dimensions below are in millimetres.
    private V Truck(Link root, uint body, uint roof)
    {
        var m = new GearMesh();
        contact.Add((root.P, new(1.93f,1,1.95f)));
        const uint iron = 0x30313A, black = 0x151B27, rim = 0xB8B1A1, glass = 0x263E4A;
        m.Slab(black, 0, 520, -1970, 1920, 1540, 338, 54, 35);
        m.Slab(body, 0, 892, -1920, 1700, 1690, 605, 85, 41);
        m.Slab(body, 0, 996, 1440, 1850, 1590, 436, 72, 41);
        m.Slab(body, 0, 1188, 362, 1760, 1460, 122, 32, 23);
        m.Slab(glass, 0, 1492, -1802, 510, 1510, 650, 70, 36);
        m.Slab(iron, 0, 1484, 439, 519, 1500, 587, 35, 16);
        m.Slab(glass, 0, 1498, 486, 535, 1420, 505, 27, 12);
        m.Slab(0x4F646D, 0, 1660, 525, 540, 1383, 142, 22, 7);
        m.Slab(roof, 0, 1840, -1860, 612, 1590, 136, 52, 30);
        m.Slab(black, 0, 1722, 536, 550, 183, 53, 18, 6);
        m.Slab(black, 0, 1323, 172, 534, 156, 26, 12);
        m.Slab(iron, 0, 715, 1534, 1930, 611, 239, 35, 15);
        m.Slab(iron, 0, 985, 1840, 1870, 940, 274, 30, 10);
        for (int i = -5; i <= 5; ++i)
            m.Slab(black, i * 79, 985, 1864, 1880, 45, 209, 8, 5);
        m.Slab(iron, 0, 677, 1700, 1950, 1760, 216, 50, 22);
        m.Slab(rim, 0, 705, 1910, 1977, 479, 123, 27, 15);
        m.Slab(black, 0, 705, 1962, 1990, 396, 68, 17, 11);
        for (int s = -1; s <= 1; s += 2)
        {
            m.Slab(body, s * 724, 1490, -1850, -1690, 120, 644, 19);
            m.Rod(black, new(s * 352 - 12, 1246, 557), new(s * 296 - 210, 1300, 557), 8);
            m.Rod(black, new(s * 307 - 273, 1294, 557), new(s * 324 + 277, 1335, 557), 11);
            m.Slab(iron, s * 851, 890, -647, -629, 12, 491, 3);
            m.Slab(iron, s * 851, 890, 453, 472, 12, 491, 3);
            m.Rod(black, new(s * 565, 770, 1930), new(s * 565, 920, 1987), 35);
            m.Rod(black, new(s * 550, 911, 1989), new(s * 486, 1210, 1989), 35);
            m.Rod(black, new(s * 502, 1210, 1989), new(0, 1210, 1989), 34);
            m.Rod(black, new(s * 538, 971, 1989), new(0, 971, 1989), 17);
            m.Slab(body, s * 736, 1490, -659, -538, 93, 644, 19);
            m.Slab(body, s * 733, 1490, 406, 535, 102, 644, 19);
            m.Slab(roof, s * 846, 1067, -1855, 1715, 21, 56, 9);
            m.Slab(iron, s * 865, 550, -830, 830, 135, 98, 30, 12);
            m.Slab(iron, s * 854, 1120, -496, -315, 37, 52, 13);
            m.Rod(iron, new(s * 744, 1280, 473), new(s * 1012, 1330, 419), 17);
            m.Slab(iron, s * 1020, 1398, 369, 452, 155, 183, 24, 9);
            m.Rod(iron, new(s * 612, 988, 1830), new(s * 612, 988, 1888), 144, 16);
            m.Rod(rim, new(s * 612, 988, 1887), new(s * 612, 988, 1903), 122, 16);
            m.Rod(0x1FFE8AD, new(s * 612, 988, 1901), new(s * 612, 988, 1911), 93, 18);
            m.Slab(0x1ECA049, s * 702, 812, 1829, 1870, 121, 47, 12);
            m.Rod(0xBD4525, new(s * 540, 680, 1964), new(s * 540, 582, 2019), 23);
            m.Rod(0xBD4525, new(s * 626, 680, 1964), new(s * 626, 582, 2019), 23);
            m.Rod(0xBD4525, new(s * 516, 577, 2019), new(s * 648, 577, 2019), 23);
            for (int a = -1; a <= 1; a += 2)
            {
                int z = a * 1224;
                contact.Add((root.Point(.84f * s,0,z * .001f), new(.57f,1,.42f)));
                V Wheel(int x, float dy = 0, float dz = 0) => new(s * x, 433 + dy, z + dz);
                m.Slab(iron, s * 853, 904, z - 493, z + 493, 294, 132, 42, 29);
                m.Sweep(black, V.UnitY, 24, (Wheel(627), 356), (Wheel(681), 410),
                    (Wheel(923), 410), (Wheel(980), 356));
                m.Rod(iron, Wheel(975), Wheel(987), 262, 16);
                m.Rod(rim, Wheel(987), Wheel(999), 219, 16);
                m.Rod(iron, Wheel(998), Wheel(1017), 95, 10);
                for (int k = 0; k < 25; k++)
                {
                    float t = k * Tau / 25;
                    m.Rod(0x1D2330, Wheel(666, 402 * Cos(t), 402 * Sin(t)),
                        Wheel(932, 402 * Cos(t + .054f), 402 * Sin(t + .054f)), 34, 6);
                    if (k >= 7) continue;
                    float u = k * Tau / 7;
                    m.Rod(iron, Wheel(996, 146 * Cos(u), 146 * Sin(u)),
                        Wheel(1008, 146 * Cos(u), 146 * Sin(u)), 37);
                }
            }
        }
        Mesh(m, root);
        return root.Point(0, .705f, 1.99f);
    }

    private void Track()
    {
        var m = new GearMesh();
        uint[] stones = { 0x985F46, 0x57433A, 0x62504C, 0x43373A, 0x9A7A62 };
        float Next() => random.NextSingle();
        for (int i = 0; i < 360; i++)
        {
            float x = (Next() - .5f) * 12500, z = Next() * 7000 - 1300;
            float r = 13 + 45 * Next() * Next() + (Abs(x) > 1900 ? Next() * 137 : 0);
            m.Rod(stones[i % 5], new(x, -r * .7f, z), new(x + r * .7f, -r * .45f, z), r, 5);
            if (Abs(x) < 990 || i % 3 != 1) continue;
            for (int j = 0; j < 7; ++j)
                m.Rod(j % 2 == 1 ? 0xB88641u : 0x795C38u, new(x, 0, z),
                    new(x + 42 * (j - 3), 34 + 120 * Next(), z + 23 * j), 10, 3);
        }
        for (int s = -1; s <= 1; s += 2)
        for (int i = 0; i < 26; ++i)
        {
            float x = s * (2350 + Next() * 8500), z = 4200 + Next() * 4600;
            float height = 1280 + 6800 * Next();
            if (Abs(x) < 4800) height *= .47f;
            m.Rod(0x423134, new(x, 0, z), new(x, height * .78f, z), height * .016f, 5);
            for (int j = 0; j < 7; ++j)
            {
                float y = height * (.17f + .104f * j), r = (.177f - .018f * j) * height;
                m.Sweep(j % 2 == 0 ? 0x1F4246u : 0x21383Eu, V.UnitZ, 7,
                    (new(x, y, z), r), (new(x - 14, y + r * 2.45f, z), 3));
            }
        }
        Mesh(m, new(V.Zero, System.Numerics.Quaternion.Identity));
    }
}
