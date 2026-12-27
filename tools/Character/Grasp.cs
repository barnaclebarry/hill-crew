#if HILL_GEAR
using System;
using System.Collections.Generic;
using System.Numerics;
using System.IO;
using HillCrew.V1;
using HillCrew.Hands;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot.Studio;

internal sealed partial class Preview
{
    private static readonly Dictionary<GearPart,GearMesh> Parts=new();

    // Render the device around the solved contact; a screen-space mock-up
    // would hide occlusion and alignment mistakes.
    private void DrawPart(GearPart part,HandPose hand,Link frame)
    {
        if(!Parts.TryGetValue(part,out var geometry)) Parts[part]=geometry=RecoveryKit.Create(part);
        var positions=geometry.Vertices;
        var indices=geometry.Triangles;
        var delta=RecoveryKit.Stroke(part,hand);
        Vector3 Pos(int k)=>frame.Point(positions[k]+delta);
        for(int i=0;i<indices.Count;i+=3)
        {
            int j=indices[i];
            Vector3 p=Pos(j),q=Pos(indices[i+1]),r=Pos(indices[i+2]);
            Vector3 n=Vector3.Normalize(Vector3.Cross(q-p,r-p));
            uint ink=geometry.Tints[j];
            Triangle(new(Project(p),n),new(Project(q),n),new(Project(r),n),
                new((ink>>16)&255,(ink>>8)&255,ink&255),true);
        }
    }

    private void DrawTool(Link grip,bool hook,HandPose hand)
    {
        if(hook) DrawPart(GearPart.Hook,hand,grip);
        else
        {
            var body=new Link(grip.Point(-HandSpace.Grip),grip.Q);
            for(GearPart part=GearPart.Case;part<=GearPart.Pilot;part++) DrawPart(part,hand,body);
        }
    }

    private static void Equipment(string folder)
    {
        var still=Still();
        var mesh=new TrailMesh(still.Jacket);
        var sheet=new ProofFrame(1550,990);
        var screen=new ProofFrame(1440,810);
        for(int i=0;i<5;i++)
        {
            var rig=Still();
            var actor=new Pose(0,default,0,0,i==0);
            var hand=new HandMotion();
            var direction=i==2?Direction.In:i==3?Direction.Out:Direction.Neutral;
            var lamp=i==2?Panel.In:i==3?Panel.Out:i==4?Panel.Release:Panel.Ready;
            HandPose pose=default;
            for(int t=0;t<45;t++)
            {
                pose=hand.Sample(actor,0,true,1/60f,!actor.Carrying,lamp,direction,direction,i==4,1000*t/60);
                rig.SetCarryDisplay(pose.CarryDisplay);
                rig.SetEquipment(pose.Raised,new(pose.Center,pose.Rotation),pose.ThumbPad,pose.IndexPad);
                rig.Walk(actor,1/60f);
            }
            var contact=rig.CarryDisplay;
            var grip=new Link(V(contact.World),contact.Rotation);
            var center=grip.Point(actor.Carrying?Vector3.Zero:-HandSpace.Grip);
            if(!actor.Carrying)
                Console.WriteLine($"Panel {lamp}: thumb {Vector3.Distance(V(pose.ThumbPad),V(rig.RightThumbPad.World))*1000:0.00} mm, index {Vector3.Distance(V(pose.IndexPad),V(rig.RightIndexPad.World))*1000:0.00} mm");
            for(int j=0;j<3;j++)
            {
                Vector3 offset=Vector3.Transform(j==0?new(0,.10f,-1):j==1?new(-1,.08f,-.22f):
                    new(.36f,.17f,1),grip.Q);
                var camera=new Preview(620,660,center,.30f,offset);
                camera.Draw(mesh,rig,Study.Trail,true);
                camera.DrawTool(grip,actor.Carrying,pose);
                sheet.Paste(camera.Finish(),i*310,j*330,2);
            }
            if(i<4)
            {
                var camera=new Preview(1440,810,new(0,1.55f,0),1.75f,new(0,0,-1),true);
                camera.Draw(mesh,rig,Study.Trail,true);
                camera.DrawTool(grip,actor.Carrying,pose);
                var image=camera.Finish();
                screen.Paste(image,(i%2)*720,(i/2)*405,2);
                image.Write(Path.Combine(folder,$"pov{i}.png"));
            }
        }
        sheet.Write(Path.Combine(folder,"grasp.png"));
        screen.Write(Path.Combine(folder,"eyes.png"));
    }
}
#endif
