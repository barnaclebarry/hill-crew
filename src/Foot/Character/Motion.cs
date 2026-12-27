using System;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Original, normalized key poses in metres or degrees. The contact stroke
// traverses half a cycle at the measured ground speed. During the swing the
// toe clears first, the heel passes the knee, then the foot reaches ahead.
internal static class Curves
{
    private readonly record struct Key(float T,float V);
    private static readonly Key[] PickUp={new(0,0),new(.26f,.83f),new(.41f,1),new(.58f,.90f),new(.84f,.23f),new(1,0)};
    private static readonly Key[] Swing={new(0,-.25f),new(.11f,-.274f),new(.31f,-.219f),new(.54f,-.022f),
        new(.73f,.176f),new(.91f,.268f),new(1,.25f)};
    private static readonly Key[] Step={new(0,0),new(.18f,.72f),new(.34f,1),new(.56f,.85f),
        new(.76f,.58f),new(.89f,.33f),new(1,0)};
    private static readonly Key[] Pitch={new(0,0),new(.20f,21),new(.38f,13),new(.59f,1),new(.82f,-9),new(1,0)};
    private static readonly Key[] Drop={new(0,-.92f),new(.17f,-1.27f),new(.48f,.47f),
        new(.68f,.95f),new(.84f,.32f),new(1,-.92f)};
    private static readonly Key[] Shoulder={new(0,.92f),new(.09f,.98f),new(.24f,.26f),new(.38f,-.76f),
        new(.57f,-1),new(.71f,-.5f),new(.87f,.5f),new(1,.92f)};

    // Hermite interpolation with tangent sign correction at a held pose.
    private static float Sample(Key[] keys,float t)
    {
        if(t<=0) return keys[0].V;
        if(t>=1) return keys[^1].V;
        int i=1;
        while(i<keys.Length-1 && t>keys[i].T) i++;
        var a=keys[i-1]; var b=keys[i]; float dt=b.T-a.T;
        float u=(t-a.T)/dt;
        static float Tangent(Key l,Key m,Key r) =>
            (r.V-m.V)*(m.V-l.V)<=0?0:(r.V-l.V)/(r.T-l.T);
        float first=i>1?Tangent(keys[i-2],a,b):0;
        float last=i+1<keys.Length?Tangent(a,b,keys[i+1]):0;
        return a.V+(b.V-a.V)*u*u*(3-2*u)+dt*u*(1-u)*((1-u)*first-u*last);
    }
    internal static float Stride(float t)=>t<=.5f?.25f-t:Sample(Swing,t*2-1);
    internal static float Hike(float t)=>t<=.5f?0:Sample(Step,t*2-1);
    internal static float Toe(float t)=>t<=.5f?0:Sample(Pitch,t*2-1);
    internal static float Reach(float time)=>Sample(PickUp,1-time/.40f);
    internal static float Heave(float t)=>Sample(Drop,t);
    internal static float Sleeve(float phase)=>Sample(Shoulder,phase);
}

public sealed partial class HumanRig
{
    private Link Foot(int s,float t,float run,float span)
    {
        float offset=Curves.Stride(t)*span;
        // As speed rises the toe rolls off earlier and the heel lands farther
        // behind the knee. Constrain the ankle without stretching the shank.
        float behind=MathF.Max(0,MathF.Abs(offset)-.291f);
        offset-=MathF.CopySign(behind*.72f,offset);
        float sole=Curves.Hike(t)*gait;
        float x=s*(.100f+MathF.Max(0,s*offset*move.X)*gait*.72f);
        float z=offset*move.Z*gait+lift*(.032f+s*.092f);
        float y=.10f+(s<0?groundL:groundR)+sole*(.116f+.158f*run+.112f*brace)+lift*(.152f+s*.042f);
        float pitch=Curves.Toe(t)*gait*(.58f+run*.84f)+lift*(s<0?13:-9);
        return new(new(x,y,z),Turn(pitch,s*3.2f+turn*10*(s<0?1:.48f)));
    }

    private void Leg(int s,Link pelvis,Link foot)
    {
        var start=pelvis.Point(s*.099f,-.004f,0);
        var pole=Vector3.Transform(new Vector3(.18f*s+move.X*.32f*gait,0,1),pelvis.Q);
        // Relax at rest. Reserve the last few centimetres of extension for
        // a long stride so the knees never lock at the ends of a step.
        float extension=Math.Clamp(Vector3.Distance(start,foot.P)-.822f,0,.031f)*.5f;
        var joint=Bend(start,foot.P,pole,.424f+extension,.401f+extension);
        Put(Side(s,Joint.ThighL,Joint.ThighR),new(start,Aim(joint-start,pelvis.Q)));
        Put(Side(s,Joint.KneeL,Joint.KneeR),new(joint,Aim(foot.P-joint,pelvis.Q)));
        Put(Side(s,Joint.AnkleL,Joint.AnkleR),foot);
        var sole=foot.At(0,-.10f,.045f).Contact;
        if(s<0) LeftBoot=sole; else RightBoot=sole;
    }

    private Link Spine(Link pelvis,float lean,float roll,float twist,float turning,float remote)
    {
        float age=clock+Player*.91f;
        float inhale=MathF.Sin(age*2.16f);
        var belly=Put(Joint.Spine,pelvis.At(0,.103f,0,lean*.45f,twist*.34f,roll*.55f));
        var chest=Put(Joint.Chest,belly.At(0,.178f+.0035f*inhale,0,
            lean*.55f+.54f*inhale,twist*.66f,roll*.45f));
        float focus=Curves.Reach(reaching);
        // The upper torso leads a turn, then the eyes settle on the task.
        float pitch=-lean*.67f+focus*13+carried*4+remote*7;
        float yaw=-twist*.74f+turning*16+MathF.Sin(age*1.11f)*1.65f+focus*9;
        var neck=Put(Joint.Neck,chest.At(0,.220f,0,pitch*.37f,yaw*.35f,-roll*.28f));
        var head=Put(Joint.Head,neck.At(0,.143f,.018f,pitch*.63f,yaw*.65f,-roll*.51f+1.05f*inhale));
        var blinkTime=(age+.41f)%4.71f;
        float blink=Smooth(1-MathF.Abs(blinkTime-.153f)/.085f);
        float look=MathF.Sin(age*1.07f)*.0015f+turning*.0028f;
        Put(Joint.Jaw,head.At(0,-.063f-.0015f*inhale,.043f));
        for(int s=-1;s<=1;s+=2)
        {
            Put(Side(s,Joint.BrowL,Joint.BrowR),head.At(.047f*s,.033f+.0017f*inhale+.0028f*focus,
                .101f,roll:s*(focus*7-inhale*2)));
            Put(Side(s,Joint.EyeL,Joint.EyeR),head.At(.047f*s+look,.011f-.002f*focus,.101f-.032f*blink));
            Put(Side(s,Joint.LidL,Joint.LidR),head.At(.047f*s,.020f-.010f*blink,.101f));
        }
        return chest;
    }

    private void Arm(int s,Link root,Link chest,float run,float period,bool driver)
    {
        bool right=s>0;
        var shoulder=chest.At(s*.229f,.145f,0);
        var meter=right?raised:0;
        float hold=right?carried:0;
        float attempt=right?Curves.Reach(reaching):0;
        float motion=Curves.Sleeve((phase+(right?.5f:0))%1)*-gait*move.Z;
        var swing=shoulder.At(0,0,0,-(-5+motion*(25+19*run)+brace*17+lift*(s<0?17:-9)),0,
            s*(6+5*brace+lift*16)-move.X*6*gait);
        var pivot=swing.At(0,-.302f,0,-19-run*45-lift*28-brace*13);
        var w=pivot.At(0,-.288f,0,5);
        var rotation=w.Q;
        var gripOffset=new Vector3(-s*.036f,-.069f,0);
        var idle=w.Point(gripOffset);
        Vector3 grip=idle;
        if(Seated)
        {
            var seat=driver?new Vector3(s*.165f,.306f,.373f):new Vector3(s*.154f,.128f,.273f);
            var mounted=root.At(seat.X,seat.Y,seat.Z,driver?-59:-73,driver?s*4:-s*19,-s*13);
            rotation=mounted.Q;
            grip=mounted.P;
        }
        else if(right)
        {
            var held=root.At(.244f,1.164f+.009f*MathF.Cos(period*2)*gait,.454f,0,-7,5);
            float blend=Smooth(hold);
            rotation=Quaternion.Slerp(rotation,held.Q,blend);
            grip=Vector3.Lerp(idle,held.P,blend);
            if(attempt>0)
            {
                Vector3 tip=target.HasValue?V(target.Value):root.Point(.231f,1.157f,.594f);
                grip=Vector3.Lerp(grip,Limit(shoulder.P,tip,.618f),attempt);
                rotation=Quaternion.Slerp(rotation,root.Q,attempt*.8f);
            }
        }
        var physical=grip;
        var physicalRotation=rotation;
        if(right && Carrying && carryDisplay.HasValue)
            grip=Vector3.Lerp(grip,V(carryDisplay.Value),Smooth(hold)*(1-attempt));
        if(meter>0)
        {
            var ctr=new Link(V(device.World),device.Rotation);
            grip=Vector3.Lerp(grip,ctr.Point(.040f,-.013f,.008f),meter);
            rotation=Quaternion.Slerp(rotation,ctr.Q,meter);
        }
        var desired=grip-Vector3.Transform(gripOffset,rotation);
        var wrist=Limit(shoulder.P,desired,.589f);
        var pole=Vector3.Transform(new Vector3(s*.34f,-.89f,-.51f),chest.Q);
        var elbow=Bend(shoulder.P,wrist,pole,.302f,.288f);
        var upper=Aim(elbow-shoulder.P,chest.Q);
        var lower=Aim(wrist-elbow,chest.Q);
        Put(Side(s,Joint.ShoulderL,Joint.ShoulderR),new(shoulder.P,upper));
        Put(Side(s,Joint.ElbowL,Joint.ElbowR),new(elbow,lower));
        var hand=Put(Side(s,Joint.WristL,Joint.WristR),new(wrist,rotation));
        if(right)
        {
            var shown=Put(Joint.Grip,new(hand.Point(gripOffset),rotation));
            var physicalOffset=Vector3.Transform(gripOffset,physicalRotation);
            Grip=carryDisplay.HasValue && Carrying || meter>0?
                new RigContact(Game(Limit(shoulder.P,physical-physicalOffset,.589f)+physicalOffset),physicalRotation):
                shown.Contact;
        }
        Fingers(s,hand,Seated && driver?.85f:MathF.Max(hold,MathF.Max(meter,run*.52f)),meter);
    }

    private void Fingers(int s,Link wrist,float hold,float remote)
    {
        for(int finger=0;finger<5;finger++)
        {
            bool isThumb=finger==0;
            var lengths=Lengths(finger);
            int first=(int)Digit(s,finger);
            var origin=wrist.Point(DigitRoot(s,finger));
            float tight=hold*(isThumb?.92f:1);
            float curve=(isThumb?24:9+finger*3)+tight*(isThumb?31:51);
            float forward=isThumb?-28+tight*19:0;
            var start=wrist.Q*Turn(forward,0,-s*curve);
            var mid=start*Turn(0,0,-s*(isThumb?17+tight*12:16+tight*62));
            var tip=mid*Turn(0,0,-s*(isThumb?9+tight*10:9+tight*37));
            Vector3 next=origin+Vector3.Transform(-Vector3.UnitY*lengths.X,start);
            Vector3 last=next+Vector3.Transform(-Vector3.UnitY*lengths.Y,mid);
            Vector3 end=last+Vector3.Transform(-Vector3.UnitY*lengths.Z,tip);
            if(remote>0 && finger<2)
            {
                var goal=Vector3.Lerp(end,V(isThumb?thumb:index),remote);
                float l=lengths.Y+lengths.Z;
                end=Limit(origin,goal,lengths.X+l-.0001f);
                var pole=Vector3.Transform(new Vector3(isThumb?.22f:-.1f,isThumb?.7f:-.35f,
                    isThumb?-1:1),wrist.Q);
                next=Bend(origin,end,pole,lengths.X,l);
                last=Vector3.Lerp(next,end,lengths.Y/l);
                start=Aim(next-origin,wrist.Q);
                mid=Aim(last-next,wrist.Q);
                tip=Aim(end-last,wrist.Q);
            }
            bones[first]=new(origin,start);
            bones[first+1]=new(next,mid);
            bones[first+2]=new(last,tip);
            if(s>0 && finger==0) RightThumbPad=new(Game(end),tip);
            if(s>0 && finger==1) RightIndexPad=new(Game(end),tip);
        }
    }
}
