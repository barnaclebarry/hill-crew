#nullable enable
using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;
using static System.MathF;

namespace HillCrew.Play;

// Geometry is authored in metres, +Z forward. Reflect Z once for WPF's right-handed view.
internal sealed class Mesh
{
    internal const float Rad = PI / 180;
    private readonly Dictionary<uint, MeshGeometry3D> groups = new();
    private static readonly Dictionary<uint, Material> paint = new();
    internal static V At(Spot p) => new(p.X, p.Y, p.Z);
    internal static Point3D Point(V p) => new(p.X, p.Y, -p.Z);
    internal static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    internal static Q Turn(float yaw) => Q.CreateFromAxisAngle(V.UnitY, yaw * Rad);

    internal static Matrix3D Pose(V p, Q turn, V scale)
    {
        Matrix3D m = Matrix3D.Identity;
        m.Scale(new Vector3D(scale.X, scale.Y, scale.Z));
        m.Rotate(new Quaternion(-turn.X, -turn.Y, turn.Z, turn.W));
        m.Translate(new Vector3D(p.X, p.Y, -p.Z));
        return m;
    }

    internal static Material ColorOf(uint color)
    {
        if (!paint.TryGetValue(color, out var material))
        {
            material = new DiffuseMaterial(new SolidColorBrush(Rgb(color)));
            material.Freeze();
            paint.Add(color, material);
        }
        return material;
    }

    // Flat normals and one mesh per paint, even for the forest.
    private void Face(uint color, V a, V b, V c, V d, V outward, bool quad)
    {
        var n = V.Cross(b - a, c - a);
        if (n.LengthSquared() < 1e-16f) return;
        n = V.Normalize(n);
        bool reverse = V.Dot(n, outward) > 0;
        if (!reverse) n = -n;
        var normal = new Vector3D(n.X, n.Y, -n.Z);
        if (!groups.TryGetValue(color, out var m)) groups.Add(color, m = new MeshGeometry3D());
        var indices = m.TriangleIndices;
        int i = m.Positions.Count;
        m.Positions.Add(Point(a)); m.Positions.Add(Point(b)); m.Positions.Add(Point(c));
        m.Normals.Add(normal); m.Normals.Add(normal); m.Normals.Add(normal);
        indices.Add(i); indices.Add(i + (reverse ? 2 : 1)); indices.Add(i + (reverse ? 1 : 2));
        if (!quad) return;
        m.Positions.Add(Point(d));
        m.Normals.Add(normal);
        indices.Add(i); indices.Add(i + (reverse ? 3 : 2)); indices.Add(i + (reverse ? 2 : 3));
    }

    internal void Tri(uint color, V a, V b, V c, V outward) => Face(color, a, b, c, default, outward, false);
    internal void Quad(uint color, V a, V b, V c, V d, V outward) => Face(color, a, b, c, d, outward, true);

    internal void Box(uint color, V center, V size, Q turn = default)
    {
        V x = V.Transform(V.UnitX * size.X / 2, turn);
        V y = V.Transform(V.UnitY * size.Y / 2, turn);
        V z = V.Transform(V.UnitZ * size.Z / 2, turn);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            End(center + sign * x, y, z);
            End(center + sign * y, z, x);
            End(center + sign * z, x, y);
        }
        void End(V p, V r, V u) => Quad(color, p - r - u, p + r - u, p + r + u, p - r + u, p - center);
    }

    // Capped low-poly frustum, long axis a -> b. A zero top radius gives a pointed cone.
    internal void Tube(uint color, V a, V b, float radius, int sides = 8, float top = -1)
    {
        if (top < 0) top = radius;
        V v = b - a;
        if (v.LengthSquared() < 1e-10f) return;
        V w = V.Normalize(v);
        V x = V.Normalize(V.Cross(Abs(w.X) > .9f ? V.UnitY : V.UnitX, w));
        V z = V.Cross(x, w);
        V prev = x;
        for (int i = 1; i <= sides; i++)
        {
            float angle = Tau * i / sides;
            V q = x * Cos(angle) + z * Sin(angle);
            V p0 = a + radius * prev, p1 = a + radius * q;
            Tri(color, a, p0, p1, -v);
            if (top == 0) Tri(color, p0, p1, b, q + prev);
            else
            {
                V r0 = b + top * prev, r1 = b + top * q;
                Quad(color, p0, p1, r1, r0, q + prev);
                Tri(color, b, r0, r1, v);
            }
            prev = q;
        }
    }

    internal void Oval(uint color, V center, float rx, float rz, int sides = 12)
    {
        V prior = new(rx, 0, 0);
        for (int i = 1; i <= sides; i++)
        {
            float a = i * Tau / sides;
            V next = new(rx * Cos(a), 0, rz * Sin(a));
            Tri(color, center, center + prior, center + next, V.UnitY);
            prior = next;
        }
    }

    internal void Arc(uint color, V center, V x, V y, float radius, float width,
        float start = 0, float end = 360, int sides = 12)
    {
        V On(float t) => center + radius * (x * Cos(t * Rad) + y * Sin(t * Rad));
        V last = On(start);
        for (int i = 1; i <= sides; i++)
        {
            V next = On(start + i * (end - start) / sides);
            Tube(color, last, next, width, 5);
            last = next;
        }
    }

    internal Model3D Finish()
    {
        var model = new Model3DGroup();
        foreach (var (paint, mesh) in groups)
            model.Children.Add(new GeometryModel3D(mesh, ColorOf(paint)));
        model.Freeze();
        return model;
    }

    // Shared primitive meshes. Only the model matrices move when a character animates.
    internal static MeshGeometry3D Primitive(bool round)
    {
        var m = new Mesh();
        if (!round) m.Box(0, V.Zero, V.One);
        else
        {
            V At(float t, float a) => .5f * new V(Cos(t) * Cos(a), Sin(t), Cos(t) * Sin(a));
            for (int band = -3; band < 3; band++)
                for (int slice = 0; slice < 8; slice++)
                {
                    float t = band * PI / 6, u = (band + 1) * PI / 6;
                    float a = slice * PI / 4, b = (slice + 1) * PI / 4;
                    V p = At(t, a), q = At(t, b), r = At(u, b), s = At(u, a);
                    V normal = At((t + u) / 2, (a + b) / 2);
                    if (band == -3) m.Tri(0, p, r, s, normal);
                    else if (band == 2) m.Tri(0, p, q, r, normal);
                    else m.Quad(0, p, q, r, s, normal);
                }
        }
        var mesh = m.groups[0];
        mesh.Freeze();
        return mesh;
    }
}
