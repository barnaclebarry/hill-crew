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
    private static readonly Vector3 DeviceGrip=new(.040f,-.013f,.008f);

    // The solved sole includes turns, the low shuffle and landing. Compare
    // to the smoothed support of this foot, not the other foot on a bank.
    internal float SoleGap(bool left,float rootHeight)
    {
        var point=(left?LeftBoot:RightBoot).World;
        return OnDeck ? Vector3.Dot(V(point)-deckBase,deckUp) :
            point.Y-rootHeight-(left?groundL:groundR);
    }
    internal bool OnLedge=>mantle>0;
    private Link Foot(int s,float t,float run,float span)
    {
        // Shorter ground contact at speed leaves a flight phase. In the
        // planted interval offset travels at -speed, including in reverse.
        float side=move.X*move.X;
        float stance=(.5f-.208f*run)*(1-.35f*side);
        float gaitTime=t<stance?t*.5f/stance:.5f+.5f*(t-stance)/(1-stance);
        float offset=Curves.Stride(gaitTime)*span*(stance*2)*gait;
        float sole=Curves.Hike(gaitTime)*gait;
        float x=s*(.100f+.159f*side*gait)+offset*move.X;
        float z=offset*move.Z+lift*(.032f+s*.092f);
        float rise=s<0?groundL:groundR;
        float liftHeight=MathF.Min(.116f+.146f*run+.083f*brace+.082f*wading,.364f-MathF.Max(0,rise)*.86f);
        float y=.10f+rise+sole*liftHeight+lift*(.152f+s*.042f);
        float pitch=Curves.Toe(gaitTime)*move.Z*gait*(.58f+run*.84f)+lift*(s<0?13:-9);
        float pivot=(pivotPhase+(s>0?.5f:0))%1;
        float swivel=Curves.Stride(pivot)*84*stepTurn;
        y+=Curves.Hike(pivot)*.057f*MathF.Abs(stepTurn);
        var position=Vector3.Transform(new Vector3(x,y,z),Turn(yaw:swivel));
        return new(position,Turn(pitch,s*3.2f+swivel+move.X*11*gait));
    }

    private void Leg(int s,Link pelvis,Link foot)
    {
        if(floating>0) WaterLeg(s,ref foot);
        BraceLeg(s,ref pelvis,ref foot);
        var start=pelvis.Point(s*.099f,-.004f,0);
        var pole=Vector3.Transform(new Vector3((.18f+.12f*Crouch)*s+move.X*(.32f-.24f*Crouch)*gait,0,1),pelvis.Q);
        BedLeg(s,ref foot,ref pole);
        TuckLeg(s,ref foot);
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
        BraceBody(ref pelvis,ref lean,ref roll,ref twist,inhale);
        var belly=Put(Joint.Spine,pelvis.At(0,.103f,0,lean*.45f,twist*.34f,roll*.55f));
        var chest=Put(Joint.Chest,belly.At(0,.178f+.0035f*inhale,0,
            lean*.55f+.54f*inhale,twist*.66f,roll*.45f));
        float focus=Curves.Reach(reaching);
        // The upper torso leads a turn, then the eyes settle on the task.
        float pitch=-lean*(.67f+.25f*Crouch)+focus*13+carried*4+remote*7;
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
        var shoulder=(pressure>0?unbracedChest:chest).At(s*.229f,.145f,0);
        var meter=right?raised:0;
        float hold=right?carried:LampHand;
        float attempt=right?Curves.Reach(reaching):0;
        float motion=Curves.Sleeve((phase+(right?.5f:0))%1)*-gait*move.Z;
        var swing=shoulder.At(0,0,0,-(-5+motion*(25+19*run-14*Crouch)+brace*25+lift*(s<0?17:-9)+27*Crouch),0,
            s*(6+5*brace+lift*16+6*Crouch)-move.X*6*gait);
        var pivot=swing.At(0,-.302f,0,-19-run*45-lift*28-brace*21-44*Crouch);
        var w=pivot.At(0,-.288f,0,5);
        var rotation=w.Q;
        var gripOffset=new Vector3(-s*.036f,-.069f,0);
        var idle=w.Point(gripOffset);
        if(Crouch>0)
        {
            // Counterbalance with the forearms clear of the bent knees.
            var bracePalm=root.At(s*.302f-move.X*gait*.032f,.562f+.027f*motion,
                .423f+.057f*motion,-66, -s*14,s*14);
            idle=Vector3.Lerp(idle,bracePalm.P,Crouch);
            rotation=Quaternion.Slerp(rotation,bracePalm.Q,Crouch);
        }
        if(wading>0 && !Seated)
        {
            var steady=root.At(s*.392f,1.028f-.32f*Crouch+.052f*motion,.307f,-59,s*13,-s*19);
            idle=Vector3.Lerp(idle,steady.P,wading);
            rotation=Quaternion.Slerp(rotation,steady.Q,wading);
        }
        BedHand(s,ref idle,ref rotation);
        if(floating>0) WaterReach(s,ref idle,ref rotation);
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
            float above=MathF.Max(1.164f-.49f*Crouch,Immersion+.113f);
            var held=root.At(.244f,above+.009f*MathF.Cos(period*2)*gait,.454f,-19,10,7);
            float blend=Smooth(hold);
            rotation=Quaternion.Slerp(rotation,held.Q,blend);
            grip=Vector3.Lerp(idle,held.P,blend);
            if(attempt>0)
            {
                Vector3 tip=target.HasValue?V(target.Value):root.Point(.231f,1.157f-.49f*Crouch,.594f);
                grip=Vector3.Lerp(grip,Limit(shoulder.P,tip,.618f),attempt);
                rotation=Quaternion.Slerp(rotation,root.Q,attempt*.8f);
            }
        }
        else if(lampDraw>0) RaiseLamp(root,ref grip,ref rotation);
        if(mantle>0 && (!right || (!Carrying && meter==0))) BracePalm(s,ref grip,ref rotation);
        var physical=grip;
        var physicalRotation=rotation;
        var previousShoulder=shoulder.P;
        if(rest>0) RelaxSleeve(s,gripOffset,ref shoulder,ref grip,ref rotation);
        if(pressure>0)
        {
            shoulder=chest.At(s*.229f,.145f,0);
            BraceHand(s,ref grip,ref rotation);
        }
        if(right && Carrying && eyeWeight>0)
        {
            float weight=Smooth(hold)*Smooth(eyeWeight)*(1-attempt);
            grip=Vector3.Lerp(grip,root.Point(localCarry),weight);
            var hook=Turn(-19,10,7);
            if(floating>0)
            {
                // The chest rolls underneath the carrying arm on every
                // stroke. Turn the strap over with the glove at steep pitch.
                float down=Smooth(localPitch/85);
                hook=Quaternion.Slerp(hook,Turn(-27,14+40*down,7-46*down),FloatWeight);
            }
            rotation=Quaternion.Slerp(rotation,root.Q*Turn(localPitch)*hook,weight);
        }
        if(meter>0)
        {
            var ctr=new Link(V(device.World),device.Rotation);
            grip=Vector3.Lerp(grip,ctr.Point(DeviceGrip),meter);
            rotation=Quaternion.Slerp(rotation,ctr.Q,meter);
        }
        HoldHand(s,ref shoulder,ref grip,ref rotation);
        // Rotate the palm about the pull loop independently of the hook. With a
        // device the index follows its back edge, thumb on the near face.
        var fist=Turn(roll:-58*s*Smooth(hold)*(1-attempt));
        var palm=rotation*Quaternion.Slerp(fist,Turn(-113,-9),meter);
        var socket=Vector3.Lerp(Vector3.Transform(gripOffset,fist),new(-.030f,.029f,.059f),meter);
        var local=Vector3.Transform(socket,rotation);
        var hand=PoseArm(s,shoulder,chest,grip-local,palm);
        var wrist=hand.P;
        if(right)
        {
            var shown=Put(Joint.Grip,new(wrist+local,rotation));
            var physicalOffset=Vector3.Transform(gripOffset,physicalRotation*fist);
            Grip=eyeWeight>0 && Carrying || meter>0 || pressure>0?
                new RigContact(Game(Limit(previousShoulder,physical-physicalOffset,.589f)+physicalOffset),physicalRotation):
                shown.Contact;
        }
        else if(lampDraw>0 && !Seated) PlaceLamp(chest,wrist+local,rotation);
        Fingers(s,hand,Seated && driver?.85f:MathF.Max(GripWeight,MathF.Max(hold,MathF.Max(meter,run*.52f))),meter);
    }

    private Link PoseArm(int s,Link shoulder,Link chest,Vector3 desired,Quaternion palm)
    {
        var wrist=Limit(shoulder.P,desired,.589f);
        var pole=Vector3.Transform(new Vector3(s*(.34f+.87f*Crouch),-.89f,-.51f),chest.Q);
        // Keep the elbow behind the closed glove while the other arm pulls.
        if(s>0 && Carrying && floating>0)
            pole+=Vector3.Transform(Vector3.UnitY,palm)*FloatWeight;
        if(sitting>0 && (s>0 || LampHand==0))
            pole=Vector3.Lerp(pole,Vector3.Transform(new Vector3(s*.28f,-.48f,-.22f),bed.Q),BedWeight);
        var elbow=Bend(shoulder.P,wrist,pole,.302f,.288f);
        var upper=Aim(elbow-shoulder.P,chest.Q);
        var lower=Aim(wrist-elbow,chest.Q);
        // Share twist between the forearm and the wrist rather than pulling
        // the cuff inside out on a steep downward look.
        var palmAxis=Aim(wrist-elbow,palm);
        float agreement=MathF.Abs(Quaternion.Dot(lower,palmAxis));
        lower=Quaternion.Slerp(lower,palmAxis,Smooth(agreement*4)*.61f);
        Put(Side(s,Joint.ShoulderL,Joint.ShoulderR),new(shoulder.P,upper));
        Put(Side(s,Joint.ElbowL,Joint.ElbowR),new(elbow,lower));
        return Put(Side(s,Joint.WristL,Joint.WristR),new(wrist,palm));
    }

    // The terminal phalanx approaches the button almost normally. Bound
    // the angle by the remaining two segment lengths so contact is smooth
    // across the whole stroke, not just at the destination.
    private static Vector3 PadJoint(Vector3 origin,Vector3 end,Vector3 pole,Vector3 normal,Vector3 size)
    {
        var ray=end-origin;
        float d=ray.Length();
        normal=Vector3.Normalize(normal);
        if(d<.0001f) return end-normal*size.Z;
        var axis=ray/d;
        float Cosine(float length)=>Math.Clamp((d*d+size.Z*size.Z-length*length)/(2*d*size.Z),-1,1);
        float c=Vector3.Dot(axis,normal);
        float clamped=Math.Clamp(c,Cosine(size.X+size.Y-.00005f),Cosine(MathF.Abs(size.X-size.Y)+.00005f));
        var side=normal-axis*c;
        if(side.LengthSquared()<1e-7f) side=pole-axis*Vector3.Dot(pole,axis);
        if(side.LengthSquared()<1e-7f) return end-normal*size.Z;
        var toward=clamped*axis+MathF.Sqrt(MathF.Max(0,1-clamped*clamped))*Vector3.Normalize(side);
        return end-size.Z*toward;
    }

    private void Fingers(int s,Link wrist,float hold,float remote)
    {
        for(int finger=0;finger<5;finger++)
        {
            bool isThumb=finger==0;
            var lengths=Lengths(finger);
            int first=(int)Digit(s,finger);
            var origin=wrist.Point(DigitRoot(s,finger));
            // Separate arcs for each digit around the folded tape. The smaller
            // fingers need a shallower curl to clear the near side of the grip.
            float firstCurve=finger switch { 1=>34, 2=>45, 3=>39, _=>27 };
            float nextCurve=finger switch { 1=>110, 2=>127, 3=>117, _=>91 };
            float lastCurve=finger switch { 1=>183, 2=>178, 3=>161, _=>113 };
            float angle=9+finger*3;
            Quaternion Curl(float open,float closed,float device)
            {
                float arc=open+(closed-open)*hold+(device-closed)*remote;
                if(pressure>0)
                {
                    float flat=finger switch { 2=>3, 3=>5, 4=>10, _=>4 };
                    arc+=(flat-arc)*PushWeight*(1-remote);
                }
                return wrist.Q*Turn(roll:-s*arc);
            }
            // The smaller fingers curl first on the relaxed glove.
            float flex=rest*(.16f+.032f*finger+s*.075f*loading);
            var start=Curl(angle+15*flex,firstCurve,41);
            var mid=Curl(angle+16+72*flex,nextCurve,94);
            var tip=Curl(angle+25+113*flex,lastCurve,123);
            if(isThumb)
            {
                // Oppose the index rather than folding the thumb into the palm.
                Quaternion Oppose(float angle,float x,float y,float z)=>
                    Quaternion.Slerp(wrist.Q*Turn(-18,0,-s*angle),
                        Aim(Vector3.Transform(new Vector3(s*x,y,z),wrist.Q),wrist.Q),hold);
                start=Oppose(24,-.93f,-.28f,.16f);
                mid=Oppose(41,-.27f,-.86f,.34f);
                tip=Oppose(50,.16f,-.90f,-.4f);
                if(pressure>0)
                {
                    // Lay the thumb beside the index on the panel.
                    float t=PushWeight*(1-remote);
                    start=Quaternion.Slerp(start,wrist.Q*Turn(-60),t);
                    mid=Quaternion.Slerp(mid,wrist.Q*Turn(-44,roll:5*s),t);
                    tip=Quaternion.Slerp(tip,wrist.Q*Turn(-17,roll:8*s),t);
                }
            }
            if(s<0 && isThumb && LampHand>0) ClickLamp(origin,lengths,wrist,ref start,ref mid,ref tip);
            if(held.Part==V1.GripPart.RoofEdge) EdgeFingers(s,finger,wrist.Q,ref start,ref mid,ref tip);
            Vector3 next=origin+Vector3.Transform(-Vector3.UnitY*lengths.X,start);
            Vector3 last=next+Vector3.Transform(-Vector3.UnitY*lengths.Y,mid);
            Vector3 end=last+Vector3.Transform(-Vector3.UnitY*lengths.Z,tip);
            if(remote>0 && finger<2)
            {
                // Keep the pad targets on the prop during draw, stow and arm
                // extension limits. Convert the target into actual casing space.
                var panel=new Link(V(device.World),device.Rotation);
                var local=panel.Local(V(isThumb?thumb:index))-DeviceGrip;
                var goal=Bone(Joint.Grip).Point(local);
                float l=lengths.Y+lengths.Z;
                end=Limit(origin,goal,lengths.X+l-.0001f);
                var pole=Vector3.Transform(new Vector3(isThumb?.14f:.07f,isThumb?.75f:-1,
                    isThumb?1:.17f),wrist.Q);
                var approach=Vector3.Transform(isThumb?new Vector3(-.35f,-.18f,.92f):
                    new Vector3(-.29f,-.11f,-.95f),Bone(Joint.Grip).Q);
                last=PadJoint(origin,end,pole,approach,lengths);
                next=Bend(origin,last,pole,lengths.X,lengths.Y);
                float contact=Smooth(remote);
                start=Quaternion.Slerp(start,Aim(next-origin,wrist.Q),contact);
                mid=Quaternion.Slerp(mid,Aim(last-next,wrist.Q),contact);
                tip=Quaternion.Slerp(tip,Aim(end-last,wrist.Q),contact);
                next=origin+Vector3.Transform(-Vector3.UnitY*lengths.X,start);
                last=next+Vector3.Transform(-Vector3.UnitY*lengths.Y,mid);
                end=last+Vector3.Transform(-Vector3.UnitY*lengths.Z,tip);
            }
            bones[first]=new(origin,start);
            bones[first+1]=new(next,mid);
            bones[first+2]=new(last,tip);
            if(s>0 && finger==0) RightThumbPad=new(Game(end),tip);
            if(s<0 && finger==0) LeftThumbPad=new(Game(end),tip);
            if(s>0 && finger==1) RightIndexPad=new(Game(end),tip);
        }
    }
}
