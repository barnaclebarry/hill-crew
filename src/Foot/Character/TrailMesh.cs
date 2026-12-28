using System;
using System.Collections.Generic;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Four renderers in either view. The coat and trousers share the pelvis
// section, so the eye camera can hide the head without losing the torso.
internal enum Garment { Head, Body, Sleeves, Gloves }
internal enum Study { Miniature, Trail, Natural }

// A small authoring format in metres. Vertex groups use either one bone
// or an explicitly weighted transition through a shoulder, hip or cuff.
internal readonly record struct Skin(Joint A, Joint B=Joint.Pelvis, float Blend=0)
{
    public static implicit operator Skin(Joint j)=>new(j);
    internal Skin Sorted()=>Blend>.5f?new(B,A,1-Blend):this;
}
internal readonly record struct Stitch(Vector3 P,Vector3 Normal,Skin W,int Dye);

internal sealed class Pattern
{
    internal readonly List<Stitch> Data=new(3200);
    internal readonly List<int> Faces=new(14000);
    internal void AddFace(int a,int b,int c)
    {
        var p=Data[a]; var q=Data[b]; var r=Data[c];
        var n=Vector3.Cross(q.P-p.P,r.P-p.P);
        if(n.LengthSquared()<1e-20f) return;
        Faces.Add(a); Faces.Add(b); Faces.Add(c);
        Data[a]=p with { Normal=p.Normal+n };
        Data[b]=q with { Normal=q.Normal+n };
        Data[c]=r with { Normal=r.Normal+n };
    }

    internal void Finish()
    {
        for(int i=0;i<Data.Count;++i)
        {
            var v=Data[i];
            Data[i]=v with { Normal=v.Normal.LengthSquared()<1e-18f?Vector3.UnitY:
                Vector3.Normalize(v.Normal), W=v.W.Sorted() };
        }
    }
}

internal sealed partial class TrailMesh
{
    internal readonly Pattern[] Skins={new(),new(),new(),new()};
    internal readonly List<uint> Palette=new(96);
    private Pattern part;
    private readonly Study style;
    private readonly uint coat,fold,light;
    private const uint Seam=0x632F22,Ochre=0xE9AB55,Cord=0x523528,Brass=0xC58C4B,
        Canvas=0xD8B780,Fleece=0xE4CA9B,FleeceShade=0xB98B59,Shadow=0x28202A,
        Wool=0x24363F,Indigo=0x334753,IndigoDark=0x263642,IndigoLight=0x49616A,
        Hide=0x83452C,HideShade=0x522E22,HideLight=0xB36A3C,Rubber=0x27272A,
        Umber=0x382522,Hair=0x3A241F,HairLight=0x633829;

    internal TrailMesh(uint jacket,Study style=Study.Trail)
    {
        this.style=style;
        coat=jacket;
        fold=Tint(coat,.68f);
        light=Tint(coat,1.14f);
        // The three coat swatches have fixed UVs on the shared mesh.
        Palette.Add(coat); Palette.Add(fold); Palette.Add(light);
        part=Skins[(int)Garment.Body];
        Jacket();
        part=Skins[(int)Garment.Head];
        Portrait();
        part=Skins[(int)Garment.Body];
        Trousers();
        for(int s=-1;s<=1;s+=2)
        {
            part=Skins[(int)Garment.Sleeves];
            Sleeve(s);
            part=Skins[(int)Garment.Gloves];
            Glove(s);
        }
        foreach(var p in Skins) p.Finish();
    }

    internal static uint Color(uint[] palette,int slot,uint jacket)=>slot switch
    {
        0=>jacket,1=>Tint(jacket,.68f),2=>Tint(jacket,1.14f),_=>palette[slot]
    };

    private static uint Tint(uint rgb,float k)
    {
        uint Component(int shift)=>(uint)Math.Clamp((int)(((rgb>>shift)&255)*k+.5f),0,255);
        return (Component(16)<<16)|(Component(8)<<8)|Component(0);
    }

    private int Dye(uint rgb)
    {
        int i=Palette.IndexOf(rgb);
        if(i>=0) return i;
        if(Palette.Count>=256) throw new InvalidOperationException("Character palette overflow.");
        Palette.Add(rgb);
        return Palette.Count-1;
    }

    private readonly record struct Row(float Y,float Width,float Depth,float X=0,float Z=0,
        float Flutter=0,float Push=0);

    private static float Round(float x,float power)=>
        power==1?x:MathF.CopySign(MathF.Pow(MathF.Abs(x),power),x);
    private static Vector3 P(float x,float y,float z)=>new(x,y,z);

    private int Density(int n)=>style==Study.Miniature?Math.Max(5,n*2/3):style==Study.Natural?n+n/4:n;

    // Sweep the profile from hem to shoulders. Push shifts only the front.
    // Flutter is an authored pattern of cloth folds, expressed in metres.
    private void Loft(uint tint,Skin group,int steps,params Row[] rows)=>
        Profile(tint,group,steps,1,rows);

    private void Profile(uint tint,Skin group,int steps,float power,Row[] rows,
        Func<Vector3,Skin> weights=null,Func<Vector3,Vector3> warp=null)
    {
        int n=Density(steps), first=part.Data.Count, dye=Dye(tint);
        foreach(var row in rows)
        {
            for(int i=0;i<n;++i)
            {
                float t=i*(MathF.Tau/n);
                float a=Round(MathF.Sin(t),power), b=Round(MathF.Cos(t),power);
                float wrinkle=row.Flutter*(.67f*MathF.Sin(t*5+row.Y)+.33f*MathF.Sin(t*11-row.Y*5));
                var v=P(row.X+a*(row.Width+wrinkle),row.Y,
                    row.Z+b*(row.Depth+wrinkle)+row.Push*MathF.Max(0,b));
                if(warp!=null) v=warp(v);
                part.Data.Add(new(v,default,weights!=null?weights(v):group,dye));
            }
        }
        StitchRows(first,n,rows.Length,true);
    }

    private void StitchRows(int first,int n,int count,bool cap)
    {
        for(int j=1;j<count;++j)
        {
            int k=first+(j-1)*n;
            for(int i=0;i<n;++i)
            {
                int a=k+i,b=k+(i+1)%n;
                part.AddFace(a,b,b+n);
                part.AddFace(a,b+n,a+n);
            }
        }
        if(!cap) return;
        // Duplicate the seam at the end caps so the fabric keeps a clean edge.
        for(int end=0;end<2;++end)
        {
            int row=first+end*(count-1)*n, next=part.Data.Count;
            for(int i=0;i<n;++i)
                part.Data.Add(part.Data[row+i] with { Normal=default });
            for(int i=1;i<n-1;++i)
            {
                if(end==0) part.AddFace(next,next+i+1,next+i);
                else part.AddFace(next,next+i,next+i+1);
            }
        }
    }

    // Rounded applied patches, welt seams and small leather tabs.
    private void Panel(uint dye,Skin joint,Vector3 center,Vector3 extent,
        float pitch=0,float yaw=0,float roll=0,float border=.12f)
    {
        var q=Turn(pitch,yaw,roll);
        float x=extent.X*.5f, y=extent.Y*.5f, z=extent.Z*.5f;
        Profile(dye,joint,12,.45f,new Row[]{
            new(-y,x*.79f,z*.63f),new(-y+2*y*border,x,z),
            new(y-2*y*border,x,z),new(y,x*.79f,z*.63f)
        },warp:v=>center+Vector3.Transform(v,q));
    }

    // Use small rounded forms for facial planes, rivets and buttons.
    private void Bud(uint dye,Skin joint,Vector3 center,Vector3 radius,
        float pitch=0,float yaw=0,float roll=0,int steps=10)
    {
        var q=Turn(pitch,yaw,roll);
        int m=Math.Max(4,steps/2);
        var rings=new Row[m+1];
        for(int j=0;j<=m;++j)
        {
            float t=(j/(float)m-.5f)*3.04f;
            rings[j]=new(radius.Y*MathF.Sin(t),radius.X*MathF.Cos(t),radius.Z*MathF.Cos(t));
        }
        Profile(dye,joint,steps,1,rings,warp:v=>center+Vector3.Transform(v,q));
    }

    private void Piping(uint tint,Skin group,float r,params Vector3[] spine)=>
        Braid(tint,group,6,spine,_=>r);

    // Parallel-transported sections avoid twisting at a bend in a braid or strap.
    private void Braid(uint tint,Skin group,int steps,Vector3[] spine,Func<int,float> radius,
        Func<int,Skin> weights=null,float flatten=1)
    {
        int n=Density(steps), first=part.Data.Count,dye=Dye(tint);
        var axis=Vector3.Zero;
        for(int j=0;j<spine.Length;++j)
        {
            var tangent=Vector3.Normalize(spine[Math.Min(spine.Length-1,j+1)]-spine[Math.Max(0,j-1)]);
            if(j==0) axis=MathF.Abs(tangent.Z)<.9f?Vector3.UnitZ:Vector3.UnitX;
            axis=Vector3.Normalize(axis-tangent*Vector3.Dot(tangent,axis));
            var lateral=Vector3.Cross(tangent,axis);
            for(int i=0;i<n;++i)
            {
                float t=i*(MathF.Tau/n);
                var pos=spine[j]+(axis*MathF.Cos(t)*flatten+lateral*MathF.Sin(t))*radius(j);
                part.Data.Add(new(pos,default,weights?.Invoke(j)??group,dye));
            }
        }
        StitchRows(first,n,spine.Length,true);
    }

    // A strip is useful on folded fabric and shaped eyelids.
    private void Strip(uint tint,Skin group,Vector3[] bottom,Vector3[] top)
    {
        int first=part.Data.Count,dye=Dye(tint);
        for(int i=0;i<bottom.Length;i++)
        {
            part.Data.Add(new(bottom[i],default,group,dye));
            part.Data.Add(new(top[i],default,group,dye));
            if(i==0) continue;
            int a=first+i*2;
            part.AddFace(a-2,a,a+1);
            part.AddFace(a-2,a+1,a-1);
        }
    }
}
