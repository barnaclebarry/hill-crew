using System;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

internal sealed partial class TrailMesh
{
    private void Trousers()
    {
        Profile(IndigoDark,Joint.Pelvis,24,.8f,new Row[]{
            new(.815f,.139f,.088f,0,-.017f),new(.865f,.174f,.122f,0,-.012f),
            new(.93f,.169f,.123f),new(1.001f,.154f,.10f)
        });
        for(int s=-1;s<=1;s+=2)
        {
            var thigh=Side(s,Joint.ThighL,Joint.ThighR);
            var knee=Side(s,Joint.KneeL,Joint.KneeR);
            var ankle=Side(s,Joint.AnkleL,Joint.AnkleR);
            float x=.099f*s;
            Skin Weight(Vector3 p)
            {
                if(p.Y<.306f) return new(ankle,knee,Math.Clamp((p.Y-.181f)/.125f,0,1));
                if(p.Y>.835f) return new(thigh,Joint.Pelvis,Math.Clamp((p.Y-.835f)/.101f,0,1));
                if(p.Y>.563f) return thigh;
                return new(knee,thigh,Math.Clamp((p.Y-.424f)/.139f,0,1));
            }
            Profile(Indigo,thigh,16,.865f,new Row[]{
                new(.172f,.053f,.061f,x),new(.196f,.058f,.065f,x,0,.003f),
                new(.241f,.072f,.074f,x,.004f,.007f),new(.25f,.067f,.074f,x,0,.004f),
                new(.26f,.072f,.077f,x,0,.005f),new(.27f,.066f,.074f,x,0,.005f),
                new(.329f,.068f,.079f,x,-.01f,.003f),new(.388f,.069f,.076f,x,-.008f,.004f),
                new(.453f,.064f,.070f,x,.007f,.006f),new(.471f,.071f,.074f,x,.009f,.006f),
                new(.506f,.074f,.079f,x,.013f,.005f),new(.538f,.065f,.073f,x,.008f,.007f),
                new(.552f,.077f,.082f,x,.005f,.005f),new(.637f,.08f,.092f,x,0,.004f),
                new(.745f,.091f,.106f,x,0,.004f),new(.821f,.100f,.109f,x,0,.004f),
                new(.902f,.094f,.115f,x*.95f,0,.003f),new(.944f,.084f,.101f,x*.88f)
            },Weight);
            // Stitched knee reinforcement, side pocket and tape down the outer leg.
            Profile(IndigoDark,thigh,12,.68f,new Row[]{
                new(.43f,.021f,.004f,x,.074f),new(.44f,.043f,.012f,x,.074f),
                new(.459f,.054f,.017f,x,.077f),new(.483f,.061f,.022f,x,.085f),
                new(.497f,.064f,.024f,x,.087f),new(.515f,.064f,.021f,x,.085f),
                new(.541f,.061f,.015f,x,.08f),new(.562f,.057f,.011f,x,.081f),
                new(.576f,.036f,.007f,x,.078f),new(.579f,.022f,.004f,x,.078f)
            },Weight,p=>p-P(0,0,4.8f*(p.X-x)*(p.X-x)));
            Panel(IndigoDark,thigh,P(x+.086f*s,.714f,0),new(.137f,.141f,.032f),-3,s*90,2);
            Panel(IndigoLight,thigh,P(x+.097f*s,.755f,0),new(.142f,.041f,.021f),0,s*90,-2);
            Bud(Brass,thigh,P(x+.108f*s,.752f,0),new(.004f,.006f,.006f),steps:8);
            // Follow the same ankle fold as the trouser when kneeling.
            var tape=new Vector3[]{new(x+.070f*s,.261f,.006f),
                new(x+.069f*s,.354f,-.004f),new(x+.065f*s,.433f,.005f)};
            Braid(IndigoLight,knee,6,tape,_=>.0038f,i=>Weight(tape[i]));
            Boot(s);
        }
    }

    private void Boot(int s)
    {
        float x=.099f*s;
        var ankle=Side(s,Joint.AnkleL,Joint.AnkleR);
        Profile(Rubber,ankle,20,.66f,new Row[]{
            new(.002f,.069f,.126f,x,.045f),new(.012f,.075f,.138f,x,.045f),
            new(.041f,.077f,.14f,x,.046f),new(.050f,.072f,.135f,x,.045f)
        });
        Profile(HideLight,ankle,20,.67f,new Row[]{
            new(.034f,.078f,.141f,x,.046f),new(.043f,.078f,.141f,x,.046f),
            new(.05f,.074f,.138f,x,.046f)
        });
        Profile(Hide,ankle,20,.71f,new Row[]{
            new(.045f,.075f,.139f,x,.046f),new(.073f,.075f,.137f,x,.046f),
            new(.094f,.073f,.124f,x,.039f),new(.119f,.068f,.092f,x,.015f),
            new(.139f,.064f,.078f,x,.003f),new(.191f,.069f,.08f,x,-.002f),
            new(.202f,.064f,.076f,x,-.002f)
        });
        Profile(HideShade,ankle,16,.78f,new Row[]{
            new(.049f,.071f,.057f,x,.13f),new(.074f,.07f,.054f,x,.13f),
            new(.088f,.065f,.046f,x,.13f),new(.102f,.050f,.032f,x,.121f)
        });
        Loft(HideShade,ankle,16,new(.175f,.071f,.082f,x,-.002f),
            new(.185f,.078f,.087f,x,-.002f),new(.211f,.077f,.086f,x,-.003f),new(.218f,.073f,.083f,x));
        Panel(HideShade,ankle,P(x,.15f,.083f),P(.073f,.105f,.016f),-10,0);
        for(int j=0;j<3;j++)
        {
            float y=.115f+j*.022f;
            float z=.099f-.005f*j;
            for(int t=-1;t<=1;t+=2)
            {
                Piping(Ochre,ankle,.0033f,P(x+t*.039f,y,z-.012f),
                    P(x,y+.011f,z),P(x-t*.038f,y+.021f,z-.016f));
            }
        }
        for(int j=0;j<4;j++)
            Panel(Rubber,ankle,P(x,.005f,-.05f+j*.058f),P(.122f,.009f,.032f));
    }

    private void Glove(int s)
    {
        var wrist=Side(s,Joint.WristL,Joint.WristR);
        var arm=Side(s,Joint.ElbowL,Joint.ElbowR);
        float x=.229f*s;
        var camel=0xAD6234u;
        var flax=0xDA9450u;
        // A flared cuff at the sleeve, shaped palm and reinforced thenar pad.
        // Adjacent rings share positions and bone weights. A rigid band laid
        // over the moving cuff sticks out badly when looking down at a hook.
        Skin Cuff(Vector3 p)=>new(wrist,arm,Math.Clamp((p.Y-.748f)/.054f,0,1));
        Row joint=new(.761f,.045f,.052f,x);
        Profile(Hide,wrist,20,.89f,new Row[]{
            new(.742f,.037f,.047f,x),new(.745f,.041f,.049f,x),
            new(.752f,.043f,.050f,x),joint
        },Cuff);
        Profile(HideShade,wrist,20,.89f,new Row[]{
            joint,new(.769f,.046f,.054f,x),new(.779f,.051f,.058f,x),
            new(.8f,.059f,.062f,x),new(.826f,.061f,.064f,x)
        },Cuff);
        Profile(camel,wrist,18,.80f,new Row[]{
            new(.673f,.014f,.037f,x-.007f*s),
            new(.680f,.023f,.046f,x-.006f*s),
            new(.694f,.029f,.052f,x-.005f*s),
            new(.715f,.030f,.054f,x-.002f*s),
            new(.739f,.033f,.048f,x),
            new(.756f,.037f,.045f,x),new(.767f,.036f,.043f,x)
        },warp:p=>p+P(s*.31f*MathF.Max(0,(x-p.X)*s),0,0));
        Bud(Hide,wrist,P(x-.017f*s,.724f,.022f),P(.012f,.031f,.027f),14);
        Panel(HideLight,wrist,P(x+.029f*s,.715f,.004f),P(.076f,.050f,.009f),
            0,s*90,1);
        Piping(flax,wrist,.0019f,P(x+.035f*s,.713f,-.029f),P(x+.035f*s,.702f,-.001f),
            P(x+.033f*s,.708f,.038f));
        for(int f=0;f<5;f++)
        {
            var bone=Digit(s,f);
            var size=Lengths(f);
            float a=Bind[(int)bone].Y,b=a-size.X,c=b-size.Y,d=c-size.Z;
            float r=f==0?.0160f:f==1?.0121f:f==4?.0115f:.0130f;
            var at=Bind[(int)bone];
            Row R(float y,float scale)=>new(y,r*scale,r*scale*.94f,at.X,at.Z);
            Skin Weight(Vector3 v)
            {
                if(v.Y>a-.008f) return new(bone,wrist,Math.Clamp((v.Y-a+.008f)/.020f,0,1));
                if(v.Y>b-.009f) return new(bone,bone+1,Math.Clamp((b+.009f-v.Y)/.018f,0,1));
                return new(bone+1,bone+2,Math.Clamp((c+.008f-v.Y)/.016f,0,1));
            }
            Profile(camel,bone,9,.87f,new Row[]{
                R(d,.36f),R(d+.0035f,.79f),R(d+.008f,.91f),R(c-.005f,.83f),
                R(c,.94f),R(c+.006f,.95f),R(b-.004f,.96f),R(b,1.025f),
                R(b+.008f,1),R(a-.012f,1.13f),R(a-.004f,1.31f),R(a+.011f,1.19f)
            },Weight);
            Profile(Hide,bone+2,9,.88f,new Row[]{
                R(d-.0005f,.35f),R(d+.003f,.85f),R(d+.009f,.975f),R(c-.008f,.923f)
            });
            Piping(flax,bone,.0013f,P(at.X+s*r*1.06f,a-.008f,at.Z),
                P(at.X+s*r,b+.008f,at.Z));
        }
    }
}
