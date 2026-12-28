using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Coarse pose samples remain available to the deterministic course and old
// replay readers. The Unity renderer uses the full skin and bone transforms.
public enum Shape { Block, Round }
public readonly record struct Piece(Shape Shape,Vector3 Center,Quaternion Rotation,Vector3 Size,
    uint Rgb,bool ObstructsEye=false);

public sealed partial class HumanRig
{
    private static readonly uint[] Jackets={0xA94628,0x256967,0xB57C2D,0x315670,0x547446,0x8A4543};
    private readonly Link[] bones=new Link[Count];
    private readonly Piece[] pieces=new Piece[40];
    private int sampleCount;
    private float clock,phase,gait,lift,carried,reaching,entry,exit,turn,landing,brace;
    private float groundL,groundR,climb,leftRise,rightRise;
    private float lastYaw,stepTurn,pivotPhase,stanceTime,stanceFrom;
    private LowSteps shuffle;
    private bool started;
    private Vector3 move=Vector3.UnitZ;
    private Vec? target,carryDisplay,lip;
    private float mantle,height,heading;
    private RigContact device;
    private Vec thumb,index;
    private float raised,carryPitch,localPitch,eyeWeight;
    private Vector3 localCarry;

    public HumanRig(int player)
    {
        Player=player;
        Jacket=Jackets[(uint)player%Jackets.Length];
        for(int j=0;j<Count;j++) bones[j]=new(Bind[j],Quaternion.Identity);
    }

    public int Player { get; }
    public uint Jacket { get; }
    public bool Seated { get; private set; }
    public bool Carrying { get; private set; }
    public bool Airborne { get; private set; }
    public bool Crouched { get; private set; }
    public float Crouch { get; private set; }
    public ReadOnlySpan<Piece> Pieces=>pieces.AsSpan(0,sampleCount);
    internal ReadOnlySpan<Link> Joints=>bones;
    public Vec Hand=>Grip.World;
    public RigContact Grip { get; private set; }
    public RigContact CarryDisplay=>Bone(Joint.Grip).Contact;
    public RigContact Pelvis=>Bone(Joint.Pelvis).Contact;
    public RigContact LeftWrist=>Bone(Joint.WristL).Contact;
    public RigContact RightWrist=>Bone(Joint.WristR).Contact;
    public RigContact RightThumbPad { get; private set; }
    public RigContact RightIndexPad { get; private set; }
    public RigContact LeftBoot { get; private set; }
    public RigContact RightBoot { get; private set; }

    // Only presentation uses this camera-dependent override. Hook reach and
    // network samples always use Grip in world space.
    public void SetCarryDisplay(Vec? world,float pitch=0)
    {
        carryDisplay=world is Vec p && FootMath.Valid(p)?p:null;
        carryPitch=carryDisplay.HasValue && float.IsFinite(pitch)?Math.Clamp(pitch,-82,85):0;
    }

    // A remote frame is centered on its casing, with +Y up and +Z away from
    // the viewer. Targets are the moving surfaces of the physical buttons.
    public void SetEquipment(float raised,RigContact remote,Vec thumbPad,Vec indexPad)
    {
        float length=remote.Rotation.LengthSquared();
        this.raised=float.IsFinite(raised) && FootMath.Valid(remote.World) && FootMath.Valid(thumbPad) &&
            FootMath.Valid(indexPad) && length is >.90f and <1.10f ? Math.Clamp(raised,0,1) : 0;
        if (this.raised<=0) return;
        device=new(remote.World,Quaternion.Normalize(remote.Rotation));
        thumb=thumbPad;
        index=indexPad;
    }

    // Heights are offsets from the approved feet. The visual feet may follow
    // an uneven bank but can never move the player or affect a floor test.
    public void SetFooting(float leftRise,float rightRise,float climb,float mantle=0,float height=0,
        float heading=0,Vec? lip=null)
    {
        static float Height(float h)=>float.IsFinite(h)?Math.Clamp(h,-.22f,.30f):0;
        this.leftRise=Height(leftRise);
        this.rightRise=Height(rightRise);
        this.climb=float.IsFinite(climb)?Math.Clamp(climb,0,1):0;
        this.lip=lip is Vec ledge && FootMath.Valid(ledge)?lip:null;
        this.mantle=this.lip.HasValue && float.IsFinite(mantle+height+heading)?Math.Clamp(mantle,0,1):0;
        this.height=this.mantle>0?Math.Clamp(height,0,1.2f):0;
        this.heading=this.mantle>0?heading:0;
    }

    public void Reach() { reaching=.40f; target=null; }
    public void Reach(Vec anchor) { Reach(); if(FootMath.Valid(anchor)) target=anchor; }
    public void Walk(Pose pose,float dt)=>Walk(pose,dt,default,false);

    internal void Walk(Pose pose,float elapsed,Vec travel,bool airborne)
    {
        if(Falling) return;
        renderedFeet=V(pose.Position);
        float dt=FootMath.Delta(elapsed);
        bool grounded=started && !Seated && !Airborne;
        bool fresh=!started || Seated;
        float before=Crouch;
        EnterWater(pose,airborne,dt);
        // The accepted pose owns the stance. A new or returning actor
        // starts at the received height, including a stationary late join.
        if(!started || Seated || Water==WaterMotion.Swimming) stanceTime=.22f;
        else if(Crouched!=pose.Crouched) { stanceFrom=Crouch; stanceTime=0; }
        Crouched=pose.Crouched && Water!=WaterMotion.Swimming;
        stanceTime=MathF.Min(.22f,stanceTime+dt);
        Crouch=stanceFrom+((Crouched?1:0)-stanceFrom)*Smooth(stanceTime/.22f);
        if(Seated) { exit=1; turn=gait=0; }
        if(Airborne && !airborne) landing=1;
        Seated=false;
        Airborne=airborne;
        Carrying=pose.Carrying;
        clock+=dt;
        reaching=MathF.Max(0,reaching-dt);
        exit=MathF.Max(0,exit-dt*3.3f);
        landing=MathF.Max(0,landing-dt*5);
        float angle=started ? MathF.IEEERemainder(pose.Yaw-lastYaw,360):0;
        turn=Ease(turn,dt>0?Math.Clamp(angle/(dt*215),-1,1):0,13,dt);
        lastYaw=pose.Yaw;
        started=true;
        var facing=Turn(yaw:pose.Yaw);
        var root=new Link(V(pose.Position),facing);
        var strideRoot=DeckRoot(pose,root,dt);
        BedStance(pose,fresh,before,dt);
        Hold(pose,root,fresh,dt);
        var distance=new Vector3(travel.X,0,travel.Z);
        if(distance.LengthSquared()>1e-9f)
            move=Vector3.Transform(Vector3.Normalize(distance),Quaternion.Conjugate(facing));
        float speed=Water==WaterMotion.Swimming?0:Math.Clamp(pose.SpeedMps,0,5.4f);
        float run=Smooth((speed-2.15f)/3.25f);
        bool pivoting=!airborne && mantle==0 && speed<.15f && dt>0 && Water!=WaterMotion.Swimming;
        stepTurn=Ease(stepTurn,pivoting?Math.Clamp(angle/(dt*52),-1,1):0,18,dt);
        if(pivoting) pivotPhase=(pivotPhase+MathF.Abs(angle)/84)%1;
        float side=move.X*move.X;
        float span=(1.24f+run*.89f)*(1-side*.15f)*(Crouched?1-Crouch*(.34f+side*.16f):1);
        if(!Crouched && shuffle.Active && speed>.04f)
            shuffle.BeginRise(strideRoot.Q,strideRoot.P,move,speed*dt,span,run,ref phase);
        if(!airborne && mantle==0) phase=(phase+speed*dt/span)%1;
        gait=Ease(gait,airborne || mantle>0?0:MathF.Min(1,speed/.75f),23,dt);
        lift=Ease(lift,airborne?1:0,26,dt);
        carried=Ease(carried,Carrying?1:0,19,dt);
        groundL=Ease(groundL,airborne?0:leftRise,23,dt);
        groundR=Ease(groundR,airborne?0:rightRise,23,dt);
        brace=Ease(brace,airborne || mantle>0?0:climb,11,dt);
        // B changes the viewer, not the equipment or the player's reach.
        // Keep the prior eye contact in body space while the hand returns
        // to the regular pose, including when walking or turning.
        if(carryDisplay is Vec display)
        {
            localCarry=root.Local(V(display));
            localPitch=carryPitch;
        }
        eyeWeight=Carrying?Math.Clamp(eyeWeight+(carryDisplay.HasValue?dt:-dt)/.12f,0,1):0;
        float step=MountWeight;
        var body=step>0?new Link(root.P,Quaternion.Slerp(facing,Turn(yaw:heading),step)):root;
        var left=Foot(-1,phase,run,span);
        var right=Foot(1,(phase+.5f)%1,run,span);
        bool planting=Crouched || (OnDeck && speed<=.04f);
        if((planting || shuffle.Active) && !airborne && step==0)
            shuffle.Step(strideRoot,move,speed,dt,planting,groundL,groundR,grounded && !OnDeck,
                Bone(Joint.AnkleL),Bone(Joint.AnkleR),ref left,ref right);
        else shuffle=default;
        if(OnDeck)
        {
            left=DeckFoot(left,groundL);
            right=DeckFoot(right,groundR);
        }
        if(step>0)
        {
            left=MountFoot(-1,body,left);
            right=MountFoot(1,body,right);
        }
        float focus=Curves.Reach(reaching);
        float bend=target.HasValue?Math.Clamp((root.P.Y+1.2f-target.Value.Y)*17,-8,18):0;
        float tilt=move.Z*gait*(5+9*run)+14*brace+7*exit+5*landing+focus*(5+bend)+
            step*(29-16*Smooth((mantle-.25f)/.45f));
        tilt+=Crouch*(31-.72f*tilt);
        float period=phase*MathF.Tau;
        float sway=.0125f*MathF.Sin(period)*gait;
        float roll=-MathF.Sin(period)*3*gait+turn*3-move.X*5*gait;
        float cycle=Curves.Heave((phase*2)%1);
        float bob=(cycle*(.016f+run*.016f)-.012f)*gait-.029f*lift-.049f*landing-.045f*exit-.034f*brace;
        float hipY=.925f-.450f*Crouch+MathF.Min(MathF.Min(groundL,groundR),0)*.55f+bob*(1-.58f*Crouch)-
            step*(.132f+.091f*height);
        float forward=step*.142f-.145f*Crouch;
        float HeightCap(Link foot,int s)
        {
            float dx=sway+s*.099f-foot.P.X, dz=foot.P.Z-forward;
            float reach=.834f+.018f*run;
            return foot.P.Y+.004f+MathF.Sqrt(MathF.Max(.46f-.28f*step,reach*reach-dx*dx-dz*dz));
        }
        Balance(ref hipY,ref tilt,ref roll);
        hipY=MathF.Min(hipY,MathF.Min(HeightCap(left,-1),HeightCap(right,1)));
        var pelvis=Put(Joint.Pelvis,body.At(sway,hipY,forward));
        float twist=(7+run*4)*MathF.Cos(period)*gait*move.Z-8*focus+step*7;
        SwimPosture(root,ref pelvis,ref tilt,ref roll,ref twist);
        LowerToBed(root,ref pelvis,ref tilt,ref roll,ref twist);
        HoldPosture(ref pelvis,ref tilt,ref roll,ref twist);
        var chest=StandingSpine(pose,ref pelvis,tilt,roll,twist,dt);
        Leg(-1,pelvis,World(body,left));
        Leg(1,pelvis,World(body,right));
        Arm(-1,root,chest,run,period,false);
        Arm(1,root,chest,run,period,false);
        if(riseFrom!=null) Rise(dt);
        Diagnostics();
    }

    public void Sit(SeatPose seat,float elapsed)
    {
        riseFrom=null;
        float dt=FootMath.Delta(elapsed);
        if(!Seated && started) entry=1;
        clock+=dt;
        entry=MathF.Max(0,entry-dt*3.2f);
        turn=brace=gait=carried=lift=reaching=raised=0;
        rest=restTime=0;
        stanceTime=stanceFrom=Crouch=0;
        eyeWeight=0;
        Crouched=false;
        shuffle=default;
        ResetWater();
        ClearHold();
        pendingDeck=default;
        onFloor=false;
        sitting=seatStart=0;
        deck=default;
        balance=0;
        groundL=groundR=climb=leftRise=rightRise=0;
        stepTurn=pivotPhase=mantle=height=heading=0;
        target=carryDisplay=lip=null;
        Carrying=Airborne=false;
        Seated=started=true;
        var e=seat.EulerDegrees;
        lastYaw=e.Y;
        var pelvis=Put(Joint.Pelvis,new(V(seat.World),Turn(e.X,e.Y,e.Z)));
        bool driver=seat.Seat==0;
        float side=driver?-1:1;
        var chest=Spine(pelvis,-5+10*entry,side*6*entry,side*23*entry,0,0);
        for(int s=-1;s<=1;s+=2)
        {
            Leg(s,pelvis,pelvis.At(s*.124f,-.434f,driver?.502f:.432f,-8,s*5));
            Arm(s,pelvis,chest,0,0,driver);
        }
        Diagnostics();
    }

    private Link Bone(Joint j)=>bones[(int)j];
    private Link Put(Joint j,Link p)=>bones[(int)j]=p;
    private static Link World(Link p,Link q)=>new(p.Point(q.P),p.Q*q.Q);
    private static float Ease(float value,float to,float speed,float dt)
    {
        float next=to+(value-to)*MathF.Exp(-speed*dt);
        return MathF.Abs(next-to)<.0001f?to:next;
    }
    private static float Smooth(float a)
    {
        a=Math.Clamp(a,0,1);
        return a*a*(3-2*a);
    }
}
