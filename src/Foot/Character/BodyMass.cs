using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Common point masses for the supported rider and the released body.
// Clothed design mass in kg. The same constant applies to every jacket.
// Split each limb segment evenly across its end joints, with boot mass
// at the ankle. Trunk, pelvis and head together account for 46 kg.
internal static class BodyMass
{
    internal const float Total = 80;
    internal static readonly Joint[] Nodes =
    {
        Joint.Pelvis, Joint.Chest, Joint.Head,
        Joint.ShoulderL, Joint.ElbowL, Joint.WristL, Joint.ThighL, Joint.KneeL, Joint.AnkleL,
        Joint.ShoulderR, Joint.ElbowR, Joint.WristR, Joint.ThighR, Joint.KneeR, Joint.AnkleR
    };
    internal static readonly float[] Kilograms =
    {
        16, 24, 6,
        1, 1.8f, .8f, 4, 5.9f, 3.5f,
        1, 1.8f, .8f, 4, 5.9f, 3.5f
    };
}

public sealed partial class HumanRig
{
    public bool TryMassCenter(out Vec world, out float kilograms)
    {
        world = default;
        kilograms = 0;
        if (!started || Seated || Falling) return false;
        // Accumulate around the hips to retain precision far from map zero.
        var origin = Bone(Joint.Pelvis).P;
        var sum = Vector3.Zero;
        for (int i = 0; i < BodyMass.Nodes.Length; ++i)
            sum += (Bone(BodyMass.Nodes[i]).P - origin) * BodyMass.Kilograms[i];
        var center = Game(origin + sum / BodyMass.Total);
        if (!FootMath.Valid(center)) return false;
        world = center;
        kilograms = BodyMass.Total;
        return true;
    }
}
