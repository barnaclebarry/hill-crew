using System;
using static System.MathF;
using V = System.Numerics.Vector3;

namespace HillCrew.Foot.Studio;

internal sealed partial class Plate
{
    private static float Noise(int x, int y = 0)
    {
        uint bits = unchecked((uint)(x * 725671 + y * 822901 + 271));
        bits ^= bits >> 15;
        bits *= 0x5BD1E995;
        bits ^= bits >> 13;
        return (bits & 65535) / 65535f;
    }

    private static float Crest(float u)
    {
        float x = Floor(u);
        return Noise((int)x) * (x + 1 - u) + Noise((int)x + 1) * (u - x);
    }

    private static float Pine(float u, float y)
    {
        float split = u - Floor(u);
        float t = Noise((int)u);
        float dy = y / (.55f + .45f * t);
        float span = .026f + .28f * dy + .068f * (dy * 6 - Floor(dy * 6));
        return dy >= 0 && Abs(split - .31f - .38f * t) < span ? 1 : 0;
    }

    private readonly record struct Range(float Peak, float Ridge, float Wood, float Valley);

    private static Range Sky(float x)
    {
        float valley = 1 - Sat(Abs(x - .54f) * 2);
        float Summit(float u) => .04f + .11f * valley + .19f * Crest(11 * u + 7) +
            .053f * Crest(43 * u) + .022f * Crest(133 * u) + .009f * Crest(550 * u);
        float peak = Summit(x);
        float ridge = .16f + .18f * valley + .123f * Crest(12 * x + 35) + .045f * Crest(x * 100);
        float wood = .24f + .21f * valley + .085f * Crest(17 * x);
        return new(peak, ridge, wood, valley);
    }

    private V SkyColor(Range r, float x, float y)
    {
        float u = x * w / h;
        float radius = Sqrt(Pow((x - .49f) * w / h, 2) + Pow(y - .238f, 2));
        float cloud = .004f * Crest(x * 170) + .029f * Crest(x * 14) + .023f * Crest(x * 5);
        V sky = night ? V.Lerp(RGB(0x08182D), RGB(0x46698B), Sat(y * 1.8f)) :
            V.Lerp(RGB(0x85ABB9), RGB(0xFFDE9D), Smooth((y + .05f) * 3.35f));
        if (y < r.Peak)
        {
            if (Abs(y - .095f - cloud) < .022f && x > .12f && x < .33f ||
                Abs(y - .031f - cloud) < .012f && x > .57f ||
                Abs(y + cloud - .235f) < .011f && x < .74f)
                sky = V.Lerp(sky, RGB(0xFFF1C8), night ? .07f : .43f);
            if (night && Noise((int)(u * 345), (int)(y * 345)) > .9991f) sky += new V(104,145,182);
            if (radius < .092f) sky = RGB(night ? 0xC9ECFFu : 0xFFFFE5u);
            return sky + new V(48,29,9) * (night ? .16f : 1) * Exp(-radius * 5);
        }
        if (y < r.Ridge)
        {
            var rock = RGB(night ? 0x22364Fu : 0xBD8886u);
            float ridge = Crest(x * 29 - y * 9);
            float bright = Smooth(.35f + 2.9f * (.5f - ridge));
            if (y < r.Peak + .012f + .074f * Crest(72 * x + 5 * y))
                rock = V.Lerp(rock, RGB(night ? 0x61819Fu : 0xFFEDC5u), .42f + .58f * bright);
            else rock += new V(28, 16, 4) * bright;
            return rock;
        }
        if (y < r.Wood && Pine(u * 30, (y - r.Wood + .036f) / .043f) == 0)
            return RGB(night ? 0x1C2B40u : 0x946F79u) + new V(22, 20, 11) * Smooth((y - r.Ridge) * 14);
        if (y < r.Wood + .071f && Pine(u * 18, (y - r.Wood + .004f) / .077f) == 0)
            return RGB(night ? 0x11293Au : 0x515566u);
        if (y < .565f) return RGB(night ? 0x0B1B2Du : 0x25424Bu);
        float sparkle = Noise((int)(u * 91 + y * 72), (int)(y * 480));
        return RGB(night ? 0x293D57u : 0x5F9191u) +
            new V(81,67,32) * (sparkle > .9f ? 1 : .1f) * SaturatedMist(x);
    }

    private float SaturatedMist(float x) => (night ? .2f : 1) * Exp(-6 * Abs(x - .46f));

    private V Earth(V p)
    {
        float n = .53f * Crest(p.X * 2.1f + p.Z * 8) + .35f * Crest(p.X * 3.9f - p.Z * 12) +
            .12f * Noise((int)Floor(p.X * 27), (int)Floor(p.Z * 36 + 1.07f * p.X));
        float path = Abs(p.X * .12f - p.Z + .35f * Sin(p.X * .7f) + n * .07f);
        bool rut = Abs(path - .84f) < .16f;
        V dirt = path < 1.35f ? RGB(rut ? 0x684844u : 0x9F6451u) : RGB(0x70634C);
        float fine = Noise((int)Floor(p.X * 150), (int)Floor(p.Z * 201));
        V pigment = dirt * (.88f + .22f * n + .11f * fine);
        if (rut && n > .56f) pigment = V.Lerp(pigment, RGB(0x7C9AA0), .59f);
        float shadow = 0;
        foreach (var spot in contact)
        {
            V d = (spot.P - p) / spot.Size;
            shadow = Max(shadow, Sat(1 - d.X * d.X - d.Z * d.Z));
        }
        return Lit(p, V.UnitY, pigment) * (.81f - shadow * .37f);
    }

    private V Glow(V color, int x, int y, float depth)
    {
        V a = Project(lamp), b = Project(lamp + beam * 7);
        V delta = new(x - a.X, y - a.Y, 0);
        V path = new(b.X - a.X, b.Y - a.Y, 0);
        float t = Sat(V.Dot(delta, path) / path.LengthSquared());
        float d = (delta - path * t).Length() / h;
        float angle = d / (.007f + .32f * t);
        float intensity = (1 - t) * Exp(-angle * angle * 1.54f);
        float glint = Exp(-delta.Length() * 45 / h);
        float fade = Smooth((depth - 1 / a.Z + .008f) * 9);
        return color + new V(255,205,132) * (intensity * .53f * fade + glint);
    }
}
