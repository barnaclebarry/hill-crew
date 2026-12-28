using System;
using System.Numerics;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    // In a low shuffle the supporting sole must stay in world space. A
    // normal walk cycle scaled down would skid on a quick stop or turn.
    // The local ground probe continues to control each sole's elevation.
    private struct LowSteps
    {
        private Link left,right,lift,landing;
        private Vector3 lastRoot;
        private int moving,last;
        private float elapsed,duration,clearance,startLift,liftY,returnL,returnR;
        private bool rising;
        internal bool Active { get; private set; }

        private static Link Rest(Link root,int side,float width) =>
            root.At(side*width,0,0,yaw:side*3.2f);

        private static float Error(Link footprint,Link aim)
        {
            var delta=footprint.P-aim.P;
            // A turned boot needs a step even if its centre has not moved.
            float yaw=1-MathF.Abs(Quaternion.Dot(footprint.Q,aim.Q));
            return delta.X*delta.X+delta.Z*delta.Z+yaw*.14f;
        }

        private static Link Contact(Link root,Link foot,float rise)
        {
            var local=root.Local(foot.P);
            return new(new(local.X,.10f+rise,local.Z),Quaternion.Conjugate(root.Q)*foot.Q);
        }

        internal void BeginRise(Quaternion facing,Vector3 origin,Vector3 direction,float travel,
            float span,float run,ref float phase)
        {
            if(rising) return;
            rising=true;
            // The foot already in the air takes the first standing step.
            bool liftLeft=(moving==0?-last:moving)<0;
            float side=direction.X*direction.X;
            float contact=(.5f-.208f*run)*(1-.35f*side);
            var support=Vector3.Transform((liftLeft?right:left).P-origin,Quaternion.Conjugate(facing));
            support.X-=(liftLeft?1:-1)*(.100f+.159f*side);
            float progress=contact*.5f-(Vector3.Dot(support,direction)+travel)/span;
            phase=(liftLeft?.5f:0)+Math.Clamp(progress,0,contact*.74f);
        }

        private static Link Return(Link contact,Link ordinary,float rise,float dt,ref float progress)
        {
            if(progress==0 && ordinary.P.Y<=.1001f+rise) return contact;
            progress=MathF.Min(1,progress+dt/.15f);
            float t=Smooth(progress);
            return new(Vector3.Lerp(contact.P,ordinary.P,t)+Vector3.UnitY*(.096f*t*(1-t)),
                Quaternion.Slerp(contact.Q,ordinary.Q,t));
        }

        internal void Step(Link root,Vector3 direction,float speed,float dt,bool lowering,
            float groundL,float groundR,bool grounded,Link previousL,Link previousR,ref Link first,ref Link second)
        {
            // A warp must not stretch an anchored leg after a correction.
            if(Active && Vector3.DistanceSquared(lastRoot,root.P)>1)
            {
                this=default;
                if(!lowering) return;
            }
            bool walking=speed>.04f;
            if(rising && !lowering && walking)
            {
                lastRoot=root.P;
                // Keep each anchor until its own swing, even if the body
                // has finished standing up before the second foot lifts.
                first=Return(Contact(root,left,groundL+(moving<0?liftY:0)),first,groundL,dt,ref returnL);
                second=Return(Contact(root,right,groundR+(moving>0?liftY:0)),second,groundR,dt,ref returnR);
                float overlap=.18f-(second.P.X-first.P.X);
                if(overlap>0)
                {
                    float a=MathF.Max(0,first.P.Y-groundL-.10f),b=MathF.Max(0,second.P.Y-groundR-.10f);
                    float share=a+b>0?a/(a+b):.5f;
                    first=first with { P=first.P-Vector3.UnitX*(share*overlap) };
                    second=second with { P=second.P+Vector3.UnitX*((1-share)*overlap) };
                }
                if(returnL>=1 && returnR>=1) this=default;
                return;
            }
            if(!Active || rising)
            {
                this=default;
                Active=true;
                bool keep=grounded && Vector3.DistanceSquared(previousL.P,root.P)<1 &&
                    Vector3.DistanceSquared(previousR.P,root.P)<1;
                left=keep?previousL:Rest(root,-1,.10f);
                right=keep?previousR:Rest(root,1,.10f);
                float lY=left.P.Y-root.P.Y-.10f-groundL,rY=right.P.Y-root.P.Y-.10f-groundR;
                if(MathF.Max(lY,rY)>.001f)
                {
                    last=lY>rY?1:-1;
                    startLift=MathF.Max(lY,rY);
                }
            }
            lastRoot=root.P;
            float side=MathF.Abs(direction.X);
            float width=walking?.110f+.089f*side:.10f;
            var l=Rest(root,-1,width);
            var r=Rest(root,1,width);
            if(moving==0)
            {
                float dl=Error(left,l),dr=Error(right,r);
                if(walking || startLift>0 || MathF.Max(dl,dr)>.0001f)
                {
                    moving=(walking || startLift>0) && last!=0 ? -last :
                        walking && side>.35f ? Math.Sign(direction.X) : dl>dr ? -1:1;
                    lift=moving<0?left:right;
                    duration=walking?.249f-.085f*side:lowering?.15f:.092f;
                    clearance=walking?.058f:.032f;
                    elapsed=0;
                }
                else if(!lowering) { this=default; return; }
                else last=0;
            }
            liftY=0;
            if(moving!=0)
            {
                elapsed=MathF.Min(duration,elapsed+dt);
                float t=elapsed/duration;
                var goal=moving<0?l:r;
                // Land half a step ahead. While the other foot swings, the
                // hips travel across this fixed point to the opposite side.
                var lead=Vector3.Transform(direction,root.Q)*
                    (MathF.Min(speed,1.25f)*duration*(1.5f-t));
                // A reversal or stop must not teleport the leading foot.
                // Adjust the landing at walking speed, then finish this step.
                var next=goal with {P=goal.P+lead};
                if(elapsed<=dt) landing=next;
                else landing=new(Limit(landing.P,next.P,dt*1.6f),
                    Quaternion.Slerp(landing.Q,next.Q,MathF.Min(1,14*dt)));
                // On a sudden sidestep the standing boot may already be
                // under the hip. Leave room for two 156 mm boot uppers.
                var across=Vector3.Transform(Vector3.UnitX*moving,root.Q);
                float span=Vector3.Dot(across,landing.P-(moving<0?right:left).P);
                if(span<.18f) landing=landing with { P=landing.P+across*(.18f-span) };
                var planted=new Link(Vector3.Lerp(lift.P,landing.P,Smooth(t)),
                    Quaternion.Slerp(lift.Q,landing.Q,Smooth(t)));
                if(moving<0) left=planted; else right=planted;
                liftY=MathF.Max(startLift*(1-Smooth(t)),16*t*t*(1-t)*(1-t)*clearance);
                if(t>=1) { last=moving; moving=0; startLift=0; }
            }
            first=Contact(root,left,groundL+(moving<0?liftY:0));
            second=Contact(root,right,groundR+(moving>0?liftY:0));
        }
    }
}
