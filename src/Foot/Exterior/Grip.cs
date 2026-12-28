using System;
using HillCrew.V1;

namespace HillCrew.Foot;

internal interface IGripSurvey
{
    bool Find(Pose actor,float yaw,bool high,out GripPoint grip);
    bool Read(GripContact contact,out GripPoint grip);
}

internal readonly record struct GripPoint(GripContact Contact,Vec World,Vec Normal,Vec Velocity)
{
    internal static bool Plausible(GripContact p) => p.Truck.NetworkId!=0 && p.Truck.Generation!=0 &&
        p.Part is >=GripPart.Door and <=GripPart.RoofEdge && FootMath.DistanceSquared(default,p.LocalPoint)<=36 &&
        FootMath.DistanceSquared(default,p.LocalNormal) is >=.98f and <=1.02f;

    internal bool Valid => Plausible(Contact) && FootMath.Valid(World) &&
        FootMath.DistanceSquared(default,Velocity)<=10000 &&
        FootMath.DistanceSquared(default,Normal) is >=.98f and <=1.02f && MathF.Abs(Normal.Y)<.65f &&
        (Contact.Part!=GripPart.RoofEdge || RoofHang.At(Contact.Part,Normal.Y).ClearsPanel(Normal.Y));

    // A second climber sees the suspension rock after the first one
    // loads the roof. Only a directly measured stationary chassis can
    // qualify a slightly faster rim, without granting a running catch.
    internal bool SettledBody { get; init; }=false;
    internal bool SteadyForHop => FootMath.DistanceSquared(Velocity,default)<=
        (SettledBody && Contact.Part==GripPart.RoofEdge ? .09f : .04f);
    internal float Facing => MathF.Atan2(-Normal.X,-Normal.Z)*180/MathF.PI;
    internal Vec Hang
    {
        get
        {
            var reach=RoofHang.At(Contact.Part,Normal.Y);
            return FootMath.Offset(World,Facing,0,-reach.Drop,-reach.Outward);
        }
    }

    internal bool Brace(Pose pose)
    {
        var delta=DeckPoint.Subtract(pose.Position,World);
        float dx=delta.X,dz=delta.Z,distance=MathF.Sqrt(dx*dx+dz*dz);
        if (distance is <.26f or >.64f || (dx*Normal.X+dz*Normal.Z)<.78f*distance) return false;
        return pose.Crouched ? -delta.Y is >=.46f and <=1.20f : -delta.Y is >=.84f and <=1.61f;
    }
}

internal sealed partial class FootMotor
{
    private Vec gripSpeed;
    private Vec priorSpeed;
    private long sampledAt;
    internal Action<GripReleased> Dropped;

    internal bool InReach(GripPoint p,IFootGround world)
    {
        if (!p.Valid || climbing.HasValue || Pose.Water!=WaterMotion.Dry || Pose.Carrying ||
            Pose.BedSeated || OnDeck && p.Contact.Truck!=Pose.Support.Truck ||
            Traversal.Phase==TraversalPhase.Waiting) return false;
        var speed=DeckPoint.Add(velocity with {Y=vertical},pointVelocity);
        if (FootMath.DistanceSquared(p.Velocity,speed)>2.5f*2.5f) return false;
        if (Grounded) return p.Contact.Part!=GripPart.RoofEdge && p.Brace(Pose) && world.CanStand(Pose.Position,ExitSolver.Radius,BodyHeight);
        return !Pose.Crouched && !OnDeck && FootMath.DistanceSquared(Pose.Position,p.Hang)<=.01f &&
            world.CanStand(p.Hang,ExitSolver.Radius,ExitSolver.Height);
    }

    // Retain only the first cause until the next grip. Key-up after a
    // collision must not hide which constraint actually broke contact.
    internal string LastGripStop { get; private set; }
    private bool GripStopped(string reason) { LastGripStop=reason; return false; }

    internal void Hold(GripPoint p,long now)
    {
        LastGripStop=null;
        sampledAt=now;
        priorSpeed=gripSpeed=p.Velocity;
        StopInput();
        vertical=grace=unsupportedFor=0;
        jumping=false;
        Travel=default;
        Pose=Pose with {Grip=p.Contact,Hanging=!Grounded,SpeedMps=0,Yaw=p.Facing};
    }

    // Always measure from the most recent body point. A collision, an
    // unexpected discontinuity or sustained acceleration over ~3 g breaks
    // the hold instead of dragging the capsule through the obstruction.
    internal bool FollowGrip(GripPoint p,long now,IFootGround world,IFootPort port)
    {
        if (!p.Valid || p.Contact!=Pose.Grip || Pose.Carrying || Pose.Water!=WaterMotion.Dry) return GripStopped("Contact");
        float duration=Math.Clamp((now-sampledAt)/1000f,.08f,.16f);
        float change=FootMath.DistanceSquared(priorSpeed,p.Velocity);
        if (change>16 || now-sampledAt>=80 && change>30*30*duration*duration) return GripStopped("Acceleration");
        if (now-sampledAt>=80) { priorSpeed=p.Velocity; sampledAt=now; }
        if (!Pose.Hanging)
        {
            if (!Grounded || OnDeck && Pose.Support.Truck!=p.Contact.Truck || !p.Brace(Pose) ||
                !world.CanStand(Pose.Position,ExitSolver.Radius,BodyHeight)) return GripStopped("Brace");
        }
        else
        {
            var from=Pose.Position;
            var target=p.Hang;
            float d=FootMath.DistanceSquared(from,target);
            if (!(d<=2.25f)) return GripStopped("Discontinuity");
            if (Surface(world,target) is float water && water>target.Y) return GripStopped("Submerged");
            if (!world.CanStand(target,ExitSolver.Radius,ExitSolver.Height)) return GripStopped("Blocked");
            if (SeatClear?.Invoke(from,target)==false) return GripStopped("Occupied");
            // Set the feet down on a genuine surface. Never inherit a
            // second launch velocity on top of the next captured support.
            if (world.TryFloor(target,out var floor) && ExitSolver.Walkable(floor) &&
                MathF.Abs(floor.Height-target.Y)<.065f && MathF.Abs(floor.Height-from.Y)<.09f)
            {
                DropGrip(false,"Floor");
                return false;
            }
            if (d>1e-8f)
            {
                var end=port?.MoveBody(DeckPoint.Subtract(target,from)) ?? target;
                if (!FootMath.Valid(end) || FootMath.DistanceSquared(from,end)>d+.36f)
                    throw new InvalidOperationException("Grip moved outside controller bounds.");
                Pose=Pose with {Position=end};
                if (FootMath.DistanceSquared(end,target)>.0025f) return GripStopped("Sweep");
            }
            Traversal=new(TraversalPhase.Hanging,lastSafe,0,Pose.Position.Y-lastSafe.Y,0,"Grip");
        }
        gripSpeed=p.Velocity;
        Pose=Pose with {Yaw=p.Facing,SpeedMps=0};
        return true;
    }

    internal void DropGrip(bool inherit,string reason="Retired")
    {
        if (Pose.Grip==default) return;
        LastGripStop??=reason;
        var old=Pose;
        Pose=old with {Grip=default,Hanging=false};
        if (old.Hanging)
        {
            leavingDeck=true;
            vertical=inherit ? gripSpeed.Y : 0;
            velocity=inherit ? gripSpeed with {Y=0} : default;
            Traversal=new(TraversalPhase.Falling,lastSafe,0,0,0,"GripReleased");
        }
        Dropped?.Invoke(new(old.Player,old.Grip,gripSpeed));
        gripSpeed=default;
    }
}
