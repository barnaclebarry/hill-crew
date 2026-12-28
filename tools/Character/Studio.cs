using System;
using System.Numerics;
using System.IO;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot.Studio;

// An offline triangle renderer for the same weighted vertices and joint poses
// sent to Unity. Conditions are deliberately fixed across art studies.
internal sealed partial class Preview
{
    private readonly int w,h;
    private readonly Vector3 focus,side,up,light;
    private readonly float zoom;
    private readonly float[] depth;
    private readonly Vector3[] color;
    private readonly Vector3 view;
    private readonly bool eyes;
    private readonly record struct Point(Vector3 P,Vector3 N);
    internal Preview(int w,int h,Vector3 focus,float scale,Vector3 offset,bool eyes=false)
    {
        this.w=w; this.h=h;
        zoom=h/scale;
        this.focus=focus;
        this.eyes=eyes;
        view=Vector3.Normalize(offset);
        side=Vector3.Normalize(Vector3.Cross(view,Vector3.UnitY));
        up=Vector3.Normalize(Vector3.Cross(side,view));
        light=Vector3.Normalize(new Vector3(.45f,.73f,.51f));
        depth=new float[w*h];
        Array.Fill(depth,float.NegativeInfinity);
        color=new Vector3[w*h];
    }

    private Vector3 Project(Vector3 v)
    {
        v-=focus;
        if(eyes)
        {
            float d=-Vector3.Dot(v,view);
            if(d<=.045f) return new(0,0,float.PositiveInfinity);
            float f=h/(2*MathF.Tan(34*Rad));
            return new(w*.5f+f*Vector3.Dot(v,side)/d,h*.5f-f*Vector3.Dot(v,up)/d,1/d);
        }
        return new(w*.5f+zoom*Vector3.Dot(v,side), h*.5f-zoom*Vector3.Dot(v,up),Vector3.Dot(v,view));
    }

    internal void Draw(TrailMesh mesh,HumanRig rig,Study art,bool close=false)
    {
        var pose=rig.Joints;
        var head=pose[(int)Joint.Head];
        var chest=pose[(int)Joint.Chest];
        for(int k=0;k<mesh.Skins.Length;k++)
        {
            if((eyes && k==(int)Garment.Head) || (close && !eyes && k<2)) continue;
            var section=mesh.Skins[k];
            var points=new Point[section.Data.Count];
            for(int i=0;i<section.Data.Count;i++)
            {
                var v=section.Data[i];
                int a=(int)v.W.A, b=(int)v.W.B;
                var p=Vector3.Lerp(pose[a].Point(v.P-Bind[a]), pose[b].Point(v.P-Bind[b]), v.W.Blend);
                var n=Vector3.Normalize(Vector3.Lerp(Vector3.Transform(v.Normal,pose[a].Q),
                    Vector3.Transform(v.Normal,pose[b].Q),v.W.Blend));
                if(a>=(int)Joint.Head && a<=(int)Joint.Jaw)
                {
                    float f=art==Study.Miniature?1.21f:art==Study.Natural?.88f:1;
                    p=head.P+(p-head.P)*f;
                }
                else if(art==Study.Miniature && k==0)
                {
                    var local=chest.Local(p);
                    p=chest.Point(local.X*1.09f,local.Y,local.Z*1.03f);
                }
                points[i]=new(Project(p),n);
            }
            for(int i=0;i<section.Faces.Count;i+=3)
            {
                int a=section.Faces[i],b=section.Faces[i+1],c=section.Faces[i+2];
                uint ink=mesh.Palette[section.Data[a].Dye];
                Vector3 swatch=new((ink>>16)&255,(ink>>8)&255,ink&255);
                if(art==Study.Natural)
                {
                    var desat=Vector3.One*Vector3.Dot(swatch,new(.21f,.72f,.07f));
                    swatch=Vector3.Lerp(swatch,desat,.17f)*.93f;
                }
                Triangle(points[a],points[b],points[c],swatch,art==Study.Miniature);
            }
        }
    }

    private void Triangle(Point a,Point b,Point c,Vector3 rgb,bool flat)
    {
        if(!float.IsFinite(a.P.Z+b.P.Z+c.P.Z)) return;
        var v=b.P-a.P; var r=c.P-a.P;
        float area=v.X*r.Y-v.Y*r.X;
        if(area<.0001f) return;
        int minX=Math.Max(0,(int)MathF.Floor(MathF.Min(a.P.X,MathF.Min(b.P.X,c.P.X)))),
            maxX=Math.Min(w-1,(int)MathF.Ceiling(MathF.Max(a.P.X,MathF.Max(b.P.X,c.P.X)))),
            minY=Math.Max(0,(int)MathF.Floor(MathF.Min(a.P.Y,MathF.Min(b.P.Y,c.P.Y)))),
            maxY=Math.Min(h-1,(int)MathF.Ceiling(MathF.Max(a.P.Y,MathF.Max(b.P.Y,c.P.Y))));
        if(minX>maxX || minY>maxY) return;
        Vector3 avg=Vector3.Normalize(a.N+b.N+c.N);
        for(int y=minY;y<=maxY;y++)
        for(int x=minX;x<=maxX;x++)
        {
            float dx=x+.5f-a.P.X,dy=y+.5f-a.P.Y;
            float s=(dx*r.Y-dy*r.X)/area,t=(v.X*dy-v.Y*dx)/area;
            if(s<0 || t<0 || s+t>1) continue;
            int i=x+w*y;
            float z=a.P.Z+v.Z*s+r.Z*t;
            if(z<=depth[i]) continue;
            var n=flat?avg:Vector3.Normalize(a.N*(1-s-t)+b.N*s+c.N*t);
            float beam=MathF.Max(0,Vector3.Dot(n,light));
            float sky=Math.Clamp(n.Y*.5f+.5f,0,1);
            float rim=MathF.Pow(1-Math.Clamp(Vector3.Dot(n,view),0,1),3)*sky;
            var lit=Vector3.Lerp(new(.70f,.60f,.56f),new(.70f,.80f,.92f),sky)+
                new Vector3(.52f,.45f,.33f)*beam+new Vector3(.04f);
            depth[i]=z;
            color[i]=rgb*lit+new Vector3(42,45,48)*rim+new Vector3(3,3,5);
        }
    }

    internal ProofFrame Finish()
    {
        var canvas=new ProofFrame(w,h);
        int rad=Math.Max(2,(int)(zoom*.017f));
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=y*w+x;
            if(!float.IsFinite(depth[i]))
            {
                canvas.Paint(i,Backdrop(x,y));
                continue;
            }
            float shade=0;
            for(int j=0;j<12;j++)
            {
                float a=j*MathF.Tau/12;
                int sx=x+(int)(MathF.Cos(a)*rad),sy=y+(int)(MathF.Sin(a)*rad);
                if(sx<0 || sx>=w || sy<0 || sy>=h) continue;
                float gap=depth[sy*w+sx]-depth[i];
                if(gap>.006f && gap<.16f) shade+=MathF.Min(1,gap/.021f);
            }
            canvas.Paint(i,color[i]*(1-shade*.038f));
        }
        return canvas;
    }

    private Vector3 Backdrop(float x,float y)
    {
        float u=x/w,t=y/h;
        float hill=.39f+.047f*MathF.Cos(4*u-1)+.02f*MathF.Sin(u*14f+.8f);
        var sky=Vector3.Lerp(new(155,215,231),new(239,232,198),t*1.7f);
        if(t<hill-.092f) return sky;
        if(t<hill-.016f) return new(118,155,147);
        if(t<hill) return new(86,125,119);
        var grass=Vector3.Lerp(new(249,193,100),new(170,121,64),MathF.Pow(t,2.25f));
        float seed=MathF.Sin(u*57.2f+t*89.6f)*MathF.Cos(11*u-23*t);
        grass+=Vector3.One*seed*2.5f;
        var foot=Project(Vector3.Zero);
        var delta=new Vector2(x-foot.X,y-foot.Y)/zoom;
        var shadow=delta/new Vector2(.31f,.049f);
        return grass*(1-.48f*MathF.Exp(-shadow.LengthSquared()));
    }

    internal static ProofFrame Render(TrailMesh mesh,HumanRig rig,Study style,int width,int height,
        Vector3 target,float size,Vector3 offset,int aa=2,bool eyes=false)
    {
        var camera=new Preview(width*aa,height*aa,target,size,offset,eyes);
        camera.Draw(mesh,rig,style,eyes);
        var result=camera.Finish();
        if(aa==1) return result;
        var image=new ProofFrame(width,height);
        image.Paste(result,0,0,aa);
        return image;
    }

    private static HumanRig Still(int id=0)
    {
        var rig=new HumanRig(id);
        for(int i=0;i<15;i++) rig.Walk(new(id,default,0,0,false),1/30f);
        return rig;
    }

    private static void Board(string folder)
    {
        var page=new ProofFrame(3*420,1080);
        var standing=Still();
        for(int i=0;i<3;i++)
        {
            Study style=(Study)i;
            var mesh=new TrailMesh(standing.Jacket,style);
            var full=Render(mesh,standing,style,420,660,new(0,.88f,0),1.95f,new(.32f,.085f,1));
            var detail=Render(mesh,standing,style,420,420,new(0,1.516f,0),.554f,new(-.37f,.06f,1));
            page.Paste(full,i*420,0);
            page.Paste(detail,i*420,660);
            int vs=0,fs=0;
            foreach(var skin in mesh.Skins){ vs+=skin.Data.Count; fs+=skin.Faces.Count/3; }
            Console.WriteLine($"{style}: {vs} vertices, {fs} triangles, {mesh.Palette.Count} palette entries");
        }
        page.Write(Path.Combine(folder,"studies.png"));
    }

    private static void Turntable(string folder)
    {
        var sheet=new ProofFrame(1400,860);
        for(int i=0;i<5;i++)
        {
            var rig=Still(i%2);
            var mesh=new TrailMesh(rig.Jacket);
            float angle=i*MathF.PI/4;
            var render=Render(mesh,rig,Study.Trail,280,526,new(0,.891f,0),1.91f,
                new(MathF.Sin(angle),.083f,MathF.Cos(angle)));
            sheet.Paste(render,i*280,0);
            render=Render(mesh,rig,Study.Trail,280,334,new(0,1.482f,0),.644f,
                new(MathF.Sin(angle),.069f,MathF.Cos(angle)));
            sheet.Paste(render,i*280,526);
        }
        sheet.Write(Path.Combine(folder,"angles.png"));
    }

    private static HumanRig Action(double t,HumanRig rig,float dt)
    {
        var seconds=(float)t;
        float yaw=seconds<1?88:MathF.Max(0,88-(seconds-1)*145);
        bool moving=seconds<1.32f;
        bool climbing=seconds>.56f && seconds<1;
        bool loaded=seconds>=1.72f && seconds<2.76f;
        float remote=Math.Clamp((seconds-2.84f)*4,0,1);
        float x=.16f+.012f*MathF.Sin(seconds*5);
        var held=new Link(new(x,1.344f,.467f),Turn(-8,-9,3));
        rig.SetEquipment(remote,held.Contact,Game(held.Point(seconds<3.5f?-.015f:.015f,.016f,
            seconds%1<.36f?-.017f:-.021f)),Game(held.Point(.016f,.004f,.022f)));
        if(seconds>=1.7f && seconds<1.7f+dt) rig.Reach(new(.28f,.93f,.71f));
        if(seconds>=2.68f && seconds<2.68f+dt) rig.Reach(new(.25f,1.20f,.74f));
        rig.SetFooting(0,climbing?.12f:0,climbing?.7f:0);
        rig.SetCarryDisplay(loaded?new Vec(.2f,1.338f,.487f):null);
        var forward=Vector3.Transform(Vector3.UnitZ,Turn(yaw:yaw));
        rig.Walk(new Pose(0,default,yaw,moving?2.15f:0,loaded),dt,Game(forward),false);
        return rig;
    }

    private static void Motion(string folder,bool video)
    {
        var still=new ProofFrame(1440,1030);
        var contact=new ProofFrame(1280,800);
        foreach(var style in new[]{Study.Trail,Study.Natural})
        {
            var rig=Still();
            var mesh=new TrailMesh(rig.Jacket,style);
            int row=style==Study.Trail?0:1;
            int k=0,j=0;
            int[] key={18,47,77,106,138,209};
            int[] hands={0,112,138,169,188,195,215,223};
            for(int i=0;i<240;i++)
            {
                Action(i/60.0,rig,1/60f);
                if(k<6 && i==key[k])
                {
                    still.Paste(Render(mesh,rig,style,240,515,new(.017f,.865f,.0f),2.1f,
                        new(.3f,.09f,1)),240*k++,515*row);
                }
                if(row==0 && j<8 && i==hands[j])
                {
                    var offset=j==0?new Vector3(.67f,.06f,1):new Vector3(-.21f,.35f,-1);
                    var target=j==0?V(rig.CarryDisplay.World):new Vector3(0,1.55f,0);
                    contact.Paste(Render(mesh,rig,style,320,400,target,.39f,offset,2,j!=0),320*(j%4),400*(j/4));
                    j++;
                }
                if(video && i%2==0)
                {
                    var frame=Render(mesh,rig,style,430,720,new(.115f,.875f,0),2.04f,
                        new(.4f,.09f,1),1);
                    frame.Write(Path.Combine(folder,$"frame{row}-{i/2:000}.png"));
                }
            }
        }
        still.Write(Path.Combine(folder,"motion.png"));
        contact.Write(Path.Combine(folder,"glove.png"));
    }

    private static int Main(string[] args)
    {
        Directory.CreateDirectory(args[0]);
#if HILL_GEAR
        if(args.Length>1 && args[1]=="hook") { HookProfile(args[0]); return 0; }
        ContactChecks();
        if(args.Length>1 && args[1]=="contacts") return 0;
        if(args.Length==1 || args[1]!="steps") Equipment(args[0]);
        if(args.Length>1 && args[1]=="hands") return 0;
#endif
        Stages(args[0]);
        if(args.Length>1 && args[1]=="steps") return 0;
        Board(args[0]);
        Turntable(args[0]);
        Motion(args[0],args.Length>1 && args[1]=="video");
        return 0;
    }
}
