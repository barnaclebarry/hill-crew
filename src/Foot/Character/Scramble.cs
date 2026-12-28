using System;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    // The terrain solver supplies the measured lip, the approved direction
    // and actual normalized progress. The pose can also unwind on a retreat.
    private float MountWeight=>Smooth(mantle/.16f)*Smooth((1-mantle)/.30f);

    private Link MountFoot(int s,Link body,Link rest)
    {
        var edge=new Link(V(lip.Value),Turn(yaw:heading));
        bool leading=s>0;
        float clear=Smooth((mantle-.03f)/.26f)*Smooth((.79f-mantle)/.38f);
        float planted=leading?Smooth((mantle-.22f)/.19f)*Smooth((.93f-mantle)/.22f):0;
        float z=leading?.158f*clear:-.147f*clear;
        float y=.10f+(leading?.24f:-.133f)*clear;
        float x=s*(.119f+.068f*clear);
        if(!leading)
        {
            float push=Smooth((mantle-.35f)/.25f)*Smooth((.96f-mantle)/.27f);
            y+=.18f*push;
            z-=.14f*push;
        }
        var toe=Vector3.Lerp(new Vector3(x,y,z),body.Local(edge.Point(.121f,.1f,.116f)),planted);
        float pitch=(leading?-10:21)*clear*(1-planted);
        var angle=Turn(pitch,s*8);
        return new(Vector3.Lerp(rest.P,toe,MountWeight),Quaternion.Slerp(rest.Q,angle,MountWeight));
    }

    private void BracePalm(int s,ref Vector3 grip,ref Quaternion rotation)
    {
        var edge=new Link(V(lip.Value),Turn(yaw:heading));
        // A short step only needs a weight shift. For a taller ledge place
        // the off-hand first, then release before the hips cross the edge.
        float support=Smooth((height-.33f)/.34f);
        float load=Smooth(mantle/(s<0?.102f:.143f))*Smooth(((s<0?.51f:.43f)-mantle)/.22f);
        float weight=support*load;
        grip=Vector3.Lerp(grip,edge.Point(.174f*s,.012f,.045f),weight);
        var flat=edge.Q*Turn(roll:s*90)*Turn(-90);
        rotation=Quaternion.Slerp(rotation,flat,weight);
    }
}
