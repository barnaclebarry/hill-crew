using System;
using HillCrew.V1;

namespace HillCrew.Foot;

internal sealed partial class FootMotor
{
    private Vec pointVelocity;
    private float soleGap;
    private bool leavingDeck;
    private bool OnDeck => Pose.Support!=default;
    internal Action<SupportMotion> Moved;
    internal Action<SupportReleased> Released;

    // Resolve an absolute anchor at each physics advance. A later render
    // callback may see the same pose, in which case there is no second move.
    internal void Follow(IFootGround world,IFootPort port,bool physics)
    {
        if (!OnDeck) return;
        if (world is not IRideGround deck || !deck.Locate(Pose.Support,out var sample) ||
            !Valid(sample) || sample.Contact.Truck!=Pose.Support.Truck)
        {
            LoseDeck();
            return;
        }
        Vec from=Pose.Position;
        var target=sample.World with { Y=sample.World.Y+soleGap };
        float distance=FootMath.DistanceSquared(target,from);
        if (!(distance<=2.25f) || !world.CanStand(target,ExitSolver.Radius,BodyHeight))
        {
            LoseDeck();
            return;
        }
        pointVelocity=sample.Velocity;
        var end=from;
        if (distance>1e-8f)
        {
            end=port?.MoveBody(DeckPoint.Subtract(target,from)) ?? target;
            if (!FootMath.Valid(end) || FootMath.DistanceSquared(end,from)>distance+.36f)
                throw new InvalidOperationException("Controller moved outside platform bounds.");
            Pose=Pose with { Position=end };
            if (FootMath.DistanceSquared(end,target)>.0064f)
            {
                LoseDeck();
                return;
            }
            lastSafe=end;
            Traversal=Traversal with {LastSafeFeet=end};
        }
        if (physics || distance>1e-8f)
            Moved?.Invoke(new(Pose.Player,Pose.Support,sample.World,pointVelocity,DeckPoint.Subtract(end,from)));
    }

    private static bool Valid(DeckPoint sample) => DeckPoint.Plausible(sample.Contact) &&
        FootMath.Valid(sample.World) && ExitSolver.Walkable(new Floor(sample.World.Y,sample.Normal.Y)) &&
        FootMath.DistanceSquared(default,sample.Velocity)<=10000;

    // Recompute after the player's own stride, never from a prior network
    // pose. A direct transfer to another solid surface needs no launch.
    private void Capture(IFootGround world,Vec feet)
    {
        if (!Grounded || Pose.Water!=WaterMotion.Dry || world is not IRideGround deck ||
            !deck.TryDeck(feet,out var next) || !Valid(next) ||
            FootMath.DistanceSquared(feet,next.World)>.0256f)
        {
            Release(false,!Grounded && Pose.Water==WaterMotion.Dry && !climbing.HasValue);
            return;
        }
        if (Pose.Support.Truck!=next.Contact.Truck) Release(false,false);
        bool first=!OnDeck;
        // Follow already validated the exact anchor. A controller solving
        // contact on a tilted panel can nudge the boots uphill by fractions
        // of a millimetre. Do not accumulate that correction as locomotion.
        // Keep the measured capsule position and use the normal sweep on
        // the next tick. Even a very slow intentional stride reanchors.
        if (!first && velocity.X==0 && velocity.Z==0 &&
            FootMath.DistanceSquared(next.Contact.LocalPoint,Pose.Support.LocalPoint)<.01f*.01f &&
            FootMath.DistanceSquared(next.Contact.LocalNormal,Pose.Support.LocalNormal)<.01f*.01f &&
            MathF.Abs(feet.Y-next.World.Y-soleGap)<.01f) return;
        Pose=Pose with {Support=next.Contact};
        pointVelocity=next.Velocity;
        soleGap=feet.Y-next.World.Y;
        if (first) Moved?.Invoke(new(Pose.Player,next.Contact,next.World,pointVelocity,default));
    }

    internal void LoseDeck()
    {
        if (!OnDeck) return;
        Release(false,false);
        Grounded=false;
        leavingDeck=true;
        grace=0;
        Traversal=new(TraversalPhase.Falling,lastSafe,0,0,0,"SupportLost");
    }

    private void Release(bool jumped,bool inherit)
    {
        if (!OnDeck) return;
        var contact=Pose.Support;
        Pose=Pose with {Support=default,BedSeated=false};
        var speed=pointVelocity;
        pointVelocity=default;
        soleGap=0;
        if (inherit)
        {
            leavingDeck=true;
            velocity=new Vec(velocity.X+speed.X,0,velocity.Z+speed.Z);
            vertical+=speed.Y;
        }
        Released?.Invoke(new(Pose.Player,contact,speed,jumped));
    }
}
