#nullable enable
using System;
using System.Numerics;
using HillCrew.Hooks;
using HillCrew.V1;

namespace HillCrew.Hands;

/// <summary>The loose end has no Obi attachment, collider or joint. Drape only the display cable.</summary>
internal sealed class CableDrape
{
    internal const int Count = 13;
    private const float Radius = .0085f;
    private readonly Vector3[] points = new Vector3[Count], velocity = new Vector3[Count];
    private readonly (Vector3 At, float? Y, long Until)[] floor = new (Vector3, float?, long)[Count];
    private long last = -1;
    internal int Supported { get; private set; }
    internal float Sag { get; private set; }

    internal void Update(HookLine hint, Vec eye, long now, Span<Vec> path, Func<Vec, float?>? probe)
    {
        var a = HandSpace.Point(hint.Socket.World);
        var b = HandSpace.Point(eye);
        // Keep the authoritative sample for aim and range. The display endpoint can be the
        // swivel of the first-person hook, which moves by several centimetres during a reach.
        var display = hint with { Hand = hint.Hand with { World = eye } };
        display.Sample(path);
        long elapsed = now - last;
        bool reset = last < 0 || elapsed is < 0 or > 175 ||
            Vector3.DistanceSquared(a, points[0]) + Vector3.DistanceSquared(b, points[^1]) > 6;
        if (elapsed == 0 && !reset && a == points[0] && b == points[^1])
        {
            for (int i = 1; i < Count - 1; ++i) path[i] = HandSpace.Game(points[i]);
            return;
        }
        points[0] = a;
        points[^1] = b;
        Supported = 0;
        Sag = 0;
        float dt = elapsed * .001f;
        last = now;
        float slack = MathF.Min(.45f, MathF.Min(Vector3.Distance(a, b) * .16f, display.RemainingMetres * .25f));
        for (int i = 1; i < Count - 1; ++i)
        {
            float t = i / (Count - 1f), mid = 4 * t * (1 - t);
            var target = HandSpace.Point(path[i]);
            ref var p = ref points[i];
            ref var v = ref velocity[i];
            if (reset) { p = target; v = default; }
            else
            {
                // Closed-form damped oscillator around the game's free-rope profile.
                // The middle lags further behind a moving grip. Pins have no lag.
                float frequency = 25 - mid * 15, damping = frequency * .7f;
                float decay = MathF.Exp(-damping * dt);
                float c = MathF.Cos(frequency * dt), s = MathF.Sin(frequency * dt) / frequency;
                var gap = p - target;
                var offset = decay * (gap * c + (v + gap * damping) * s);
                v = decay * (v * c - (v * damping + gap * (damping * damping + frequency * frequency)) * s);
                float limit = slack * mid;
                if (offset.LengthSquared() > limit * limit)
                {
                    offset = Vector3.Normalize(offset) * limit;
                    v *= .5f;
                }
                p = target + offset;
            }
            // A loose span hangs below the chord between its two pins. Lowering the
            // grip can leave both the spring and a cached contact above that span.
            float chord = a.Y + t * (b.Y - a.Y);
            if (p.Y > chord)
            {
                p.Y = chord;
                v.Y = MathF.Min(0, v.Y);
            }
            ref var support = ref floor[i];
            if (probe != null && (reset || now >= support.Until || support.Y > chord ||
                Vector3.DistanceSquared(p, support.At) > .04f))
            {
                // The downward ray can start over the truck deck. Cache a miss for
                // hits above the chord so raising the hand can't revive a deck hit.
                float? hit = probe(HandSpace.Game(p));
                support = (p, hit <= chord ? hit : null, now + 65 + i * 5);
            }
            if (probe != null && support.Y is float height && p.Y < height + Radius)
            {
                p.Y = MathF.Min(chord, height + Radius);
                v.Y = MathF.Max(0, v.Y);
                ++Supported;
            }
            Sag = MathF.Max(Sag, chord - p.Y);
            path[i] = HandSpace.Game(p);
        }
    }
}
