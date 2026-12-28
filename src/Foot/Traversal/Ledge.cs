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
    // Ground-to-hood survey on the lower fender found a 1.21 to 1.24 m
    // lip and 1.27 to 1.30 m landing. Reserve the extra reach for two hands
    // on a measured stationary deck, never a wall or an occupied hand.
    public const float DeckRise=1.32f;
    internal const float Padding=.065f;

    public static bool TryLanding(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing) =>
        TryLanding(world,from,direction,carrying,out landing,out _);

    internal static bool TryLanding(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing,out Vec edge,
        bool hanging=false,float height=ExitSolver.Height)
        => TryPad(world,from,direction,carrying,out landing,out edge,hanging,height) && ClearPath(world,from,landing,height);

    internal static bool TryPad(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing,out Vec edge,
        bool hanging=false,float height=ExitSolver.Height)
    {
        if (FindPad(world,from,direction,carrying,out landing,out edge,hanging,height,false)) return true;
        return world is IRideGround && !carrying && !hanging && height==ExitSolver.Height &&
            FindPad(world,from,direction,false,out landing,out edge,false,height,true);
    }

    private static bool FindPad(IFootGround world,Vec from,Vec direction,bool carrying,out Vec landing,out Vec edge,
        bool hanging,float height,bool deck)
    {
        landing=edge=default;
        float length=MathF.Sqrt(direction.X*direction.X+direction.Z*direction.Z);
        if (!(length>.01f && float.IsFinite(length)) || !FootMath.Valid(from) ||
            !world.TryFloor(from,out var baseFloor) || !ExitSolver.Walkable(baseFloor) ||
            MathF.Abs(from.Y-baseFloor.Height)>(hanging ? .55f : .16f)) return false;
        float dx=direction.X/length,dz=direction.Z/length;
        Vec At(float distance) => new(from.X+dx*distance,from.Y+(deck ? .90f : .74f),from.Z+dz*distance);
        float limit=deck ? DeckRise : carrying ? OneHandRise : MaxRise;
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
            var contact=At(reach) with { Y=lip.Height };
            if (deck && (MathF.Max(pad.Y,contact.Y)-from.Y<=MaxRise ||
                !ParkedDeck(world,from,contact,pad,out _))) return false;
            landing=pad;
            edge=contact;
            return true;
        }
        return false;
    }

    internal static bool OnTruck(IFootGround world,Vec lip,Vec pad) =>
        world is IRideGround deck && (deck.TryDeck(pad,out _) || deck.TryDeck(lip,out _));

    internal static bool ParkedDeck(IFootGround world,Vec from,Vec lip,Vec pad,out RideContact anchor)
    {
        anchor=default;
        if (world is not IRideGround ground || !ground.TryDeck(pad,out var support) ||
            !DeckPoint.Plausible(support.Contact)) return false;
        bool Stable(DeckPoint p,Vec point) => p.Contact.Truck==support.Contact.Truck &&
            ExitSolver.Walkable(new Floor(p.World.Y,p.Normal.Y)) &&
            FootMath.DistanceSquared(p.World,point)<=.0064f &&
            FootMath.DistanceSquared(p.Velocity,default)<=.12f*.12f;
        if (!Stable(support,pad) || !ground.TryDeck(lip,out var edge) || !Stable(edge,lip)) return false;
        float x=lip.X-from.X,z=lip.Z-from.Z;
        float d=MathF.Sqrt(x*x+z*z);
        if (d is <.38f or >.70f) return false;
        for (int side=-1;side<=1;side+=2)
        {
            // The character's BracePalm targets are 174 mm to each side
            // and 45 mm inboard of the measured edge.
            var hand=lip with { X=lip.X+(.045f*x+side*.174f*z)/d,
                Z=lip.Z+(.045f*z-side*.174f*x)/d };
            if (!ground.TryDeck(hand,out var palm) || !Stable(palm,hand)) return false;
        }
        anchor=support.Contact;
        return true;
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

    internal static bool ClearPath(IFootGround world,Vec from,Vec end,float height)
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
    private readonly record struct Climb(Vec From,Vec To,Vec Lip,float Duration,float Progress,bool Retreat,
        float? Waterline=null,RideContact Anchor=default);
    private Climb? climbing;
    internal FootingSample Brace => climbing is Climb c
        ? FootingSample.Brace(c.From,c.To,c.Progress,c.Lip) : default;

    private bool Mantle(IFootGround world,IFootPort port,ref Vec feet,Vec desired,WalkAxes axes,bool carrying,float dt)
    {
        if (climbing is not Climb path)
        {
            bool hanging=Traversal.Phase==TraversalPhase.Hanging;
            if (buffered<=0 || axes.Forward<.45f) return false;
            Vec end,lip;
            RideContact anchor=default;
            if (Swimming)
            {
                if (!Shore(world,feet,desired,carrying,out end,out lip,out anchor) ||
                    !Ledge.ClearPath(world,feet,end,BodyHeight)) return false;
            }
            else if ((!Grounded && !hanging) ||
                !Ledge.TryLanding(world,feet,desired,carrying,out end,out lip,hanging,BodyHeight)) return false;
            bool high=!Swimming && MathF.Max(end.Y,lip.Y)-feet.Y>Ledge.MaxRise;
            if (high && !Ledge.ParkedDeck(world,feet,lip,end,out anchor)) return false;
            path=new(feet,end,lip,high ? .98f : carrying ? .94f : .82f,0,false,Swimming ? Pose.SurfaceY : null,anchor);
            if (port is UnityFootPort unity) unity.SetBank(false);
            Grounded=jumping=false;
            unsupportedFor=grace=vertical=0;
            velocity=default;
        }
        buffered=0;
        bool retreat=path.Retreat || axes.Forward<-.5f ||
            (carrying && path.To.Y>(path.Waterline ?? path.From.Y+Ledge.OneHandRise)) ||
            !Ledge.Supported(world,path.To,BodyHeight) ||
            path.Waterline.HasValue && path.Anchor==default && Ledge.OnTruck(world,path.Lip,path.To) ||
            path.Anchor!=default && (carrying && !path.Waterline.HasValue || Pose.Crouched ||
                !Ledge.ParkedDeck(world,path.From,path.Lip,path.To,out var now) ||
                now.Truck!=path.Anchor.Truck || FootMath.DistanceSquared(now.LocalPoint,path.Anchor.LocalPoint)>.0016f);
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
        if (path.Waterline.HasValue || Pose.Water!=WaterMotion.Dry)
            Wet(Surface(world,feet),feet,false);
        if (t==0 || t==1 || !clear && path.Retreat)
        {
            climbing=null;
            if (clear && t==0 && path.Waterline.HasValue && Surface(world,feet) is float level &&
                MathF.Abs(level-path.Waterline.Value)<=.05f)
            {
                Wet(level,feet,true);
                return true;
            }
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
