using System;
using System.Numerics;

namespace HillCrew.Foot;

internal sealed partial class TrailMesh
{
    private const uint SkinTone=0xCF865D, Cheek=0xBD6F4D, Blush=0xC87757,
        Lid=0x995039, Lip=0x7D3C2B, Bright=0xF2BF89, Ivory=0xF9E5CE,
        Iris=0x3D4336, Lash=0x2F1C1D;

    private void Portrait()
    {
        var head=Joint.Head;
        var neck=Joint.Neck;
        Loft(Wool,neck,20,
            new(1.373f,.080f,.080f),new(1.45f,.079f,.079f,0,.004f),
            new(1.492f,.069f,.072f,0,.005f));
        Loft(SkinTone,neck,18,new(1.388f,.063f,.067f,0,.008f),
            new(1.465f,.062f,.068f,0,.013f),new(1.514f,.077f,.078f,0,.006f));
        // Broader cheekbones, slight taper from the temples to the jaw and
        // distinct front contour of the upper lip and chin in three-quarter view.
        Profile(SkinTone,head,28,.88f,new Row[]{
            new(1.440f,.024f,.028f,0,.061f),
            new(1.445f,.046f,.047f,0,.052f),
            new(1.456f,.065f,.069f,0,.041f),
            new(1.478f,.088f,.086f,0,.029f),
            new(1.499f,.096f,.096f,0,.023f),
            new(1.52f,.102f,.100f,0,.021f),
            new(1.548f,.112f,.105f,0,.018f),
            new(1.566f,.111f,.106f,0,.016f),
            new(1.583f,.109f,.104f,0,.013f),
            new(1.602f,.111f,.108f,0,.010f),
            new(1.627f,.114f,.111f,0,.009f),
            new(1.666f,.113f,.107f,0,.009f),
            new(1.703f,.083f,.077f,0,.009f),
            new(1.719f,.031f,.029f,0,.009f)
        });
        // Nose bridge and tip blend into the face.
        Loft(SkinTone,head,14,new(1.516f,.011f,.009f,0,.126f),
            new(1.526f,.024f,.020f,0,.127f),new(1.536f,.022f,.022f,0,.132f),
            new(1.546f,.017f,.020f,0,.129f),new(1.571f,.012f,.015f,0,.120f),
            new(1.596f,.016f,.012f,0,.110f));
        for(int s=-1;s<=1;s+=2)
        {
            Bud(Cheek,head,new(s*.018f,1.528f,.132f),new(.0105f,.009f,.009f));
            Bud(Lid,head,new(s*.013f,1.523f,.141f),new(.005f,.0025f,.004f),steps:8);
            Bud(SkinTone,head,new(s*.109f,1.549f,-.001f),new(.022f,.038f,.019f),-7,0,-s*12,12);
            Bud(Cheek,head,new(s*.118f,1.548f,.014f),new(.011f,.021f,.006f),-8,0,-s*12);
            Piping(SkinTone,head,.0039f,P(s*.123f,1.536f,.018f),
                P(s*.119f,1.547f,.020f),P(s*.125f,1.56f,.018f));
            // Freckles follow the surface just below each cheekbone.
            Bud(Lid,head,P(.066f*s,1.544f,.108f),P(.0024f,.0025f,.0026f),steps:7);
            Bud(Lid,head,P(.076f*s,1.550f,.101f),P(.0017f,.0019f,.0026f),steps:7);
            Bud(Lid,head,P(.057f*s,1.54f,.112f),P(.0017f,.0018f,.0022f),steps:7);
            Eye(s);
        }

        // The uneven corners of the smile stay visible under a lowered gaze.
        var mouth=new[]{P(-.041f,1.499f,.113f),P(-.033f,1.493f,.117f),
            P(-.016f,1.489f,.119f),P(.006f,1.489f,.12f),P(.023f,1.492f,.118f),
            P(.038f,1.500f,.114f),P(.042f,1.505f,.112f)};
        Braid(Lip,Joint.Jaw,8,mouth,i=>i==0 || i==6?.0018f:.00335f);
        Piping(Blush,Joint.Jaw,.0033f,P(-.023f,1.484f,.117f),
            P(0,1.481f,.118f),P(.018f,1.484f,.118f));
        Piping(Cheek,Joint.Jaw,.0021f,P(.042f,1.504f,.112f),P(.046f,1.499f,.110f));
        HairAndCap();
    }

    private void Eye(int s)
    {
        float sign=s;
        float browY=s<0?1.602f:1.607f;
        var eye=s<0?Joint.EyeL:Joint.EyeR;
        var lid=s<0?Joint.LidL:Joint.LidR;
        var brow=s<0?Joint.BrowL:Joint.BrowR;
        float size=style==Study.Natural?.76f:style==Study.Miniature?1.03f:1;
        var at=P(s*.046f,1.577f,.108f);
        Bud(Lid,eye,at-P(0,.0006f,.001f),P(.028f,.0165f*size,.008f),0,s*20,s*4,14);
        Bud(Ivory,eye,at,P(.024f,.0128f*size,.009f),0,s*20,s*4,14);
        Bud(Iris,eye,P(s*.0425f,1.578f,.116f),P(.011f*size,.0120f*size,.0051f),0,s*19,s*2,12);
        Bud(Lash,eye,P(s*.042f,1.579f,.1198f),P(.0078f*size,.0096f*size,.0036f),0,s*17,0,12);
        Bud(0xFFF4E3,eye,P(s*.042f-.0033f,1.583f,.1232f),P(.0033f,.0035f,.002f),steps:8);
        // The lid follows a drawn arc and remains in place when the eye recedes.
        var line=new[]{P(.021f*s,1.581f,.118f),P(.031f*s,1.586f,.118f),
            P(.045f*s,1.589f,.114f),P(.057f*s,1.589f,.109f),
            P(.068f*s,1.584f,.102f),P(.073f*s,1.583f,.098f)};
        Braid(Lash,lid,7,line,i=>i is 0 or 5?.0015f:.0034f);
        var arch=new[]{P(.019f*sign,browY,.118f),P(.030f*sign,browY+.004f,.116f),
            P(.043f*sign,browY+.008f,.112f),P(.057f*sign,browY+.009f,.107f),
            P(.070f*sign,browY+.006f,.098f),P(.081f*sign,browY-.001f,.091f)};
        Braid(Hair,brow,9,arch,i=>i==5?.0012f:i==0?.004f:i==4?.0046f:.0076f,flatten:.72f);
    }

    private void HairAndCap()
    {
        var head=Joint.Head;
        Profile(Hair,head,24,.92f,new Row[]{
            new(1.455f,.068f,.056f,0,-.054f),new(1.487f,.092f,.077f,0,-.049f),
            new(1.538f,.110f,.083f,0,-.042f),new(1.614f,.123f,.092f,0,-.018f),
            new(1.665f,.115f,.095f,0,-.003f)
        });
        // Distinct locks visible below the cap when looking at the back of the jacket.
        for(int i=-5;i<=5;i++)
        {
            float angle=i*.253f;
            var centre=P(.095f*MathF.Sin(angle),1.509f,-.034f-.071f*MathF.Cos(angle));
            var lockPoints=new[]{
                centre+P(.001f,.100f,.008f),centre+P(.008f,.072f,-.007f),
                centre+P(.008f,.030f,-.006f),centre+P(.002f,-.008f,-.018f),
                centre+P(-.013f,-.040f+.009f*MathF.Cos(i*3),-.015f),
                centre+P(-.023f,-.043f+.011f*MathF.Cos(i*3),-.019f)
            };
            Braid(i%3==0?0x492A21:Hair,head,9,lockPoints,j=>j==5?.002f:j==4?.013f:.023f);
        }
        for(int s=-1;s<=1;s+=2)
        {
            var lockPoints=new[]{P(.078f*s,1.648f,.079f),P(.099f*s,1.625f,.065f),
                P(.106f*s,1.587f,.052f),P(.102f*s,1.559f,.05f),P(.105f*s,1.535f,.046f)};
            Braid(Hair,head,10,lockPoints,i=>i==4?.002f:i==3?.012f:.022f);
        }
        Braid(Hair,head,10,new[]{P(-.061f,1.647f,.104f),P(-.046f,1.633f,.115f),
            P(-.026f,1.629f,.12f),P(.003f,1.634f,.121f),P(.033f,1.642f,.116f)},
            i=>i==4?.001f:i==3?.008f:.015f);

        // Ribbed watch cap, turned-back cuff and a small stitched maker's tab.
        var knit=0x243D43u;
        var cuff=0x32525Bu;
        Vector3 Slouch(Vector3 p)=>p+P(0,(p.Z-.01f)*.178f-.028f*p.X,0);
        Profile(knit,head,26,.95f,new Row[]{
            new(1.607f,.123f,.127f,0,.007f),
            new(1.656f,.126f,.133f,0,.004f,.001f),
            new(1.691f,.116f,.121f,-.007f,-.004f,.002f),
            new(1.722f,.091f,.097f,-.014f,-.011f,.004f),
            new(1.742f,.061f,.065f,-.018f,-.019f,.003f),
            new(1.754f,.022f,.022f,-.018f,-.026f,.002f)
        },warp:Slouch);
        Profile(cuff,head,30,.98f,new Row[]{
            new(1.600f,.125f,.130f,0,.009f),
            new(1.606f,.134f,.141f,0,.007f),
            new(1.645f,.136f,.142f,0,.007f),
            new(1.655f,.13f,.138f,0,.005f)
        },warp:Slouch);
        for(int i=0;i<34;i++)
        {
            float a=i*MathF.Tau/34;
            float x=MathF.Sin(a),z=MathF.Cos(a);
            Piping(0x3D6067,head,.0022f,Slouch(P(x*.133f,1.607f,z*.141f+.007f)),
                Slouch(P(x*.135f,1.628f,z*.142f+.007f)),Slouch(P(x*.133f,1.648f,z*.141f+.007f)));
        }
        Panel(Canvas,head,P(.066f,1.647f,.135f),new(.048f,.034f,.007f),-6,27,-3);
        Piping(Hide,head,.0027f,P(.055f,1.64f,.145f),P(.066f,1.654f,.140f),
            P(.074f,1.642f,.136f),P(.081f,1.645f,.131f));
    }
}
