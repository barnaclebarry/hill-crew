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
        DrawGearMesh(geometry,frame,RecoveryKit.Stroke(part,hand));
    }

    private void DrawGearMesh(GearMesh geometry,Link frame,Vector3 delta)
    {
        var positions=geometry.Vertices;
        var indices=geometry.Triangles;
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
        if(hook)
        {
            var hookFrame=new Link(grip.P,HandSpace.HookRotation(grip.Q,hand));
            DrawPart(GearPart.Hook,hand,hookFrame);
            DrawPart(GearPart.Gate,hand,new(hookFrame.Point(HandSpace.Hinge),hookFrame.Q*HandSpace.GateRotation(hand)));
        }
        else
        {
            var body=new Link(grip.Point(-HandSpace.Grip),grip.Q);
            for(GearPart part=GearPart.Case;part<=GearPart.Pilot;part++) DrawPart(part,hand,body);
        }
    }

    private static float Penetration(HumanRig actor,TrailMesh mesh,bool hook)
    {
        // Compare the deformed glove to the grip core, excluding the bevels
        // and actions on the outside of the device. Measure in tool space.
        var pose=actor.Joints;
        var mount=pose[(int)Joint.Grip];
        float peak=0;
        foreach(var v in mesh.Skins[(int)Garment.Gloves].Data)
        {
            int a=(int)v.W.A,b=(int)v.W.B;
            if(a!=(int)Joint.WristR && a<(int)Joint.ThumbR) continue;
            var p=mount.Local(Vector3.Lerp(pose[a].Point(v.P-Bind[a]),pose[b].Point(v.P-Bind[b]),v.W.Blend));
            float overlap;
            if(hook)
            {
                if(MathF.Abs(p.Z)>.053f) continue;
                // Retain the conservative grip envelope and also check
                // the compressed 26 x 18 mm strap through the knuckles.
                var tape=new Vector2(.009f,.013f)-Vector2.Abs(new(p.X,p.Y));
                overlap=MathF.Max(.0145f-new Vector2(p.X,p.Y).Length(),MathF.Min(tape.X,tape.Y));
            }
            else
            {
                var d=new Vector3(.035f,.060f,.014f)-Vector3.Abs(p+HandSpace.Grip);
                overlap=MathF.Min(d.X,MathF.Min(d.Y,d.Z));
            }
            peak=MathF.Max(peak,overlap*1000);
        }
        return peak;
    }

    private static void ContactChecks()
    {
        int samples=0;
        var garment=new TrailMesh(new HumanRig(1).Jacket);
        float gloveError=0,displayError=0,hookDepth=0,caseDepth=0;
        foreach(int fps in new[]{30,60,120})
        foreach(float yaw in new[]{-135f,0,90})
        foreach(float pitch in new[]{-82f,-45,0,45,82})
        foreach(bool hook in new[]{true,false})
        foreach(bool crouched in new[]{false,true})
        {
            var rig=new HumanRig(1);
            var reference=new HumanRig(1);
            var hand=new HandMotion();
            var actor=new Pose(1,new(21,4,-36),yaw,0,hook){ Crouched=crouched };
            float dt=1f/fps;
            for(int k=0;k<fps*2;k++)
            {
                int ms=1000*k/fps;
                var button=ms<700?Direction.In:ms<1300?Direction.Out:Direction.Neutral;
                var pose=hand.Sample(actor,pitch,true,dt,!hook,Panel.Ready,button,button,ms>1580,ms);
                rig.SetCarryDisplay(pose.CarryDisplay,pitch);
                rig.SetEquipment(pose.Raised,new(pose.Center,pose.Rotation),pose.ThumbPad,pose.IndexPad);
                rig.Walk(actor,dt);
                reference.Walk(actor,dt);
                if(Vector3.Distance(V(reference.Hand),V(rig.Hand))>.0001f)
                    throw new InvalidOperationException("View-dependent hand authority.");
                if(ms<400) continue;
                var requested=hook?V(pose.CarryDisplay.Value):
                    V(pose.Center)+Vector3.Transform(HandSpace.Grip,pose.Rotation);
                var shift=V(rig.CarryDisplay.World)-requested;
                displayError=MathF.Max(displayError,shift.Length());
                samples++;
                if(yaw==0 && fps==60 && k is 38 or 72 or 112)
                {
                    float depth=Penetration(rig,garment,hook);
                    if(hook) hookDepth=MathF.Max(hookDepth,depth);
                    else caseDepth=MathF.Max(caseDepth,depth);
                }
                if(hook) continue;
                float index=Vector3.Distance(V(rig.RightIndexPad.World),V(pose.IndexPad)+shift);
                float thumb=Vector3.Distance(V(rig.RightThumbPad.World),V(pose.ThumbPad)+shift);
                gloveError=MathF.Max(gloveError,MathF.Max(thumb,index));
            }
        }
        Console.WriteLine($"Contact check: {samples} samples, worst pad {1000*gloveError:0.000} mm, " +
            $"display adjustment {1000*displayError:0.000} mm, hook leather {hookDepth:0.00} mm, case {caseDepth:0.00} mm");
        if(!float.IsFinite(gloveError+displayError+caseDepth+hookDepth) ||
            gloveError>.001f || displayError>.0025f || caseDepth>2.5f || hookDepth>2.5f)
            throw new InvalidOperationException("Equipment contact out of tolerance.");
    }

    private static void LookDown(string folder,TrailMesh mesh)
    {
        var strip=new ProofFrame(1152,1200);
        for(int i=0;i<5;i++)
        for(int k=0;k<2;k++)
        {
            float pitch=i switch { 0=>-76,1=>-35,2=>0,3=>42,_=>77 };
            var rig=Still();
            var actor=new Pose(0,default,0,0,k==0);
            var hand=new HandMotion();
            HandPose pose=default;
            for(int t=0;t<45;t++)
            {
                pose=hand.Sample(actor,pitch,true,1/60f,!actor.Carrying,Panel.In,
                    Direction.In,Direction.In,false,1000*t/60);
                rig.SetCarryDisplay(pose.CarryDisplay,pitch);
                rig.SetEquipment(pose.Raised,new(pose.Center,pose.Rotation),pose.ThumbPad,pose.IndexPad);
                rig.Walk(actor,1/60f);
            }
            var grip=new Link(V(rig.CarryDisplay.World),rig.CarryDisplay.Rotation);
            float lean=Math.Clamp((pitch-24)/48,0,1);
            var camera=new Preview(1440,810,new(0,1.55f,.255f*lean*lean*(3-2*lean)),1.75f,
                Vector3.Transform(-Vector3.UnitZ,Turn(pitch)),true);
            camera.Draw(mesh,rig,Study.Trail,true);
            camera.DrawTool(grip,actor.Carrying,pose);
            var image=camera.Finish();
            strip.Paste(image.Crop(720,400,576,240),k*576,i*240);
        }
        strip.Write(Path.Combine(folder,"pitch.png"));
    }

    private static void Equipment(string folder)
    {
        var still=Still();
        var mesh=new TrailMesh(still.Jacket);
        LookDown(folder,mesh);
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
            var center=grip.Point(actor.Carrying?new(-.074f,-.046f,0):-HandSpace.Grip);
            if(!actor.Carrying)
                Console.WriteLine($"Panel {lamp}: thumb {Vector3.Distance(V(pose.ThumbPad),V(rig.RightThumbPad.World))*1000:0.00} mm, index {Vector3.Distance(V(pose.IndexPad),V(rig.RightIndexPad.World))*1000:0.00} mm");
            for(int j=0;j<3;j++)
            {
                Vector3 offset=Vector3.Transform(j==0?new(0,.10f,-1):j==1?new(-1,.08f,-.22f):
                    new(.36f,.17f,1),grip.Q);
                var camera=new Preview(620,660,center,actor.Carrying?.35f:.30f,offset);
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
