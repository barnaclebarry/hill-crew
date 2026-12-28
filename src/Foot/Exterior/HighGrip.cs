using System;
using HillCrew.V1;

namespace HillCrew.Foot;

internal sealed partial class FootMotor
{
    // Start a short hop through the normal gravity, capsule sweep and
    // landing path. No grip, carrying force or projected placement is
    // granted until the physical body reaches the handle.
    internal bool BeginReach(GripPoint p)
    {
        float rise=p.Hang.Y-Pose.Position.Y;
        if (rise is <.09f or >.32f || !Grounded || OnDeck || climbing.HasValue ||
            Pose.Crouched || Pose.Grip!=default || Pose.Carrying || Pose.BedSeated ||
            Pose.Water!=WaterMotion.Dry || Pose.SpeedMps>.1f || !p.Valid) return false;
        StopInput();
        takeoffY=Pose.Position.Y;
        grace=unsupportedFor=0;
        jumping=true;
        Grounded=false;
        vertical=MathF.Sqrt(2*Gravity*rise);
        return true;
    }

    internal bool AboveReach => !Grounded && jumping && vertical>.25f;
    internal float HandRise(GripPoint p) =>
        (Pose.Position.Y-takeoffY)/MathF.Max(.09f,p.Hang.Y-takeoffY);
}

public sealed partial class WalkerModule
{
    private float gripPitch;
    private GripContact reaching;
    private long reachAt;

    // This same check runs independently on the initial roof claim at the
    // host. Once the driver moves, the hold follows the two verified faces.
    public bool CanBeginRoofGrip(GripContact contact) =>
        contact.Part==GripPart.RoofEdge && Resolve(contact,out var p) && HighAccess(p,out _);

    private bool HighAccess(GripPoint p,out Vec launch)
    {
        launch=default;
        if (!p.Valid || FootMath.DistanceSquared(p.Velocity,default)>.04f ||
            !ground.TryFloor(p.Hang,out var floor) || !ExitSolver.Walkable(floor) || floor.WaterDepth>0)
            return false;
        launch=p.Hang with {Y=floor.Height};
        float lift=p.Hang.Y-launch.Y;
        if (!(lift is >=.09f and <=.32f)) return false;
        // Check the recoverable patch below the hands and the free space
        // up to the final crown. MoveBody still sweeps the actual trajectory.
        for (int i=0;i<=6;i++)
            if (!ground.CanStand(launch with { Y=launch.Y+i*lift/6 },ExitSolver.Radius,ExitSolver.Height))
                return false;
        return true;
    }

    private bool TryReach(GripPoint p)
    {
        var pose=motor.Pose;
        return trucks.ContainsKey(p.Contact.Truck) && pose.SpeedMps<=.1f && !pose.Crouched &&
            motor.Grounded && pose.Support==default && HighAccess(p,out var launch) &&
            FootMath.DistanceSquared(pose.Position,launch)<=.0049f;
    }

    private void FinishReach(long now,HumanRig lifting)
    {
        var pin=reaching;
        if (gripHeld && now-lastGripInput<350 && now-reachAt is >=0 and <=350 &&
            Resolve(pin,out var p) && FootMath.DistanceSquared(p.Velocity,default)<=.04f)
        {
            if (motor.AboveReach)
            {
                if (pin.Part==GripPart.RoofEdge) lifting?.ReachForEdge(p,motor.HandRise(p));
                return;
            }
            if (!motor.Grounded && motor.InReach(p,trail) &&
                FootMath.DistanceSquared(motor.Pose.Position,p.Hang)<=.0064f &&
                MathF.Abs(motor.Pose.Position.Y-p.Hang.Y)<=.035f && HighAccess(p,out _))
            {
                motor.Hold(p,now);
                if (!motor.FollowGrip(p,now,trail,port)) motor.DropGrip(true);
            }
        }
        reaching=offer=default;
    }
}
