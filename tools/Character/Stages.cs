using System;
using System.IO;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;
#if HILL_GEAR
using HillCrew.Hands;
#endif

namespace HillCrew.Foot.Studio;

internal sealed partial class Preview
{
    private static void Stages(string folder)
    {
        var page=new ProofFrame(6*196,5*335);
        var style=Study.Trail;
        var mesh=new TrailMesh(new HumanRig(0).Jacket);
        for(int row=0;row<5;row++)
        for(int frame=0;frame<6;frame++)
        {
            var actor=Still();
            float part=(frame+.24f)/6;
            Vector3 offset=new(.94f,.06f,.34f);
            var gaze=new Vector3(0,.855f,.035f);
#if HILL_GEAR
            var hand=new HandMotion();
            HandPose device=default;
#endif
            if(row<3)
            {
                bool fast=row==1;
                float pace=fast?5.4f:2.15f;
                float interval=(fast?2.13f:1.24f)/pace;
                var step=new Pose(0,default,0,pace,false);
                if(row==2) actor.SetFooting(.15f,0,.81f);
                for(int k=0;k<120;k++) actor.Walk(step,interval*(1+part)/120,new(0,0,1),false);
            }
            else if(row==3)
            {
                const float height=.84f;
                static float S(float x)
                {
                    x=Math.Clamp(x,0,1);
                    return x*x*(3-2*x);
                }
                float lift=(height+.065f)*S(part/.47f)-.065f*S((part-.92f)/.08f);
                float forward=.77f*S((part-.47f)/.45f);
                actor.SetFooting(0,0,1,part,height,0,new Vec(0,height-lift,.45f-forward));
                actor.Walk(new Pose(0,default,0,0,false),1/60f);
                gaze.Y=.75f; gaze.Z=.135f;
            }
            else
            {
                if(frame<4)
                {
                    var pose=new Pose(0,default,0,0,frame<2);
                    for(int k=0;k<60;k++)
                    {
#if HILL_GEAR
                        device=hand.Sample(pose,0,false,1/60f,!pose.Carrying,Panel.In,
                            Direction.In,Direction.In,false,1000*k/60);
                        actor.SetEquipment(device.Raised,new(device.Center,device.Rotation),
                            device.ThumbPad,device.IndexPad);
#endif
                        actor.Walk(pose,1/60f);
                    }
                    offset=frame%2==0?new(1,.09f,.1f):new(.4f,.1f,-1);
                    gaze.Z=.14f;
                }
                else
                {
                    var seat=new SeatPose(default,frame-4,new Vec(0,.56f,0),default);
                    for(int tick=0;tick<14;tick++) actor.Sit(seat,1/30f);
                    gaze.Y=.72f; gaze.Z=.18f;
                }
            }
            var camera=new Preview(392,670,gaze,1.99f,offset);
            camera.Draw(mesh,actor,style);
#if HILL_GEAR
            if(row==4 && frame<4)
            {
                var grip=new Link(V(actor.CarryDisplay.World),actor.CarryDisplay.Rotation);
                camera.DrawTool(grip,frame<2,device);
            }
#endif
            page.Paste(camera.Finish(),frame*196,row*335,2);
        }
        page.Write(Path.Combine(folder,"steps.png"));
    }
}
