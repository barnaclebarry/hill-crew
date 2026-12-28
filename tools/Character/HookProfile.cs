#if HILL_GEAR
using System;
using System.IO;
using System.Numerics;
using HillCrew.Hands;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot.Studio;

internal sealed partial class Preview
{
    // Live mesh, actual hinge and actual glove contact. Side by side at the
    // same scale so the gate travel and the strap attachment remain visible.
    private static void HookProfile(string folder)
    {
        var page=new ProofFrame(1560,520);
        var rig=Still();
        var actor=new Pose(0,default,0,0,true);
        var hand=new HandMotion();
        var mesh=new TrailMesh(rig.Jacket);
        HandPose pose=default;
        for(int t=0;t<75;++t)
        {
            pose=hand.Sample(actor,0,true,1/60f,false,Panel.Off,Direction.Neutral,Direction.Neutral,false,t*1000/60);
            rig.SetCarryDisplay(pose.CarryDisplay);
            rig.Walk(actor,1/60f);
        }
        for(int i=0;i<3;i++)
        {
            var grip=i<2 ? new Link(default,Quaternion.Identity) :
                new Link(V(rig.CarryDisplay.World),rig.CarryDisplay.Rotation);
            var center=grip.Point(i<2 ? new(-.086f,-.064f,0) : new(-.053f,-.041f,0));
            var offset=i==0 ? -Vector3.UnitZ : i==1 ? new Vector3(-.49f,.28f,-1) :
                Vector3.Transform(new Vector3(-.11f,.22f,1),grip.Q);
            var camera=new Preview(1040,1040,center,i<2 ? .204f : .299f,offset);
            if(i==2) camera.Draw(mesh,rig,Study.Trail,true);
            var held=pose with {GateTravel=i==1?1:0,Swing=i<2?0:pose.Swing};
            camera.DrawTool(grip,true,held);
            // Short continuation of the line at the actual endpoint. Full
            // cable drape and the source socket are covered by HandTests.
            var frame=new Link(grip.P,HandSpace.HookRotation(grip.Q,held));
            var stub=new GearMesh();
            stub.Rod(0xD66F33,HandSpace.Swivel*1000,new(-350,1,0),8.5f,10);
            camera.DrawGearMesh(stub,frame,default);
            page.Paste(camera.Finish(),i*520,0,2);
        }
        page.Write(Path.Combine(folder,"hook.png"));
    }
}
#endif
