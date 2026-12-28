using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    // Visual proxy for the stock parking-brake bit. Both the isolated
    // passenger sleeve and lever use the same final camera transform.
    internal Link PassengerBrake(long ageMs)
    {
        if (!started) Walk(new(Player,default,0,0,false),0);
        var pivot = new Link(new(.185f,1.235f,.196f),Turn(-25-33*Smooth((ageMs-120)/125f),-8));
        var handle = pivot.At(0,0,.222f);
        float reach = Smooth(ageMs/120f);
        var palm = handle.At(.118f*(1-reach),-.151f*(1-reach),-.086f*(1-reach),roll:-58);
        var chest = Bone(Joint.Chest);
        var wrist = PoseArm(1,chest.At(.229f,.145f,0),chest,palm.Point(.036f,.069f,0),palm.Q);
        Fingers(1,wrist,Smooth((ageMs-51)/69f),0);
        return handle;
    }
}
