using System;
using HillCrew.V1;

namespace HillCrew.Foot;

// Shared by the motor and the private field driver. A ray over a lip is
// insufficient. Check the approach, both feet, overhead space and the route
// of the entire capsule before committing to the lift.
public static class Ledge
{
    public const float OneHandRise=.74f;
    public const float MaxRise=1.10f;
    internal const float Padding=.065f;

    public static bool TryLanding(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing) =>
        TryLanding(world,from,direction,carrying,out landing,out _);

    internal static bool TryLanding(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing,out Vec edge,
        bool hanging=false,float height=ExitSolver.Height)
        => TryPad(world,from,direction,carrying,out landing,out edge,hanging,height) && ClearPath(world,from,landing,height);

    internal static bool TryPad(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing,out Vec edge,
        bool hanging=false,float height=ExitSolver.Height)
    {
        landing=edge=default;
        float length=MathF.Sqrt(direction.X*direction.X+direction.Z*direction.Z);
        if (!(length>.01f && float.IsFinite(length)) || !FootMath.Valid(from) ||
            !world.TryFloor(from,out var baseFloor) || !ExitSolver.Walkable(baseFloor) ||
            MathF.Abs(from.Y-baseFloor.Height)>(hanging ? .55f : .16f)) return false;
        float dx=direction.X/length,dz=direction.Z/length;
        Vec At(float distance) => new(from.X+dx*distance,from.Y+.74f,from.Z+dz*distance);
        float limit=carrying ? OneHandRise : MaxRise;
        // The toe must meet a distinct step within reach. Continuous banks
        // use the slower slope movement instead. Never reach across a void.
        for (int i=0;i<4;i++)
        {
            float reach=.39f+i*.10f;
            if (!world.TryFloor(At(reach),out var lip)) return false;
            if (lip.Height-from.Y<=ExitSolver.MaxStep) continue;
            if (!ExitSolver.Walkable(lip) || lip.Height-from.Y>limit ||
                !world.TryFloor(At(reach-.16f),out var below) || !ExitSolver.Walkable(below) ||
                MathF.Abs(below.Height-(hanging ? baseFloor.Height : from.Y))>.18f || lip.Height-below.Height<.26f) return false;
            var pad=At(reach+.32f);
            if (!world.TryFloor(pad,out var top) || !ExitSolver.Walkable(top) ||
                top.Height-from.Y<=ExitSolver.MaxStep || top.Height-from.Y>limit ||
                MathF.Abs(top.Height-lip.Height)>.13f) return false;
            pad=pad with { Y=top.Height };
            if (!Supported(world,pad,height)) return false;
            landing=pad;
            edge=At(reach) with { Y=lip.Height };
            return true;
        }
        return false;
    }

    internal static bool Supported(IFootGround world,Vec end,float height) =>
        world.TryFloor(end,out var top) && ExitSolver.Walkable(top) &&
        MathF.Abs(top.Height-end.Y)<=.06f && ExitSolver.Supported(world,end) &&
        world.CanStand(end,ExitSolver.Radius,height);

    // Smoothly lift, clear the lip and settle onto the verified surface. Limit
    // sample separation on the preflight to less than controller skin width
    // even through the fastest part of each ease.
    internal static Vec Along(Vec from,Vec end,float t)
    {
        static float Ease(float x)
        {
            x=Math.Clamp(x,0,1);
            return x*x*(3-2*x);
        }
        float lift=Ease(t/.47f),over=Ease((t-.47f)/.45f),down=Ease((t-.92f)/.08f);
        return new Vec(from.X+(end.X-from.X)*over,
            from.Y+(end.Y+Padding-from.Y)*lift-Padding*down,from.Z+(end.Z-from.Z)*over);
    }

    private static bool ClearPath(IFootGround world,Vec from,Vec end,float height)
    {
        const int steps=128;
        for (int i=0;i<=steps;i++)
            if (!world.CanStand(Along(from,end,i/(float)steps),ExitSolver.Radius,height)) return false;
        return true;
    }
}

// The remote pose stream carries the actual root and speed, not an action
// flag. Only brace after a measured stationary lift followed by faster
// horizontal acceleration than the jump motor permits on a matching ledge.
// This never predicts movement or authorizes an action. Probe the pad once
// at the transition, without repeating the local capsule sweep.
internal struct ObservedLedge
{
    private Vec start,end,lip;
    private long raisedUntil,braceUntil;

    public void Record(Pose old,Pose next,long now,long elapsed,IFootGround world,float? ground)
    {
        if (old.Crouched || next.Crouched) { this=default; return; }
        if (elapsed>600) this=default;
        if (now<braceUntil)
        {
            if (!ground.HasValue || next.Position.Y<end.Y+.02f) braceUntil=0;
            return;
        }
        if (ground.HasValue && next.SpeedMps<.08f && old.SpeedMps<.08f &&
            next.Position.Y-ground.Value>.22f && next.Position.Y-old.Position.Y>.035f &&
            MathF.Abs(next.Position.X-old.Position.X)<.01f && MathF.Abs(next.Position.Z-old.Position.Z)<.01f)
        {
            start=next.Position with { Y=ground.Value };
            raisedUntil=now+280;
            return;
        }
        if (now>=raisedUntil || elapsed is <45 or >175 ||
            next.SpeedMps-old.SpeedMps<=FootMotor.AirAcceleration*elapsed*.001f+.22f ||
            MathF.Abs(next.Position.Y-old.Position.Y)>.16f) return;
        raisedUntil=0;
        var direction=new Vec(next.Position.X-start.X,0,next.Position.Z-start.Z);
        if (!Ledge.TryPad(world,start,direction,next.Carrying,out end,out lip) ||
            old.Position.Y<end.Y-.015f || MathF.Abs(next.Position.Y-end.Y-Ledge.Padding)>.035f) return;
        braceUntil=now+530;
    }

    public FootingSample Sample(Vec feet,long now)
    {
        if (now>=braceUntil || MathF.Abs(feet.Y-end.Y-Ledge.Padding)>.09f) return default;
        float x=end.X-start.X,z=end.Z-start.Z;
        float t=((feet.X-start.X)*x+(feet.Z-start.Z)*z)/(x*x+z*z);
        if (t is <0 or >=.999f || MathF.Abs((feet.X-start.X)*z-(feet.Z-start.Z)*x)>.095f) return default;
        // Invert the smoothstep on the observed lateral part of the lift.
        float u=.5f-MathF.Sin(MathF.Asin(1-2*t)/3);
        return FootingSample.Brace(start,end,.47f+.45f*u,lip);
    }
}

internal sealed partial class FootMotor
{
    private readonly record struct Climb(Vec From,Vec To,Vec Lip,float Duration,float Progress,bool Retreat);
    private Climb? climbing;
    internal FootingSample Brace => climbing is Climb c
        ? FootingSample.Brace(c.From,c.To,c.Progress,c.Lip) : default;

    private bool Mantle(IFootGround world,IFootPort port,ref Vec feet,Vec desired,WalkAxes axes,bool carrying,float dt)
    {
        if (climbing is not Climb path)
        {
            bool hanging=Traversal.Phase==TraversalPhase.Hanging;
            if ((!Grounded && !hanging) || buffered<=0 || axes.Forward<.45f ||
                !Ledge.TryLanding(world,feet,desired,carrying,out var end,out var lip,hanging,BodyHeight)) return false;
            path=new(feet,end,lip,carrying ? .94f : .82f,0,false);
            if (port is UnityFootPort unity) unity.SetBank(false);
            Grounded=jumping=false;
            unsupportedFor=grace=vertical=0;
            velocity=default;
        }
        buffered=0;
        bool retreat=path.Retreat || axes.Forward<-.5f ||
            (carrying && path.To.Y-path.From.Y>Ledge.OneHandRise) || !Ledge.Supported(world,path.To,BodyHeight);
        float t=Math.Clamp(path.Progress+(retreat ? -dt : dt)/path.Duration,0,1);
        var next=Ledge.Along(path.From,path.To,t);
        bool clear=world.CanStand(next,ExitSolver.Radius,BodyHeight);
        if (clear && port!=null)
        {
            var result=port.MoveBody(new Vec(next.X-feet.X,next.Y-feet.Y,next.Z-feet.Z));
            if (!FootMath.Valid(result) || FootMath.DistanceSquared(result,next)>.36f)
                throw new InvalidOperationException("Controller moved outside climbing bounds.");
            clear=FootMath.DistanceSquared(result,next)<.0064f;
            feet=result;
        }
        else if (clear) feet=next;
        // A disappearing ledge, blocked path or occupied hand can interrupt the
        // lift. Retrace the verified motion. Never complete onto an absent tile.
        if (!clear && !retreat)
        {
            retreat=true;
            t=path.Progress;
        }
        if (t==0 || t==1 || !clear && path.Retreat)
        {
            climbing=null;
            if (clear && world.TryFloor(feet,out var support) && ExitSolver.Walkable(support) &&
                MathF.Abs(support.Height-feet.Y)<=SupportSlack(support) &&
                world.CanStand(feet,ExitSolver.Radius,BodyHeight))
            {
                Grounded=true;
                grace=Grace;
                lastSafe=feet;
                slope=Trail.Angle(support);
                Traversal=new(TraversalPhase.Grounded,feet,slope,0,t,retreat ? "ClimbInterrupted" : "");
            }
            else
            {
                groundFailure="ClimbInterrupted";
                WaitForGround(world,port,ref feet,true);
            }
            return true;
        }
        climbing=path with { Progress=t,Retreat=retreat };
        Traversal=new(TraversalPhase.Mantle,lastSafe,0,feet.Y-lastSafe.Y,t,retreat ? "Retreat" : "");
        return true;
    }
}
