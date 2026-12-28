using System;
using HillCrew.V1;

namespace HillCrew.Effects;

internal enum Impact { Foot, Landing, Door, Switch, Stroke, Splash }
internal readonly record struct Hit(Impact Cue, GroundKind Ground, Vec World, float Strength, int Variant);

// Original mono effects. A material profile controls the contact transient,
// scrape, scatter of grains and the two short resonances beneath the boot.
internal static class Impacts
{
    internal const int Rate = 22050;
    private readonly record struct Texture(float Body, float Decay, float Scrape, int Grains, float Cutoff);

    private static Texture Profile(GroundKind kind) => kind switch
    {
        GroundKind.Grass => new(119, 24, .43f, 14, .49f),
        GroundKind.Dirt => new(104, 28, .24f, 10, .25f),
        GroundKind.Gravel => new(152, 32, .36f, 32, .78f),
        GroundKind.Rock => new(181, 45, .21f, 3, .70f),
        GroundKind.Mud => new(74, 43, .68f, 7, .14f),
        GroundKind.Sand => new(94, 18, .65f, 12, .36f),
        GroundKind.Snow => new(128, 25, .66f, 26, .51f),
        GroundKind.Wood => new(169, 65, .15f, 3, .44f),
        GroundKind.Metal => new(234, 73, .13f, 2, .85f),
        GroundKind.ShallowWater => new(92, 35, .80f, 29, .69f),
        _ => new(130, 32, .23f, 5, .35f)
    };

    private struct Scatter
    {
        private uint bits;
        internal Scatter(uint seed) => bits = seed | 1;
        internal float Next()
        {
            bits ^= bits << 13;
            bits ^= bits >> 17;
            bits ^= bits << 5;
            return (bits >> 8) / 16777216f;
        }
    }

    internal static float[] Make(Impact cue, GroundKind kind, int variant)
    {
        int length = cue switch
        {
            Impact.Switch => 65, Impact.Door => 440, Impact.Landing => 330,
            Impact.Stroke => 300, Impact.Splash => 430, _ => 235
        };
        var samples = new float[Rate * length / 1000];
        var random = new Scatter(0xA4301u + 7381u * (uint)kind + 349u * (uint)cue + 9829u * (uint)(variant & 3));
        float pitch = .95f + .10f * random.Next();

        // Milliseconds. Short exponential ringing for the body and latch,
        // coloured noise for contact. Fractional cutoffs shape the attack.
        void Ring(float offset, float level, float hz, float decay)
        {
            int start = (int)(offset * Rate / 1000);
            float rate = 2 * MathF.PI * hz * pitch / Rate;
            float loss = MathF.Exp(-1000 / (Rate * decay));
            for (int i = start; i < samples.Length; ++i)
            {
                samples[i] += level * MathF.Sin((i - start) * rate);
                level *= loss;
            }
        }

        void Burst(float offset, float level, float decay, float cutoff)
        {
            int start = (int)(offset * Rate / 1000);
            float loss = MathF.Exp(-1000 / (Rate * decay)), value = 0, slow = 0;
            for (int i = start; i < samples.Length && level > .0003f; ++i)
            {
                value += (2 * random.Next() - 1 - value) * cutoff;
                slow += (value - slow) * .019f;
                samples[i] += level * (value - slow);
                level *= loss;
            }
        }

        if (cue == Impact.Door)
        {
            // Striker clicks first. The seal compresses and a steel panel
            // rings down after the catch, with a smaller return click.
            Burst(0, .30f, 6, .84f);
            Ring(1, .20f, 1260, 7);
            Burst(10, .76f, 33, .25f);
            Ring(12, .52f, 81, 69);
            Ring(12, .33f, 133, 84);
            Ring(17, .22f, 211, 46);
            Ring(33, .11f, 530, 33);
            Burst(48, .25f, 8, .71f);
            Ring(49, .14f, 819, 9);
        }
        else if (cue == Impact.Switch)
        {
            Burst(0, .54f, 2.8f, .95f);
            Ring(1, .29f, 1300, 3);
            Burst(12, .46f, 4, .79f);
            Ring(12, .31f, 620, 5);
        }
        else if (cue is Impact.Stroke or Impact.Splash)
        {
            // A moving hand catches the surface and draws a trail of air
            // bubbles. Entry has a broader wash and a second sheet of spray.
            bool entry = cue == Impact.Splash;
            Burst(0, .78f, 23, .43f);
            Burst(16, .82f, entry ? 115 : 71, .14f);
            Burst(25, .44f, 50, .72f);
            if (entry) Burst(63, .85f, 60, .55f);
            for (int i = 0; i < (entry ? 45 : 23); ++i)
            {
                float at = 13 + (entry ? 280 : 195) * random.Next() * random.Next();
                float gain = .07f + .15f * random.Next();
                Burst(at, gain, 3 + 5 * random.Next(), .85f);
                Ring(at, gain * .46f, 385 + 2290 * random.Next(), 4 + 8 * random.Next());
            }
        }
        else
        {
            var texture = Profile(kind);
            float delay = 33 + 19 * random.Next();
            Burst(0, .43f, 17, texture.Cutoff);
            Ring(2, .40f, texture.Body, texture.Decay);
            Ring(4, .16f, texture.Body * 1.74f, texture.Decay * .54f);
            Burst(delay, texture.Scrape, 52, texture.Cutoff);
            Ring(delay, .19f, texture.Body * .8f, 26);
            for (int i = 0; i < texture.Grains; ++i)
            {
                float at = 3 + 146 * random.Next() * random.Next();
                float gain = .07f + .17f * random.Next();
                Burst(at, gain, 1.5f + 6 * random.Next(), texture.Cutoff);
                if (kind == GroundKind.Gravel) Ring(at, gain * .5f, 890 + 3100 * random.Next(), 4);
                if (kind is GroundKind.ShallowWater or GroundKind.Mud)
                    Ring(at, gain * .44f, (kind == GroundKind.Mud ? 195 : 550) * (1 + 2 * random.Next()), 9);
            }
            if (kind == GroundKind.Metal) { Ring(1, .22f, 581, 62); Ring(4, .15f, 1280, 52); }
            if (kind == GroundKind.Wood) Ring(1, .27f, 322, 41);
            if (kind == GroundKind.Mud) Burst(83, .65f, 46, .19f);
            if (kind == GroundKind.ShallowWater) Burst(87, .37f, 61, .54f);
            if (cue == Impact.Landing)
            {
                Ring(0, .55f, 73, 67);
                Burst(16, .73f, 52, .32f);
                Ring(23, .36f, 116, 44);
            }
        }
        for (int i = 0; i < samples.Length; ++i)
        {
            float fade = Math.Min(1, (samples.Length - 1 - i) / (Rate * .017f));
            float value = samples[i] * Math.Min(1, i / 6f) * fade;
            samples[i] = value / (1 + MathF.Abs(value));
        }
        return samples;
    }
}
