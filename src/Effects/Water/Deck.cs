using System.Numerics;
using HillCrew.Foot;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

public sealed partial class FieldEffects
{
    private void PrepareSurface(HumanRig rig, Pose pose)
    {
        if (pose.Player == bus.Current.Me) ObserveWater(pose);
        var contact = pose.Support;
        if (contact.Truck.Generation == 0 || !TruckPose(contact.Truck, out _, out var angles)) return;
        var rotation = Turn(angles.X, angles.Y, angles.Z);
        rig.SetDeck(contact, Game(Vector3.Transform(V(contact.LocalNormal), rotation)), angles);
    }
}
