using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using V = System.Numerics.Vector3;

namespace HillCrew.Foot.Studio;

// A print illustration, independent of Unity. The landscape and utility
// vehicles exist only here. Character and equipment triangles come from src.
internal sealed partial class Plate
{
    private readonly record struct Vertex(V P, V N);
    private readonly record struct Face(Vertex A, Vertex B, Vertex C, uint Ink);
    private readonly List<Face> faces = new();
    private readonly Random random = new(928);
    private readonly int w, h;
    private readonly float focal;
    private readonly V eye, side, up, forward;
    private readonly bool night;
    private readonly V sun = V.Normalize(new V(-.8f, .82f, .35f));
    private const int S = 1200;
    private readonly float[] shade = new float[S * S];
    private readonly V sx, sy;
    private V lamp, beam;
    private bool macro;
    private readonly List<(V P, V Size)> contact = new();

    internal Plate(int width, int height, V camera, V target, float fov, bool night = false)
    {
        w = width;
        h = height;
        this.night = night;
        eye = camera;
        forward = V.Normalize(target - camera);
        side = V.Normalize(V.Cross(V.UnitY, forward));
        up = V.Cross(forward, side);
        focal = .5f * h / Tan(fov * PI / 360);
        sx = V.Normalize(V.Cross(sun, V.UnitY));
        sy = V.Cross(sx, sun);
        Array.Fill(shade, float.NegativeInfinity);
    }

    private static V RGB(uint ink) => new((ink >> 16) & 255, (ink >> 8) & 255, ink & 255);
    private static float Sat(float x) => Math.Clamp(x, 0, 1);
    private static float Smooth(float x) => Sat(x) * Sat(x) * (3 - 2 * Sat(x));
    private V Project(V point)
    {
        V p = point - eye;
        float d = 1 / V.Dot(p, forward);
        return new(w * .5f + V.Dot(p, side) * focal * d, h * .5f - V.Dot(p, up) * focal * d, d);
    }

    private V LightSpace(V p) => new(S * (.5f + V.Dot(p, sx) / 13),
        S * (.5f + V.Dot(p, sy) / 13), V.Dot(p, sun));

    private float Shadow(V point)
    {
        var v = LightSpace(point);
        int x = (int)v.X, y = (int)v.Y;
        if (x < 1 || y < 1 || x >= S - 1 || y >= S - 1) return 1;
        int lit = 0;
        for (int j = -1; j <= 1; j++)
        for (int i = -1; i <= 1; i++)
            if (shade[x + i + S * (y + j)] < v.Z + .014f) ++lit;
        return lit / 9f;
    }

    private static void Raster(Face face, V a, V b, V c, int width, int height,
        float[] z, V[] normal = null, uint[] paint = null)
    {
        if (normal != null && (a.Z <= 0 || b.Z <= 0 || c.Z <= 0)) return;
        V v = b - a, r = c - a;
        float area = v.X * r.Y - r.X * v.Y;
        if (Abs(area) < .00001f || normal != null && area < 0) return;
        int x0 = Math.Max(0, (int)Min(a.X, Min(b.X, c.X)));
        int x1 = Math.Min(width - 1, (int)Max(a.X, Max(b.X, c.X)));
        int y0 = Math.Max(0, (int)Min(a.Y, Min(b.Y, c.Y)));
        int y1 = Math.Min(height - 1, (int)Max(a.Y, Max(b.Y, c.Y)));
        for (int y = y0; y <= y1; ++y)
        for (int x = x0; x <= x1; ++x)
        {
            float dx = x + .5f - a.X, dy = y + .5f - a.Y;
            float u = (dx * r.Y - dy * r.X) / area, t = (v.X * dy - v.Y * dx) / area;
            if (u < 0 || t < 0 || u + t > 1) continue;
            int index = y * width + x;
            float d = a.Z + v.Z * u + r.Z * t;
            if (d <= z[index]) continue;
            z[index] = d;
            if (normal == null) continue;
            normal[index] = V.Normalize(face.A.N * ((1 - u - t) * a.Z) + face.B.N * (u * b.Z) + face.C.N * (t * c.Z));
            paint[index] = face.Ink;
        }
    }

    private V Lit(V point, V n, V ink)
    {
        var toward = V.Normalize(eye - point);
        float sky = Sat(n.Y * .5f + .5f), sunward = V.Dot(n, sun);
        float edge = Pow(1 - Sat(V.Dot(n, toward)), 3) * (.3f + .7f * sky);
        float scatter = Shadow(point);
        float key = Sat(.18f + sunward) * scatter;
        float rim = scatter * Sat(.31f + sunward);
        var fill = V.Lerp(new(.74f,.62f,.59f), new(.82f,.91f,.99f), sky);
        var light = fill + new V(.65f,.46f,.23f) * key;
        var shine = new V(67,77,85) * edge + new V(102,65,27) * (rim * edge);
        float spec = Pow(Sat(V.Dot(n,V.Normalize(sun + toward))), 20) * scatter;
        if (night)
        {
            light *= new V(.43f,.64f,.88f);
            shine *= .7f;
            V delta = point - lamp;
            float falloff = Smooth((V.Dot(V.Normalize(delta), beam) - .88f) * 12);
            light += new V(1.6f,1.35f,.91f) * falloff * Sat(V.Dot(-V.Normalize(delta), n));
        }
        return ink * light + shine + new V(54,44,27) * spec + new V(1,4,8);
    }

    private ProofFrame Paint()
    {
        var sheet = new ProofFrame(w, h);
        float[] z = new float[w * h];
        V[] normal = new V[z.Length];
        uint[] paint = new uint[z.Length];
        foreach (var f in faces)
        {
            Raster(f, LightSpace(f.A.P), LightSpace(f.B.P), LightSpace(f.C.P), S, S, shade);
            Raster(f, Project(f.A.P), Project(f.B.P), Project(f.C.P), w, h, z, normal, paint);
        }
        for (int x = 0; x < w; x++)
        {
            var sky = Sky(x / (float)w);
            for (int y = 0; y < h; y++)
            {
                int i = y * w + x;
                V ray = forward + ((x + .5f - w * .5f) * side + (h * .5f - y - .5f) * up) / focal;
                float ground = -ray.Y / eye.Y;
                bool road = ground > 1 / 9f && ground > z[i];
                float depth = road ? 1 / ground : z[i] > 0 ? 1 / z[i] : 32;
                V p = eye + ray * depth, color;
                if (macro && z[i] == 0)
                {
                    float a = (float)x / w, b = (float)y / h;
                    var field = V.Lerp(RGB(0x142532), RGB(0x688183), Sat(1 - .75f * a - .7f * b));
                    float shaft = Sat(1 - Abs(a + .34f * b - .44f) * 3);
                    color = field + new V(17,20,15) * shaft;
                }
                else if (road) color = Earth(p);
                else if (z[i] == 0) color = SkyColor(sky, x / (float)w, y / (float)h);
                else color = paint[i] > 0xFFFFFF ? RGB(paint[i]) : Lit(p, normal[i], RGB(paint[i]));
                if (night) color = Glow(color, x, y, depth);
                float u = x / (float)w - .5f, v = y / (float)h - .5f;
                sheet.Paint(i, color * (1.05f - .33f * (u * u + v * v)));
            }
        }
        return sheet;
    }
}
