using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    // The separate low-bandwidth practice scene consumes this contact proxy.
    // These samples do not define or instantiate the in-game human mesh.
    private void Diagnostics()
    {
        sampleCount=0;
        const uint boot=0x613C2B,sole=0x282523,pants=0x314451,skin=0xBC7750,
            hair=0x34231B,dark=0x202126,thread=0xE8B869,glove=0x9F5A2E;
        void Add(Link anchor,float x,float y,float z,uint rgb,bool mask=false,Shape kind=Shape.Block) =>
            pieces[sampleCount++]=new(kind,anchor.P,anchor.Q,new(x,y,z),rgb,mask);
        var pelvis=Bone(Joint.Pelvis);
        var chest=Bone(Joint.Chest);
        var head=Bone(Joint.Head);
        Add(pelvis,.317f,.17f,.21f,pants);
        Add(pelvis.At(0,.06f,0),.34f,.055f,.233f,boot);
        Add(pelvis.At(0,.06f,.12f),.061f,.041f,.012f,thread);
        Add(chest,.389f,.42f,.243f,Jacket,true);
        Add(chest.At(0,0,.125f),.012f,.418f,.008f,dark,true);
        Add(chest.At(-.097f,.033f,.127f),.12f,.106f,.018f,Jacket,true);
        Add(chest.At(-.097f,.072f,.14f),.121f,.021f,.014f,thread,true);
        Add(chest.At(0,.21f,0),.223f,.094f,.207f,dark,true,Shape.Round);
        Add(head,.234f,.266f,.218f,skin,true,Shape.Round);
        Add(head.At(0,.015f,-.052f),.249f,.24f,.173f,hair,true,Shape.Round);
        Add(head.At(0,.111f,0),.247f,.143f,.237f,Jacket,true,Shape.Round);
        Add(head.At(0,.071f,.015f),.255f,.056f,.235f,dark,true);
        Add(head.At(0,.077f,.135f),.047f,.033f,.01f,thread,true);
        Add(head.At(0,-.018f,.103f),.037f,.04f,.048f,skin,true,Shape.Round);
        Add(head.At(0,-.061f,.091f),.055f,.008f,.014f,hair,true);
        for(int side=-1;side<=1;side+=2)
        {
            Add(Bone(Side(side,Joint.EyeL,Joint.EyeR)),.021f,.027f,.012f,dark,true,Shape.Round);
            Add(head.At(.109f*side,-.018f,-.003f),.04f,.068f,.049f,skin,true,Shape.Round);
            var foot=Bone(Side(side,Joint.AnkleL,Joint.AnkleR));
            Add(Bone(Side(side,Joint.ThighL,Joint.ThighR)).At(0,-.21f,0),.155f,.433f,.174f,pants);
            Add(Bone(Side(side,Joint.KneeL,Joint.KneeR)).At(0,-.19f,0),.134f,.412f,.141f,pants);
            Add(foot.At(0,-.012f,.045f),.142f,.143f,.258f,boot);
            var soleCenter=new Link(foot.P+Vector3.Transform(new Vector3(0,-.0765f,.045f),pelvis.Q),foot.Q);
            Add(soleCenter,.155f,.047f,.277f,sole);
            var elbow=Bone(Side(side,Joint.ElbowL,Joint.ElbowR));
            Add(Bone(Side(side,Joint.ShoulderL,Joint.ShoulderR)).At(0,-.123f,0),.145f,.354f,.157f,Jacket,false,Shape.Round);
            Add(elbow.At(0,-.124f,0),.124f,.277f,.136f,Jacket);
            Add(elbow.At(0,-.213f,0),.128f,.05f,.144f,thread);
            var hand=side>0?new Link(V(Hand),Grip.Rotation):Bone(Joint.WristL).At(.036f,-.069f,0);
            Add(hand,.116f,.15f,.13f,glove,false,Shape.Round);
        }
    }
}
