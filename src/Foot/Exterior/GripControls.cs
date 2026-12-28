using System;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class WalkerModule
{
    private GripContact offer;
    private bool gripHeld;
    private long nextGripCheck,lastGripInput;

    public GripContact GripOffer => !bodyOwner.HasValue || suspended ? default :
        motor.Pose.Grip!=default ? motor.Pose.Grip : offer;

    public bool ResolveGrip(GripContact contact,out Vec world,out Vec normal,out Vec velocity)
    {
        world=normal=velocity=default;
        if (!Resolve(contact,out var p)) return false;
        world=p.World;
        normal=p.Normal;
        velocity=p.Velocity;
        return true;
    }

    private bool Resolve(GripContact contact,out GripPoint p)
    {
        p=default;
        try
        {
            return GripPoint.Plausible(contact) && trucks.ContainsKey(contact.Truck) &&
                ground is IGripSurvey probe && probe.Read(contact,out p) && p.Valid && p.Contact==contact;
        }
        catch (Exception error) { Report(error); return false; }
    }

    private bool Eligible(Actor actor) => !suspended && actor.State.Mode==Mode.Walking &&
        !actor.Hook.HasValue && !motor.Pose.Carrying && !motor.Pose.BedSeated &&
        motor.Pose.Water==WaterMotion.Dry && crew.Current.NowMs>=pendingUntil;

    private bool Candidate(out GripPoint p)
    {
        p=default;
        var pose=motor.Pose;
        if (ground is not IGripSurvey probe || !motor.Grounded && pose.Crouched) return false;
        foreach (var truck in trucks.Values)
        {
            if (FootMath.DistanceSquared(truck.Position,pose.Position)>49) continue;
            return probe.Find(pose,view?.Yaw ?? pose.Yaw,!motor.Grounded,out p) &&
                trucks.ContainsKey(p.Contact.Truck) && motor.InReach(p,trail);
        }
        return false;
    }

    private void GripInput(GripHold input)
    {
        if (!input.Held)
        {
            gripHeld=false;
            motor.DropGrip(true);
            nextGripCheck=0;
            return;
        }
        var now=crew.Current.NowMs;
        // Repeated key state is a heartbeat. A failed or broken grip needs
        // a fresh edge and a new ray, even with the same part in reach.
        if (gripHeld)
        {
            if (now-lastGripInput>=350) motor.DropGrip(true);
            lastGripInput=now;
            return;
        }
        gripHeld=true;
        lastGripInput=now;
        var shown=offer;
        offer=default;
        if (shown==default || bodyOwner!=crew.Current.Me || !actors.TryGetValue(crew.Current.Me,out var actor) ||
            !Eligible(actor)) return;
        try
        {
            if (!Candidate(out var p) || p.Contact.Truck!=shown.Truck || p.Contact.Part!=shown.Part ||
                FootMath.DistanceSquared(p.Contact.LocalPoint,shown.LocalPoint)>.04f) return;
            motor.Hold(p,now);
            if (!motor.FollowGrip(p,now,trail,port)) motor.DropGrip(true);
        }
        catch (Exception error) { motor.DropGrip(true); Report(error); }
    }

    private void UpdateGrip(Actor actor,long now,bool physics=false)
    {
        try
        {
            if (!Eligible(actor))
            {
                offer=default;
                motor.DropGrip(true);
                return;
            }
            if (motor.Pose.Grip!=default)
            {
                if (!gripHeld || now-lastGripInput>=350 || !Resolve(motor.Pose.Grip,out var p) ||
                    !motor.FollowGrip(p,now,trail,port)) motor.DropGrip(true);
                return;
            }
            if (physics || now<nextGripCheck || gripHeld) return;
            nextGripCheck=now+(motor.Grounded ? 90 : 25);
            offer=Candidate(out var next) ? next.Contact : default;
        }
        catch (Exception error) { motor.DropGrip(true); offer=default; Report(error); }
    }

    private Pose PeerGrip(Pose pose)
    {
        if (pose.Carrying || !Resolve(pose.Grip,out var p))
            return pose with {Grip=default,Hanging=false};
        return pose.Hanging ? pose with {Yaw=p.Facing,Position=p.Hang,SpeedMps=0} :
            p.Brace(pose) ? pose with {Yaw=p.Facing} : pose with {Grip=default};
    }
}
