using System;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

internal sealed partial class TrailMesh
{
    private static Skin CoatBone(Vector3 p)
    {
        if(p.Y<1.04f) return new(Joint.Pelvis,Joint.Spine,Math.Clamp((p.Y-.943f)/.097f,0,1));
        return new(Joint.Spine,Joint.Chest,Math.Clamp((p.Y-1.040f)/.195f,0,1));
    }

    private void Jacket()
    {
        var body=Joint.Chest;
        var waist=Joint.Pelvis;
        // An unstructured waxed coat. Wider toward the hem with a folded
        // storm flap, slightly dropped tail and broken-in shoulder yoke.
        Profile(coat,body,30,.82f,new Row[] {
            new(.897f,.187f,.132f,0,-.005f,.004f),
            new(.912f,.202f,.139f,-.002f,-.003f,.005f),
            new(.955f,.198f,.136f,0,-.004f,.006f),
            new(1.007f,.186f,.128f,.003f,-.005f,.006f),
            new(1.04f,.182f,.127f,.002f,-.006f,.007f),
            new(1.052f,.186f,.131f,.001f,-.006f,.005f),
            new(1.062f,.174f,.119f,0,-.004f,.002f),
            new(1.104f,.18f,.122f,0,-.004f,.005f),
            new(1.185f,.194f,.133f,0,-.004f,.004f),
            new(1.256f,.205f,.139f,0,-.004f,.004f),
            new(1.326f,.214f,.133f,0,-.002f,.003f),
            new(1.365f,.226f,.113f,0,0,.002f),
            new(1.392f,.20f,.102f,0,0,.002f),
            new(1.428f,.094f,.087f)
        },CoatBone,p=>p.Y<.93f?p+Vector3.UnitY*(p.Z*.083f):p);

        Profile(fold,waist,28,.82f,new Row[] {
            new(.894f,.19f,.134f,0,-.005f,.004f),new(.905f,.202f,.141f,0,-.004f,.004f),
            new(.915f,.205f,.142f,0,-.004f,.004f)},warp:p=>p+Vector3.UnitY*(p.Z*.083f));
        var zip=new[]{P(-.005f,.909f,.137f),P(-.005f,.972f,.136f),P(-.002f,1.043f,.132f),
            P(-.003f,1.063f,.124f),P(-.001f,1.14f,.128f),P(0,1.259f,.143f),
            P(.002f,1.337f,.133f),P(.005f,1.376f,.118f)};
        Braid(fold,body,8,zip,_=>.017f,i=>CoatBone(zip[i]),.54f);
        for(int i=0;i<zip.Length;++i) zip[i]+=P(.011f,0,.007f);
        Braid(HideShade,body,6,zip,_=>.0036f,i=>CoatBone(zip[i]));
        for(int i=0;i<6;++i)
        {
            var at=zip[new[]{0,1,2,4,5,6}[i]]+P(-.011f,.008f,.001f);
            Bud(Brass,CoatBone(at),at,new(.006f,.006f,.003f),steps:8);
        }

        // The contrasting shoulder and collar remain legible above tall grass.
        Profile(light,body,28,.82f,new Row[] {
            new(1.307f,.211f,.142f,0,-.003f,.002f),new(1.348f,.221f,.131f,0,-.001f,.002f),
            new(1.376f,.227f,.116f),new(1.403f,.173f,.109f),new(1.431f,.096f,.088f)
        },warp:v=>v.Y<1.32f?v+P(0,.086f*MathF.Abs(v.X),0):v);
        Loft(Wool,Joint.Neck,20,
            new(1.373f,.080f,.080f),new(1.45f,.079f,.079f,0,.004f),
            new(1.492f,.069f,.072f,0,.005f));
        Profile(IndigoDark,body,24,.86f,new Row[] {
            new(1.369f,.115f,.111f),new(1.404f,.138f,.132f),
            new(1.436f,.133f,.127f),new(1.46f,.116f,.111f)
        },warp:p=>p+P(0,-p.Z*.22f,0));
        for(int s=-1;s<=1;s+=2)
        {
            var collar=new[] {P(.019f*s,1.355f,.132f),P(.06f*s,1.363f,.134f),
                P(.128f*s,1.396f,.097f),P(.125f*s,1.439f,.018f),
                P(.095f*s,1.461f,-.077f),P(.041f*s,1.464f,-.112f),P(0,1.463f,-.119f)};
            Braid(FleeceShade,body,10,collar,i=>i==0?.015f:.028f);
            for(int i=0;i<collar.Length;++i) collar[i]+=P(.002f*s,.008f,.003f);
            Braid(Fleece,body,10,collar,i=>i==0?.014f:.026f);
            Piping(fold,body,.0033f,P(.02f*s,1.305f,.14f),P(.095f*s,1.314f,.128f),
                P(.17f*s,1.322f,.094f),P(.208f*s,1.323f,.053f));
            Piping(fold,body,.004f,P(0,1.304f,-.146f),P(.104f*s,1.311f,-.132f),
                P(.164f*s,1.318f,-.099f),P(.204f*s,1.321f,-.055f));
            // Angled hand warmers.
            Panel(fold,new Skin(waist,Joint.Spine,.63f),P(s*.125f,.982f,.112f),
                P(.031f,.102f,.016f),-5,s*28,-s*29);
            Panel(light,new Skin(waist,Joint.Spine,.63f),P(s*.119f,.986f,.118f),
                P(.016f,.102f,.012f),-5,s*28,-s*29);
            // Bellows pockets and folded flaps.
            float skew=s>0?-1.5f:2.4f;
            Panel(fold,body,P(s*.092f,1.232f,.132f),P(.123f,.113f,.024f),4,s*15,skew);
            Panel(coat,body,P(s*.091f,1.234f,.14f),P(.114f,.105f,.022f),4,s*15,skew);
            Panel(light,body,P(s*.092f,1.274f,.149f),P(.126f,.039f,.019f),-7,s*15,skew);
            Bud(Brass,body,P(s*.092f,1.266f,.159f),P(.007f,.007f,.004f));
        }
        TrailBadge();
        // An enamel mountain pin over the heart.
        Panel(IndigoDark,body,new(-.087f,1.323f,.136f),new(.057f,.027f,.007f),-4,-15,1);
        Piping(Ochre,body,.0031f,new(-.107f,1.317f,.134f),new(-.094f,1.330f,.138f),
            new(-.087f,1.32f,.141f),new(-.079f,1.327f,.143f),new(-.069f,1.316f,.146f));
        Piping(Brass,body,.005f,P(-.018f,1.344f,.139f),P(-.026f,1.360f,.143f),
            P(-.017f,1.37f,.134f),P(.011f,1.37f,.129f));
    }

    // A stitched sunrise over two peaks, legible even when only the top of
    // the coat is visible through the long grass. Its seams conform to the
    // jacket and share the same cloth weights as the underlying back panel.
    private void TrailBadge()
    {
        var body=Joint.Chest;
        Vector3 Back(float x,float y,float relief=0) =>
            P(x,y,-.147f+(1.25f-y)*.072f+.98f*x*x-relief);
        void Sew(uint color,float thickness,params Vector3[] path)=>
            Braid(color,body,7,path,_=>thickness,i=>CoatBone(path[i]));
        Profile(Wool,body,20,.74f,new Row[]{
            new(1.165f,.019f,.003f),new(1.17f,.047f,.005f),
            new(1.181f,.081f,.006f),new(1.201f,.098f,.006f),
            new(1.252f,.099f,.006f),new(1.275f,.084f,.006f),
            new(1.288f,.052f,.005f),new(1.292f,.025f,.003f)
        },CoatBone,v=>Back(v.X,v.Y,-v.Z));
        Sew(Canvas,.0023f, Back(-.039f,1.175f,.006f),Back(-.072f,1.185f,.006f),
            Back(-.09f,1.204f,.006f),Back(-.09f,1.249f,.006f),Back(-.076f,1.268f,.006f),
            Back(-.045f,1.281f,.006f),Back(0,1.285f,.006f),Back(.045f,1.281f,.006f),
            Back(.076f,1.268f,.006f),Back(.09f,1.249f,.006f),Back(.09f,1.204f,.006f),
            Back(.072f,1.185f,.006f),Back(.039f,1.175f,.006f),Back(0,1.173f,.006f),Back(-.039f,1.175f,.006f));
        Bud(Ochre,body,Back(.041f,1.252f,.006f),P(.014f,.014f,.004f),0,-4,0,12);
        Sew(Fleece,.0056f,Back(-.076f,1.217f,.009f),Back(-.029f,1.261f,.009f),
            Back(.008f,1.219f,.009f),Back(.027f,1.234f,.009f),Back(.067f,1.205f,.009f));
        Sew(Brass,.0038f,Back(-.066f,1.204f,.009f),Back(.036f,1.204f,.009f),
            Back(-.026f,1.187f,.009f),Back(.01f,1.187f,.009f));
        for(int s=-1;s<=1;s+=2)
        {
            var belt=new Skin(Joint.Pelvis,Joint.Spine,.29f);
            Panel(fold,belt,P(s*.137f,.967f,-.111f),P(.099f,.038f,.011f),0,-s*33,s*5);
            Panel(light,belt,P(s*.145f,.972f,-.112f),P(.076f,.025f,.009f),0,-s*33,s*5);
            Bud(Brass,belt,P(s*.12f,.971f,-.134f),P(.006f,.006f,.004f),steps:8);
        }
        Panel(Hide,body,P(0,1.46f,-.140f),P(.021f,.041f,.006f),-8);
    }

    private void Sleeve(int s)
    {
        var upper=Side(s,Joint.ShoulderL,Joint.ShoulderR);
        var elbow=Side(s,Joint.ElbowL,Joint.ElbowR);
        var wrist=Side(s,Joint.WristL,Joint.WristR);
        float x=.229f*s;
        Skin Weights(Vector3 v)
        {
            if(v.Y>1.339f) return new(upper,Joint.Chest,Math.Clamp((v.Y-1.339f)*5,0,.38f));
            if(v.Y>1.139f) return upper;
            if(v.Y<.833f) return new(elbow,wrist,Math.Clamp((.833f-v.Y)*5.5f,0,.41f));
            return new(elbow,upper,Math.Clamp((v.Y-.977f)/.162f,0,1));
        }
        Profile(coat,upper,18,.90f,new Row[] {
            new(.813f,.050f,.055f,x),new(.846f,.061f,.065f,x,0,.003f),
            new(.876f,.073f,.075f,x,-.003f,.005f),new(.90f,.067f,.066f,x,0,.004f),
            new(.927f,.072f,.078f,x,.003f,.005f),new(.985f,.073f,.083f,x,.003f,.004f),
            new(1.021f,.068f,.075f,x,0,.003f),new(1.043f,.078f,.086f,x,-.003f,.006f),
            new(1.073f,.075f,.073f,x,0,.004f),new(1.109f,.071f,.081f,x,-.003f,.007f),
            new(1.131f,.067f,.078f,x,-.002f,.004f),new(1.195f,.076f,.081f,x,0,.003f),
            new(1.304f,.079f,.089f,x,0,.003f),new(1.351f,.085f,.091f,x-.009f*s),
            new(1.389f,.073f,.074f,x-.022f*s),new(1.405f,.051f,.055f,x-.034f*s),
            new(1.408f,.023f,.039f,x-.045f*s)
        },Weights);
        Loft(fold,elbow,16,new(.806f,.051f,.053f,x),new(.82f,.060f,.061f,x),new(.859f,.070f,.073f,x));
        Row piping=new(.840f,.079f,.081f,x,0,.001f);
        Vector3 Slant(Vector3 p)=>p+P(0,p.Z*.072f,0);
        Profile(FleeceShade,elbow,16,.88f,new Row[] {
            new(.814f,.066f,.066f,x),new(.822f,.076f,.076f,x,0,.001f),piping
        },warp:Slant);
        Profile(Fleece,elbow,16,.88f,new Row[] {
            piping,new(.864f,.082f,.085f,x,0,.002f),new(.875f,.080f,.082f,x)
        },warp:Slant);
        // Wrap the leather reinforcement through the elbow deformation.
        // A rigid rectangle would lift away from both ends on a steering pose.
        Profile(Hide,elbow,14,.66f,new Row[]{
            new(.982f,.019f,.006f,x,-.078f),new(.993f,.038f,.011f,x,-.078f),
            new(1.019f,.051f,.014f,x,-.074f),new(1.042f,.055f,.016f,x,-.087f),
            new(1.065f,.052f,.015f,x,-.077f),new(1.091f,.045f,.015f,x,-.078f),
            new(1.109f,.034f,.011f,x,-.081f),new(1.116f,.014f,.006f,x,-.081f)
        },Weights,p=>p+P(0,0,5.45f*(p.X-x)*(p.X-x)));
        if(s<0)
        {
            var patch=P(x-.077f,1.243f,0);
            Panel(IndigoDark,upper,patch,new(.099f,.088f,.018f),0,-90);
            Panel(Ochre,upper,patch+P(-.009f,0,0),new(.082f,.070f,.013f),0,-90);
            Piping(IndigoDark,upper,.006f,P(x-.096f,1.229f,-.032f),
                P(x-.096f,1.258f,-.01f),P(x-.096f,1.239f,.005f),
                P(x-.096f,1.247f,.021f),P(x-.096f,1.23f,.035f));
        }
    }
}
