#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace HillCrew.Hands;

// Design in millimetres about the actual grip. Split vertices on creases for the
// same clean planar highlights as the cab and outdoor workwear.
internal sealed class GearMesh
{
    internal readonly List<Vector3> Vertices = new();
    internal readonly List<uint> Tints = new();
    internal readonly List<int> Triangles = new();

    private void Vertex(Vector3 p, uint tint)
    {
        Vertices.Add(p * .001f);
        Tints.Add(tint);
    }

    private void Quad(uint paint, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int n = Vertices.Count;
        Vertex(a, paint);
        Vertex(b, paint);
        Vertex(c, paint);
        Vertex(d, paint);
        Triangles.Add(n); Triangles.Add(n + 1); Triangles.Add(n + 2);
        Triangles.Add(n); Triangles.Add(n + 2); Triangles.Add(n + 3);
    }

    private void Join(uint tint, Vector3[] a, Vector3[] b)
    {
        for (int i = 0; i < a.Length; ++i)
        {
            int j = (i + 1) % a.Length;
            Quad(tint, a[i], a[j], b[j], b[i]);
        }
    }

    private void Cap(uint tint, Vector3[] ring, bool reverse)
    {
        int n = Vertices.Count;
        foreach (var p in ring) Vertex(p, tint);
        for (int i = 2; i < ring.Length; ++i)
        {
            Triangles.Add(n);
            Triangles.Add(n + (reverse ? i : i - 1));
            Triangles.Add(n + (reverse ? i - 1 : i));
        }
    }

    // A moulded slab with rounded corners and a separate bevel catching the light.
    internal void Slab(uint paint, float x, float y, float front, float back,
        float width, float height, float radius, float bevel = 0, uint trim = 0)
    {
        Vector3[] Loop(float z, float inset)
        {
            var ring = new Vector3[12];
            for (int i = 0; i < ring.Length; ++i)
            {
                int corner = i / 3;
                float turn = MathF.PI * .25f * (2 * corner + i % 3);
                ring[i] = new Vector3(x + (corner is 0 or 3 ? 1 : -1) * (width / 2 - radius) +
                    MathF.Cos(turn) * (radius - inset),
                    y + (corner < 2 ? 1 : -1) * (height / 2 - radius) + MathF.Sin(turn) * (radius - inset), z);
            }
            return ring;
        }
        var a = Loop(front, bevel);
        var b = Loop(back, bevel);
        Cap(paint, a, true);
        Cap(paint, b, false);
        if (bevel == 0) { Join(paint, a, b); return; }
        var inner = Loop(front + bevel, 0);
        var outer = Loop(back - bevel, 0);
        Join(trim == 0 ? paint : trim, a, inner);
        Join(paint, inner, outer);
        Join(paint, outer, b);
    }

    // The guide is normal to the bend plane. A constant profile would make a
    // recovery hook look like bent wire, so every station can have its own radius.
    internal void Sweep(uint paint, Vector3 guide, int facets, params (Vector3 At, float Radius)[] path)
    {
        Vector3[]? previous = null;
        var normal = guide;
        for (int i = 0; i < path.Length; ++i)
        {
            var axis = Vector3.Normalize(path[Math.Min(i + 1, path.Length - 1)].At - path[Math.Max(i - 1, 0)].At);
            var u = Vector3.Normalize(Vector3.Cross(normal, axis));
            var v = Vector3.Cross(axis, u);
            normal = v; // carry each cross-section through the bend without twisting its facets
            var ring = new Vector3[facets];
            for (int j = 0; j < facets; ++j)
            {
                float angle = 2 * MathF.PI * j / facets;
                ring[j] = path[i].At + (u * MathF.Cos(angle) + v * MathF.Sin(angle)) * path[i].Radius;
            }
            if (previous == null) Cap(paint, ring, true);
            else Join(paint, previous, ring);
            previous = ring;
        }
        Cap(paint, previous!, false);
    }

    internal void Rod(uint paint, Vector3 a, Vector3 b, float radius, int sides = 8) =>
        Sweep(paint, MathF.Abs(Vector3.Normalize(b - a).X) < .8f ? Vector3.UnitX : Vector3.UnitY,
            sides, (a, radius), (b, radius));

    // Thick woven tape. Follow the folded edges continuously as the strap
    // passes through the fist and flattens against the clevis pin.
    internal void Webbing(uint cloth, uint edge, uint thread,
        params (Vector3 At, float HalfWidth, float HalfDepth)[] path)
    {
        Vector3[]? previous = null;
        for (int i = 0; i < path.Length; ++i)
        {
            var (p, w, d) = path[i];
            var axis = Vector3.Normalize(path[Math.Min(i + 1, path.Length - 1)].At - path[Math.Max(i - 1, 0)].At);
            var normal = Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitY));
            var width = Vector3.Cross(normal, axis);
            Vector3 Corner(float u, float v) => p + width * (u * w) + normal * (v * d);
            var ring = new[] { Corner(-1, -.54f), Corner(-.86f, -1), Corner(-.68f, -1),
                Corner(-.54f, -1), Corner(.54f, -1), Corner(.68f, -1), Corner(.86f, -1),
                Corner(1, -.54f), Corner(1, .54f), Corner(.86f, 1), Corner(.68f, 1),
                Corner(.54f, 1), Corner(-.54f, 1), Corner(-.68f, 1), Corner(-.86f, 1), Corner(-1, .54f) };
            if (previous == null) Cap(edge, ring, true);
            else for (int k = 0; k < ring.Length; ++k)
            {
                int j = (k + 1) % ring.Length;
                uint color = (k % 8) switch { 0 or 6 or 7 => edge, 2 or 4 => thread, _ => cloth };
                Quad(color, previous[k], previous[j], ring[j], ring[k]);
            }
            previous = ring;
        }
        Cap(edge, previous!, false);
    }

    // Silk-screened and inlaid graphics. These sit on the button mesh and move with the switch.
    internal void Ink(uint tint, float x, float y, float x2, float y2, float width, float z)
    {
        var a = new Vector3(x, y, z);
        var b = new Vector3(x2, y2, z);
        var dir = Vector3.Normalize(b - a);
        var pad = Vector3.Cross(dir, Vector3.UnitZ) * (.5f * width);
        a -= dir * (.42f * width);
        b += dir * (.42f * width);
        Quad(tint, a - pad, b - pad, b + pad, a + pad);
    }
}
