using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot;

/// <summary>A point and orientation in game world metres. X right, Y up, Z forward.</summary>
public readonly record struct RigContact(Vec World, Quaternion Rotation);

internal enum Joint
{
    Pelvis, Spine, Chest, Neck, Head,
    BrowL, BrowR, EyeL, EyeR, LidL, LidR, Jaw,
    ThighL, KneeL, AnkleL, ThighR, KneeR, AnkleR,
    ShoulderL, ElbowL, WristL, ShoulderR, ElbowR, WristR,
    ThumbL, ThumbL2, ThumbL3, IndexL, IndexL2, IndexL3, MiddleL, MiddleL2,
    MiddleL3, RingL, RingL2, RingL3, PinkyL, PinkyL2, PinkyL3,
    ThumbR, ThumbR2, ThumbR3, IndexR, IndexR2, IndexR3, MiddleR, MiddleR2,
    MiddleR3, RingR, RingR2, RingR3, PinkyR, PinkyR2, PinkyR3,
    Grip
}

internal readonly record struct Link(Vector3 P, Quaternion Q)
{
    internal Vector3 Point(float x,float y,float z) => P+Vector3.Transform(new(x,y,z),Q);
    internal Vector3 Point(Vector3 v) => P+Vector3.Transform(v,Q);
    internal Vector3 Local(Vector3 p) => Vector3.Transform(p-P,Quaternion.Conjugate(Q));
    internal Link At(float x,float y,float z,float pitch=0,float yaw=0,float roll=0) =>
        new(Point(x,y,z), Q * Skeleton.Turn(pitch,yaw,roll));
    internal RigContact Contact => new(Skeleton.Game(P),Q);
}

// Geometry, hand controls, animation and offline preview share one bind pose.
// Each vertex is authored in character space. Bind rotations are identity.
internal static class Skeleton
{
    internal const float Rad=MathF.PI/180;
    internal const int Count=(int)Joint.Grip+1;
    internal static readonly Vector3[] Bind=Layout();
    internal static Vec Game(Vector3 p)=>new(p.X,p.Y,p.Z);
    internal static Vector3 V(Vec p)=>new(p.X,p.Y,p.Z);
    internal static Quaternion Turn(float pitch=0,float yaw=0,float roll=0) =>
        Quaternion.CreateFromYawPitchRoll(yaw*Rad,pitch*Rad,roll*Rad);
    internal static Joint Side(int s,Joint l,Joint r)=>s<0?l:r;
    internal static Joint Digit(int side,int finger) =>
        Side(side,Joint.ThumbL,Joint.ThumbR)+finger*3;

    // Anatomical glove locations in wrist space. Digit zero is the thumb.
    internal static Vector3 DigitRoot(int side,int finger) => finger switch
    {
        0 => new(-side*.022f,-.021f,-.031f),
        1 => new(-side*.006f,-.071f,.036f),
        2 => new(-side*.004f,-.075f,.012f),
        3 => new(-side*.004f,-.073f,-.011f),
        _ => new(-side*.005f,-.066f,-.033f)
    };
    internal static Vector3 Lengths(int finger)=>finger switch
    {
        0 => new(.039f,.031f,.026f),
        1 => new(.042f,.027f,.020f),
        2 => new(.045f,.030f,.021f),
        3 => new(.041f,.027f,.019f),
        _ => new(.031f,.022f,.017f)
    };

    private static Vector3[] Layout()
    {
        var v=new Vector3[Count];
        v[(int)Joint.Pelvis]=new(0,.925f,0);
        v[(int)Joint.Spine]=new(0,1.028f,0);
        v[(int)Joint.Chest]=new(0,1.206f,0);
        v[(int)Joint.Neck]=new(0,1.426f,0);
        v[(int)Joint.Head]=new(0,1.569f,.018f);
        v[(int)Joint.Jaw]=new(0,1.506f,.061f);
        for(int s=-1;s<=1;s+=2)
        {
            v[(int)Side(s,Joint.BrowL,Joint.BrowR)]=new(.047f*s,1.602f,.119f);
            v[(int)Side(s,Joint.EyeL,Joint.EyeR)]=new(.047f*s,1.58f,.119f);
            v[(int)Side(s,Joint.LidL,Joint.LidR)]=new(.047f*s,1.589f,.119f);
            v[(int)Side(s,Joint.ThighL,Joint.ThighR)]=new(.099f*s,.921f,0);
            v[(int)Side(s,Joint.KneeL,Joint.KneeR)]=new(.099f*s,.499f,0);
            v[(int)Side(s,Joint.AnkleL,Joint.AnkleR)]=new(.099f*s,.10f,0);
            v[(int)Side(s,Joint.ShoulderL,Joint.ShoulderR)]=new(.229f*s,1.351f,0);
            v[(int)Side(s,Joint.ElbowL,Joint.ElbowR)]=new(.229f*s,1.049f,0);
            var wrist=v[(int)Side(s,Joint.WristL,Joint.WristR)]=new(.229f*s,.761f,0);
            for(int f=0;f<5;f++)
            {
                int bone=(int)Digit(s,f);
                var lengths=Lengths(f);
                v[bone]=wrist+DigitRoot(s,f);
                v[bone+1]=v[bone]-Vector3.UnitY*lengths.X;
                v[bone+2]=v[bone+1]-Vector3.UnitY*lengths.Y;
            }
        }
        v[(int)Joint.Grip]=new(.193f,.692f,0);
        return v;
    }

    // Rotate the bind bone (-Y) to its solved segment. The preferred basis
    // controls twist, even when the actor turns 180 degrees in a single frame.
    internal static Quaternion Aim(Vector3 vector,Quaternion basis)
    {
        if (vector.LengthSquared()<1e-10f) return basis;
        var target=Vector3.Transform(Vector3.Normalize(vector),Quaternion.Conjugate(basis));
        var d=-target.Y;
        var q=d<-.99999f?new Quaternion(1,0,0,0):
            Quaternion.Normalize(new Quaternion(-target.Z,0,target.X,1+d));
        return basis*q;
    }

    // Return the knee or elbow position. Targets outside reach are limited
    // by the caller, and angle close to extension is kept finite here.
    internal static Vector3 Bend(Vector3 root,Vector3 end,Vector3 pole,float a,float b)
    {
        var span=end-root;
        var d=MathF.Max(.0001f,span.Length());
        var direction=span/d;
        float x=Math.Clamp((a*a-b*b+d*d)/(2*d),-a,a);
        var bias=pole-Vector3.Dot(pole,direction)*direction;
        if (bias.LengthSquared()<1e-7f) bias=Vector3.Cross(direction,
            MathF.Abs(direction.X)<.9f ? Vector3.UnitX:Vector3.UnitZ);
        return root+direction*x+bias*(MathF.Sqrt(MathF.Max(0,a*a-x*x))/MathF.Max(.0001f,bias.Length()));
    }

    internal static Vector3 Limit(Vector3 root,Vector3 end,float reach)
    {
        var delta=end-root;
        return delta.LengthSquared()>reach*reach ? root+delta*(reach/delta.Length()) : end;
    }
}
