#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Effects;

// Use the one accepted contact for both effects. A busy voice pool cannot
// mute the ripple and a stripped particle projection cannot mute the sound.
public sealed partial class FieldEffects
{
    private readonly HashSet<int> swimming = new();
    private readonly record struct Ring(Vec Point, float Force, long Start, long Last);
    private readonly List<Ring> waves = new(24);
    private WaterParticles? water;
    private bool skipParticles;
    internal StepHeard? LastSurface { get; private set; }
    internal string? SurfaceCue { get; private set; }
    internal int SurfaceCount { get; private set; }
    internal int RippleCount { get; private set; }
    internal int SprayCount { get; private set; }
    internal int ActiveRipples => waves.Count;
    internal bool StockRipple => water?.StockRipple == true;
    internal bool StockSpray => water?.StockSpray == true;

    // Use the confirmed peer pose even if its rendered copy is still
    // interpolating through the last few centimetres of the shore.
    private void ObserveWater(Pose pose)
    {
        if (pose.Water == WaterMotion.Swimming) swimming.Add(pose.Player);
        else swimming.Remove(pose.Player);
    }

    private void SurfaceContact(StepHeard heard, Truck home, Impact cue)
    {
        var step = heard.Value;
        LastSurface = heard;
        SurfaceCue = cue.ToString();
        ++SurfaceCount;
        if (skipParticles) return;
        try
        {
            water ??= new WaterParticles(bus.FindTruck(home));
            long now = bus.Current.NowMs;
            float force = Math.Min(1, step.Strength);
            var ring = new Ring(step.World, force, now, now);
            Draw(ring, 0);
            ++RippleCount;
            if (waves.Count == 24) waves.RemoveAt(0);
            waves.Add(ring);
            SprayCount += water.Spray(step.World, force, heard.Sequence);
        }
        catch (Exception e) { DisableParticles(e); }
    }

    private void Draw(Ring ring, float age)
    {
        float t = 1 - age;
        // Expansion slows and the rim thins as its energy dissipates.
        float diameter = .15f + (.40f + .72f * ring.Force) * (1 - t * t);
        water!.Ripple(ring.Point, diameter, (byte)((60 + 58 * ring.Force) * t * t));
    }

    private void UpdateRipples(Frame frame)
    {
        if (waves.Count == 0) return;
        try
        {
            for (int i = waves.Count - 1; i >= 0; --i)
            {
                var wave = waves[i];
                long ms = frame.NowMs - wave.Start;
                if (ms >= 650) { waves.RemoveAt(i); continue; }
                if (frame.NowMs - wave.Last < 33) continue;
                Draw(wave, ms / 650f);
                waves[i] = wave with { Last = frame.NowMs };
            }
        }
        catch (Exception e) { DisableParticles(e); }
    }

    private void DisableParticles(Exception e)
    {
        skipParticles = true;
        waves.Clear();
        water?.Dispose();
        water = null;
        bus.Report("Water", "Particle effects unavailable (" + e.GetType().Name + ")");
    }

    private void ClearRipples()
    {
        swimming.Clear();
        waves.Clear();
        skipParticles = false;
        water?.Dispose();
        water = null;
        LastSurface = null;
        SurfaceCue = null;
        SurfaceCount = RippleCount = SprayCount = 0;
    }
}
