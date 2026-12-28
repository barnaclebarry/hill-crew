using System;
using HillCrew.V1;

namespace HillCrew.Foot;

internal readonly record struct BedPatch(Vec Feet,Vec Boots,float Left,float Right,float Tail);

// Only a measured rear floor with room for seated knees and boots qualifies.
// Standing, walking and crouching still use the ordinary moving floor.
internal interface IBedSurvey
{
    bool Measure(RideContact anchor,out BedPatch patch);
}

internal sealed partial class FootMotor
{
    internal Func<Vec,Vec,bool> SeatClear;

    internal void Bed(bool seated,float yaw,IFootGround world,IFootPort port,bool stand=false)
    {
        rising=buffered=0;
        if (seated)
        {
            StopInput();
            Travel=default;
            if (!Pose.Crouched) SetCrouched(port,true);
            Pose=Pose with {BedSeated=true,SpeedMps=0,Yaw=yaw};
        }
        else
        {
            Pose=Pose with {BedSeated=false};
            if (stand && Pose.Crouched && world.CanStand(Pose.Position,ExitSolver.Radius,ExitSolver.Height))
                rising=.22f;
        }
    }

    internal void TurnBed(float yaw) => Pose=Pose with {Yaw=yaw};
}

public sealed partial class WalkerModule
{
    private long nextBedCheck;
    private bool bedOffer;
    private RideContact surveyed;

    public bool BedAvailable => bodyOwner.HasValue && !suspended && motor.Grounded &&
        (motor.Pose.BedSeated || bedOffer && motor.Pose.Support.Truck==surveyed.Truck &&
            FootMath.DistanceSquared(motor.Pose.Support.LocalPoint,surveyed.LocalPoint)<=.01f && !motor.Pose.Carrying &&
            motor.Pose.Grip==default);

    public bool IsBed(RideContact contact) => MeasureBed(contact,out _);

    private bool MeasureBed(RideContact contact,out BedPatch patch)
    {
        try { return ScanBed(contact,out patch); }
        catch (Exception error) { Report(error); patch=default; return false; }
    }

    private bool ScanBed(RideContact contact,out BedPatch patch)
    {
        patch=default;
        if (!trucks.ContainsKey(contact.Truck) || !DeckPoint.Plausible(contact) ||
            ground is not IBedSurvey probe || !probe.Measure(contact,out patch)) return false;
        float span=FootMath.DistanceSquared(patch.Feet,patch.Boots);
        // The seated transition sweeps both forearms out to .40 m from
        // the hip. Preserve the ordinary .30 m walking capsule elsewhere.
        return patch.Left is >=.40f and <=2.5f && patch.Right is >=.40f and <=2.5f &&
            patch.Tail>=.86f && span is >=.30f and <=.49f &&
            ground.CanStand(patch.Feet,ExitSolver.Radius,ExitSolver.CrouchHeight) &&
            ground.CanStand(patch.Boots,ExitSolver.Radius,.84f);
    }

    private static float Facing(Vec a,Vec b) => MathF.Atan2(b.X-a.X,b.Z-a.Z)*180/MathF.PI;

    private static RideContact BootContact(RideContact seat) =>
        seat with {LocalPoint=seat.LocalPoint with {Z=seat.LocalPoint.Z-.60f}};

    private Pose BedFacing(Pose pose)
    {
        if (pose.Carrying || pose.Support==default || trail is not IRideGround deck) return pose with {BedSeated=false};
        var rear=BootContact(pose.Support);
        if (!deck.Locate(rear,out var p,false) || !deck.Locate(pose.Support,out var feet,false))
            return pose with {BedSeated=false};
        return pose with {Yaw=Facing(feet.World,p.World)};
    }

    private static Vec? Boots(Pose pose) =>
        pose.BedSeated ? FootMath.Offset(pose.Position,pose.Yaw,0,0,.60f) : null;

    private static float SeatDistance(Vec p,Vec feet,Vec boots)
    {
        if (p.Y>=feet.Y+ExitSolver.CrouchHeight || feet.Y>=p.Y+ExitSolver.Height) return float.PositiveInfinity;
        float x=p.X-feet.X,z=p.Z-feet.Z,dx=boots.X-feet.X,dz=boots.Z-feet.Z;
        float t=Math.Clamp((x*dx+z*dz)/MathF.Max(.001f,dx*dx+dz*dz),0,1);
        x-=t*dx;
        z-=t*dz;
        return x*x+z*z;
    }

    // The last world-space packet can be a full truck length behind the
    // body. Project the same verified contact used for rendering, even when
    // the local walker updates first. No floor query or prediction here.
    private Vec Occupant(Actor actor,out Vec? boots)
    {
        boots=actor.BedBoots;
        long now=crew.Current.NowMs;
        bool local=actor.State.Player==bodyOwner;
        if (!local && (now-actor.LastPose>3000 || !actor.Remote.OnDeck)) return actor.WalkFeet;
        var projected=local ? motor.Pose : actor.Remote.Sample(now);
        if (projected.Support==default) return actor.WalkFeet;
        boots=null;
        if (projected.BedSeated && trail is IRideGround deck)
        {
            var rear=BootContact(projected.Support);
            boots=deck.Locate(rear,out var heel,false) ? heel.World : Boots(projected);
        }
        return projected.Position;
    }

    // A search can test many points from each opening. Refresh the same
    // body bounds once per search, including a new check at the E press.
    private void RefreshOccupants(TruckView vehicle)
    {
        if (!(MathF.Abs(vehicle.SpeedMps)<=ExitSolver.SpeedLimit)) return;
        foreach (var actor in actors.Values)
        {
            if (actor.State.Mode!=Mode.Walking) continue;
            actor.WalkFeet=Occupant(actor,out var boots);
            actor.BedBoots=boots;
        }
    }

    // Remote actors have no Unity collider. Reserve both hips and knees and
    // let a walker move back out if a late packet found the bodies touching.
    private bool SeatClear(Vec from,Vec to)
    {
        foreach (var actor in actors.Values)
        {
            if (actor.State.Player==bodyOwner || actor.State.Mode!=Mode.Walking ||
                !actor.BedBoots.HasValue && !actor.Remote.Bed) continue;
            var feet=Occupant(actor,out var end);
            if (end is not Vec boots) continue;
            float distance=SeatDistance(to,feet,boots);
            if (distance<.36f && distance<=SeatDistance(from,feet,boots)) return false;
        }
        return true;
    }

    private bool Room(BedPatch patch)
    {
        foreach (var actor in actors.Values)
        {
            if (actor.State.Player==bodyOwner || actor.State.Mode!=Mode.Walking) continue;
            var feet=Occupant(actor,out var end);
            if (SeatDistance(feet,patch.Feet,patch.Boots)<.36f ||
                end is Vec p && SeatDistance(p,patch.Feet,patch.Boots)<.36f) return false;
        }
        return true;
    }

    private void CheckBed(Actor actor,long now)
    {
        var pose=motor.Pose;
        if (!motor.Grounded || pose.Support==default || actor.Hook.HasValue || pose.Grip!=default ||
            pose.Water!=WaterMotion.Dry)
        {
            bedOffer=false;
            if (pose.BedSeated) motor.Bed(false,0,trail,port);
            return;
        }
        // Never rescan the whole bed each physics callback. A toggle and
        // periodic occupancy checks do re-read the actual truck and cargo.
        if (now>=nextBedCheck || surveyed.Truck!=pose.Support.Truck)
        {
            surveyed=pose.Support;
            nextBedCheck=now+125;
            bedOffer=MeasureBed(surveyed,out var patch) && Room(patch);
        }
        if (!pose.BedSeated) return;
        var facing=BedFacing(pose);
        if (bedOffer && facing.BedSeated) motor.TurnBed(facing.Yaw);
        else motor.Bed(false,0,trail,port);
    }

    private void ToggleBed()
    {
        if (suspended || bodyOwner!=crew.Current.Me || !actors.TryGetValue(crew.Current.Me,out var actor) ||
            actor.State.Mode!=Mode.Walking || crew.Current.NowMs<pendingUntil) return;
        try
        {
            motor.Follow(trail,port,false);
            var pose=motor.Pose;
            if (pose.BedSeated)
            {
                motor.Bed(false,0,trail,port,true);
                if (!trail.CanStand(pose.Position,ExitSolver.Radius,ExitSolver.Height))
                    Notify("Low clearance. Staying crouched.");
            }
            else if (motor.Grounded && !actor.Hook.HasValue && !pose.Carrying && pose.Grip==default &&
                pose.Water==WaterMotion.Dry && MeasureBed(pose.Support,out var patch) && Room(patch))
            {
                motor.Bed(true,Facing(patch.Feet,patch.Boots),trail,port);
                AcceptStance(actor,true);
            }
            else Notify("Find a clear space in the pickup bed.");
            nextBedCheck=0;
        }
        catch (Exception error) { Report(error); }
    }
}
