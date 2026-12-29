using System;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    internal bool Falling { get; private set; }
    internal float RecoveryWeight => riseFrom == null ? 0 : 1-Smooth(riseTime);

    // The temporary camera sweeps through the rider on launch and get-up.
    // Clear the cap (22 cm posed radius) and coat by the same 18 cm sphere
    // used to sweep the follow camera, even when a wall shortens the orbit.
    internal bool CrossesLens(Vec lens)
    {
        var eye=V(lens);
        const float radius=.22f+.18f;
        return Vector3.DistanceSquared(eye,Bone(Joint.Head).P)<radius*radius ||
            Vector3.DistanceSquared(eye,Bone(Joint.Chest).P)<radius*radius ||
            Vector3.DistanceSquared(eye,Bone(Joint.Pelvis).P)<radius*radius;
    }
    private Link[] riseFrom;
    private Vector3 renderedFeet, riseFeet;
    private float riseTime, riseDuration;
    private BootRoll leftRoll,rightRoll;

    // A 95 mm ankle sphere can leave the 187 mm toe buried on a prone
    // landing. Roll the boot on the actual support, leaving every joint
    // centre, velocity and sweep untouched. A correction advances no time.
    private struct BootRoll
    {
        private Vector3 anchor,normal;
        private Quaternion turn;

        internal Link Place(Link boot,int side,Vector3 hit,float seconds)
        {
            if (turn==default) turn=Quaternion.Identity;
            if (seconds>0)
            {
                // The solver can rest just clear of the sweep for several
                // ticks. Retain a hit only within its footprint and sole lip.
                if (hit!=default) { anchor=boot.P; normal=hit; }
                else if (Vector3.DistanceSquared(boot.P,anchor)>.095f*.095f ||
                    MathF.Abs(Vector3.Dot(boot.P-anchor,normal))>.012f) normal=default;
                var into=Vector3.Transform(-normal,Quaternion.Conjugate(boot.Q));
                var target=Quaternion.Identity;
                if (into.Z>0)
                {
                    // Turn from the flat sole to the outside edge as the shin
                    // lies down. Point along the shin if already rolled onto
                    // that side. A ten-degree toe rake rests on the welt.
                    float roll=Smooth((into.Y+.75f)/.75f);
                    float extend=roll*Smooth((side*into.X-.17f)/.48f);
                    var edge=Vector3.Normalize(new Vector3(side*(extend-roll),roll-1+extend,.18f*roll));
                    var axis=Vector3.Cross(edge,into);
                    target=Quaternion.Normalize(new(axis,MathF.Max(axis.Length(),1+Vector3.Dot(edge,into))));
                    target=Quaternion.Slerp(Quaternion.Identity,target,Smooth((into.Z-.24f*roll)/.35f));
                }
                // Ease into contact and limit a quarter-turn to at least 98 ms.
                float angle=MathF.Acos(MathF.Min(1,MathF.Abs(Quaternion.Dot(turn,target))));
                float blend=MathF.Min(1-MathF.Exp(-42*seconds),8*seconds/MathF.Max(.0001f,angle));
                turn=Quaternion.Slerp(turn,target,blend);
            }
            return boot with { Q=boot.Q*turn };
        }
    }

    internal void BeginFall(FallStart start)
    {
        if (!started) Walk(new(start.Player,start.Feet,start.Yaw,0,false),0);
        var delta = V(start.Feet)-renderedFeet;
        for (int j = 0; j < bones.Length; ++j)
            bones[j] = bones[j] with { P = bones[j].P+delta };
        ClearHold();
        ResetWater();
        pendingDeck = default;
        deck = default;
        onFloor = false;
        sitting = seatStart = balance = pressure = raised = carried = eyeWeight = 0;
        climb = mantle = lift = landing = lampDraw = reaching = stepTurn = turn = gait = 0;
        target = carryDisplay = lip = null;
        shuffle = default;
        Crouched = Carrying = false;
        Crouch = 0;
        riseFrom = null;
        leftRoll=rightRoll=default;
        Falling = Airborne = true;
        RefreshContacts();
    }

    internal void FallPose(Link[] initial, Vector3[] p, Vector3 origin, Quaternion delta,
        Vector3 leftNormal, Vector3 rightNormal, float seconds)
    {
        var pelvis = Put(Joint.Pelvis,new(origin+p[0],delta*initial[(int)Joint.Pelvis].Q));
        var spine = initial[(int)Joint.Spine];
        Put(Joint.Spine,new(pelvis.P+Vector3.Transform(spine.P-initial[0].P,delta),delta*spine.Q));
        var chest = Put(Joint.Chest,new(origin+p[1],delta*initial[(int)Joint.Chest].Q));
        var gaze = Aim(p[1]-p[2],chest.Q);
        Put(Joint.Neck,new(Vector3.Lerp(chest.P,origin+p[2],.605f),gaze));
        var head = Put(Joint.Head,new(origin+p[2],gaze));
        var baseHead = initial[(int)Joint.Head];
        var face = gaze*Quaternion.Conjugate(baseHead.Q);
        for (int i = (int)Joint.BrowL; i <= (int)Joint.Jaw; ++i)
            bones[i] = new(head.P+Vector3.Transform(initial[i].P-baseHead.P,face),face*initial[i].Q);
        for (int s = -1; s <= 1; s += 2)
        {
            int a = s < 0 ? 3 : 9;
            var upper = Aim(p[a+1]-p[a],chest.Q);
            var lower = Aim(p[a+2]-p[a+1],chest.Q);
            Put(BodyMass.Nodes[a],new(origin+p[a],upper));
            Put(BodyMass.Nodes[a+1],new(origin+p[a+1],lower));
            var hand = Put(BodyMass.Nodes[a+2],new(origin+p[a+2],lower*Turn(-12,0,s*7)));
            Fingers(s,hand,.25f,0);
            int h = a+3;
            var thigh = Aim(p[h+1]-p[h],pelvis.Q);
            var shin = Aim(p[h+2]-p[h+1],pelvis.Q);
            Put(BodyMass.Nodes[h],new(origin+p[h],thigh));
            Put(BodyMass.Nodes[h+1],new(origin+p[h+1],shin));
            ref var roll=ref (s<0 ? ref leftRoll : ref rightRoll);
            var boot=new Link(origin+p[h+2],shin*Turn(9,s*7));
            Put(BodyMass.Nodes[h+2],roll.Place(boot,s,s<0 ? leftNormal : rightNormal,seconds));
        }
        Put(Joint.Grip,Bone(Joint.WristR).At(-.036f,-.069f,0));
        RefreshContacts();
        Diagnostics();
    }

    internal void FinishFall(FallRecovery? recovery)
    {
        Falling = Airborne = false;
        started = false;
        riseFrom = null;
        if (recovery is not { } end) return;
        riseFrom = Joints.ToArray();
        riseFeet = V(end.Feet);
        lastYaw = end.Yaw;
        riseTime = 0;
        riseDuration = end.Swimming ? .25f : .62f;
    }

    // Move the shoulders first, roll upright around the pelvis, then
    // transfer weight to the boots. Use the approved standing/crouched
    // target each frame so there is no snap at a moving deck or a low roof.
    private void Rise(float dt)
    {
        riseTime += dt/riseDuration;
        if (riseTime >= 1 || OnLedge || GripWeight > 0 || BedWeight > 0)
        {
            riseFrom = null;
            return;
        }
        var source = riseFrom[(int)Joint.Pelvis];
        var target = Bone(Joint.Pelvis);
        var move = renderedFeet-riseFeet;
        float rotate = Smooth(riseTime/.78f), lift = Smooth((riseTime-.115f)/.885f);
        var hips = new Link(Vector3.Lerp(source.P+move,target.P,lift),Quaternion.Slerp(source.Q,target.Q,rotate));
        var turn = hips.Q*Quaternion.Conjugate(source.Q);
        var finish = hips.Q*Quaternion.Conjugate(target.Q);
        var leftBoot = Bone(Joint.AnkleL);
        var rightBoot = Bone(Joint.AnkleR);
        float blend = Smooth(riseTime);
        for (int i = 0; i < bones.Length; ++i)
        {
            var a = riseFrom[i];
            var b = bones[i];
            var local = Vector3.Lerp(source.Local(a.P),target.Local(b.P),blend);
            var position = hips.Point(local);
            var direction = Quaternion.Slerp(turn*a.Q,finish*b.Q,blend);
            bones[i] = new(position,direction);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            RiseLimb(s,false,hips,target.Q,default);
            RiseLimb(s,true,hips,target.Q,s < 0 ? leftBoot : rightBoot);
        }
        RefreshContacts();
    }

    private void RiseLimb(int s,bool leg,Link hips,Quaternion heading,Link shoe)
    {
        var first = leg ? Side(s,Joint.ThighL,Joint.ThighR) : Side(s,Joint.ShoulderL,Joint.ShoulderR);
        var joint = Bone(first);
        var old = Bone(first+2);
        var end = old.P;
        var bend = Bone(first+1).P-joint.P;
        float a = leg ? .424f : .302f, b = leg ? .401f : .288f;
        bool land = Water != WaterMotion.Swimming;
        if (land)
        {
            // Plant the hands briefly in front and pass through a kneel.
            // Preserve the radius of both limbs during the turn.
            float brace = Smooth(riseTime/.25f)*(1-Smooth((riseTime-.38f)/.45f));
            if (!leg && !(s > 0 && (Carrying || raised > 0)))
            {
                var point = renderedFeet+Vector3.Transform(new Vector3(.293f*s,.094f,.383f),heading);
                end = Vector3.Lerp(end,point,brace);
                bend = Vector3.Lerp(bend,Vector3.Transform(new Vector3(s*.17f,.04f,-.27f),heading),brace);
            }
            if (leg)
            {
                var start = riseFrom[(int)first+2];
                float plant = Smooth((riseTime-.06f-(s>0 ? .115f : 0))/.55f);
                float drag = MathF.Sin(plant*MathF.PI);
                end = Vector3.Lerp(start.P+(renderedFeet-riseFeet),shoe.P,plant);
                end += Vector3.Transform(new Vector3(s*.104f,.072f,s<0 ? .102f : 0),heading)*drag;
                old = old with { Q=Quaternion.Slerp(start.Q,shoe.Q,plant) };
                var guide = Vector3.Transform(new Vector3(s*.28f,.06f,.39f),heading);
                bend = Vector3.Lerp(bend,guide,Smooth(riseTime/.24f)*(1-Smooth((riseTime-.65f)/.35f)));
            }
        }
        if (Vector3.DistanceSquared(end,joint.P) < .04f*.04f)
            end = joint.P+Vector3.Transform(new Vector3(s*.04f,0,.04f),heading);
        end = Limit(joint.P,end,a+b-.0001f);
        var middle = Bend(joint.P,end,bend,a,b);
        if (land && middle.Y < renderedFeet.Y+.078f)
        {
            // Rotate about the root-to-end axis until the joint clears
            // the surface. A vertical pole alone can flip a bent knee.
            var axis = Vector3.Normalize(end-joint.P);
            var radial = middle-joint.P;
            var centre = joint.P+axis*Vector3.Dot(radial,axis);
            var up = Vector3.UnitY-axis*axis.Y;
            if (up.LengthSquared() > .00001f)
            {
                var n = Vector3.Normalize(up);
                var across = Vector3.Cross(n,axis);
                float r = Vector3.Distance(middle,centre);
                float y = MathF.Min(r,(renderedFeet.Y+.078f-centre.Y)/n.Y);
                var sign = MathF.CopySign(1,Vector3.Dot(across,radial));
                middle = centre+n*y+across*(sign*MathF.Sqrt(MathF.Max(0,r*r-y*y)));
            }
        }
        var high = Aim(middle-joint.P,hips.Q);
        var low = Aim(end-middle,hips.Q);
        Put(first,new(joint.P,high));
        Put(first+1,new(middle,low));
        Put(first+2,old with { P=end });
        if (leg) return;
        int digit = (int)Digit(s,0);
        for (int j = digit; j < digit+15; ++j)
            bones[j] = bones[j] with { P=bones[j].P+(end-old.P) };
        if (s > 0) Put(Joint.Grip,Bone(Joint.Grip) with { P=Bone(Joint.Grip).P+(end-old.P) });
    }

    private void RefreshContacts()
    {
        LeftBoot = Bone(Joint.AnkleL).At(0,-.10f,.045f).Contact;
        RightBoot = Bone(Joint.AnkleR).At(0,-.10f,.045f).Contact;
        Grip = Bone(Joint.Grip).Contact;
        RightThumbPad = Bone(Joint.ThumbR3).At(0,-Lengths(0).Z,0).Contact;
        RightIndexPad = Bone(Joint.IndexR3).At(0,-Lengths(1).Z,0).Contact;
        LeftThumbPad = Bone(Joint.ThumbL3).At(0,-Lengths(0).Z,0).Contact;
    }
}
