using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    private float restTime, rest, loading, breath;

    // Transfer weight only on stationary ground. Keep the original shoulder
    // and physical hand for use range, just as when braced against a panel.
    private Link StandingSpine(Pose pose,ref Link pelvis,float lean,float roll,float twist,float dt)
    {
        if (OnDeck || pose.Support!=default || pose.Grip!=default || GripWeight>0 || sitting>0 ||
            Airborne || landing>0 || exit>0 || riseFrom!=null || Water!=WaterMotion.Dry || floating>0 ||
            mantle>0)
            restTime=0;
        else if (pose.SpeedMps>.04f || MathF.Abs(stepTurn)>.04f || Crouched || brace>.08f)
            restTime=MathF.Max(0,restTime-dt/.17f);
        else restTime=MathF.Min(1,restTime+dt/.85f);
        rest=Smooth(restTime)*(1-Smooth(gait))*(1-Smooth(Crouch));
        float busy=MathF.Max(MathF.Max(lampDraw,raised),MathF.Max(carried,Curves.Reach(reaching)));
        rest*=(1-Smooth(busy/.75f))*(1-PushWeight);
        if(rest==0) return Spine(pelvis,lean,roll,twist,turn,raised);

        float age=clock+Player*.91f;
        breath=MathF.Sin(age*2.16f);
        var neutral=pelvis.At(0,.103f,0,lean*.45f,twist*.34f,roll*.55f)
            .At(0,.178f+.0035f*breath,0,lean*.55f+.54f*breath,twist*.66f,roll*.45f);

        // Hold either hip longer than the changeover. The loaded leg
        // straightens while both sole targets stay in their measured places.
        float cycle=MathF.Sin(.58f*age+.42f*MathF.Sin(.32f*age));
        loading=2*Smooth(.5f+cycle*.83f)-1;
        float weight=loading*rest;
        pelvis=Put(Joint.Pelvis,pelvis.At(.033f*weight,0,0,roll:2.1f*weight));
        var chest=Spine(pelvis,lean+2.6f*rest,roll-5.5f*weight,twist-4.3f*weight,turn,raised);
        if (pressure>0)
        {
            unbracedChest=neutral;
            return chest;
        }
        return neutral;
    }

    private void RelaxSleeve(int side,Vector3 offset,ref Link shoulder,ref Vector3 grip,ref Quaternion rotation)
    {
        float sideLoad=side*loading;
        var before=shoulder;
        shoulder=Bone(Joint.Chest).At(.229f*side,.145f-rest*(.015f-.007f*sideLoad),0);
        var arm=shoulder.At(0,0,0,11+1.5f*breath,-side*2,side*(7+4*sideLoad));
        var forearm=arm.At(0,-.302f,0,-36-9*sideLoad-2*breath);
        var wrist=forearm.At(0,-.288f,0,7,side*21,side*3);
        var original=Vector3.Transform(offset,rotation);
        rotation=Quaternion.Slerp(rotation,wrist.Q,rest);
        if(side<0) grip=Vector3.Lerp(grip,wrist.Point(offset),rest);
        else if(carried==0)
        {
            // Pivot around the use point, even near full extension when
            // starting to crouch. Yield at the shoulder, never at a hook.
            grip=Limit(before.P,grip-original,.589f)+original;
            var requested=grip-Vector3.Transform(offset,rotation);
            shoulder=shoulder with { P=Limit(requested,shoulder.P,.589f) };
        }
    }
}
