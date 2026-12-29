using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

// An added force is a single resultant per rider, even with two planted
// feet and two hands. The rigidbody integrates the force and moment itself.
internal readonly record struct RiderBearing(int Player,Truck Truck,Vec Contact,Vec Velocity,Vec Center,
    float Kilograms,float Existing,Vec? Ground,Vec AppliedAt)
{
    internal bool Resolve(float gravity,out RiderWeight weight)
    {
        weight=default;
        if (Player<0 || Truck.NetworkId==0 || Truck.Generation==0 ||
            !FootMath.Valid(Contact) || !FootMath.Valid(Center) || !FootMath.Valid(AppliedAt) ||
            !(Kilograms is >0 and <=250) || !(Existing>=0 && Existing<Kilograms) ||
            !(gravity is >0 and <=100) || !(FootMath.DistanceSquared(Velocity,default)<=10000) ||
            !(FootMath.DistanceSquared(Center,Contact)<=4) || !(FootMath.DistanceSquared(AppliedAt,Contact)<=4))
            return false;
        float fraction=1;
        var application=Center;
        if (Ground is Vec ground)
        {
            // Solve static moment balance about the ground support in the
            // plane of the two reactions. The remaining fraction is borne
            // by the ground. Applying partial weight at the original body
            // centre again would attenuate the moment twice.
            if (!FootMath.Valid(ground) || !(FootMath.DistanceSquared(ground,Contact)<=4)) return false;
            var arm=DeckPoint.Subtract(AppliedAt,ground);
            var offset=DeckPoint.Subtract(Center,ground);
            float lever=arm.X*arm.X+arm.Z*arm.Z;
            if (!(lever>=.01f)) return false;
            fraction=Math.Clamp((offset.X*arm.X+offset.Z*arm.Z)/lever,0,1);
            if (!(fraction>0)) return false;
            application=AppliedAt;
        }
        float added=(Kilograms-Existing)*fraction*gravity;
        weight=new(Player,Truck,Contact,Velocity,Center,Kilograms,fraction,added,application);
        return added>0 && float.IsFinite(added);
    }
}

public sealed partial class UnityFootPort
{
    // This controller normally brings no dynamic body. If one is attached,
    // account for its existing gravity instead of applying that mass twice.
    internal float ProvidedMass()
    {
        if (!Live.Alive(controller)) return float.NaN;
        var attached=Live.Get(controller,"attachedRigidbody");
        if (attached==null || Live.Get(attached,"isKinematic") is true ||
            Live.Get(attached,"useGravity") is false) return 0;
        return Live.Alive(attached) && Live.Get(attached,"isKinematic") is false &&
            Live.Get(attached,"useGravity") is true && Live.Get(attached,"mass") is float mass ?
            mass : float.NaN;
    }
}

public sealed partial class WalkerModule
{
    private bool Rider(int player,out Actor actor,out Pose pose)
    {
        pose=default;
        if (!actors.TryGetValue(player,out actor) || actor.State.Mode!=Mode.Walking || actor.State.Seat!=-1)
            return false;
        if (player==crew.Current.Me)
        {
            if (bodyOwner!=player) return false;
            pose=motor.Pose;
        }
        else
        {
            long now=crew.Current.NowMs;
            if (now-actor.LastPose is <0 or >650) return false;
            pose=actor.Remote.Sample(now);
        }
        return pose.Player==player && pose.Water==WaterMotion.Dry &&
            (pose.Support!=default || pose.Grip!=default) &&
            (pose.Support==default || pose.Grip==default || pose.Grip.Truck==pose.Support.Truck);
    }

    public bool TryRiderContact(int player,out Truck truck,out Vec world,out Vec velocity,out Vec normal)
    {
        truck=default;
        world=velocity=normal=default;
        if (!Rider(player,out _,out var pose)) return false;
        bool deck=pose.Support!=default;
        truck=deck ? pose.Support.Truck : pose.Grip.Truck;
        if (!trucks.ContainsKey(truck)) return false;
        return deck ? ResolveSupport(pose.Support,out world,out normal,out velocity) :
            ResolveGrip(pose.Grip,out world,out normal,out velocity);
    }

    internal bool Bearing(int player,out RiderBearing result)
    {
        result=default;
        if (!Rider(player,out var actor,out var pose) || !actor.Visible ||
            actor.Displayed.Player!=player || !actor.Rig.TryMassCenter(out var center,out float kg)) return false;
        Vec feet=pose.Position;
        Vec? solid=null;
        Truck truck;
        Vec point,speed;
        if (pose.Support!=default)
        {
            // Two boots on the deck and hands on its rack are one load.
            truck=pose.Support.Truck;
            if (pose.Hanging || actor.Displayed.Support.Truck!=truck ||
                !ResolveSupport(pose.Support,out point,out _,out speed)) return false;
            feet=point;
        }
        else
        {
            if (actor.Hook.HasValue || pose.Carrying || pose.Grip!=actor.Displayed.Grip ||
                actor.Displayed.Hanging!=pose.Hanging || !Resolve(pose.Grip,out var grip)) return false;
            point=grip.World;
            speed=grip.Velocity;
            truck=grip.Contact.Truck;
            if (pose.Hanging) feet=grip.Hang;
            else
            {
                if (!grip.Brace(pose)) return false;
                var shift=DeckPoint.Subtract(feet,actor.Displayed.Position);
                bool left=Plant(actor.Rig.LeftBoot.World,shift,out var a);
                bool right=Plant(actor.Rig.RightBoot.World,shift,out var b);
                if (!left && !right) return false;
                solid=left && right ? new Vec((a.X+b.X)/2,(a.Y+b.Y)/2,(a.Z+b.Z)/2) : left ? a : b;
            }
        }
        // Fixed physics can follow a moving truck between animation samples.
        // Translate the displayed skeleton once, even on a frame with several steps.
        var displacement=DeckPoint.Subtract(feet,actor.Displayed.Position);
        if (!(FootMath.DistanceSquared(displacement,default)<=2.25f)) return false;
        center=DeckPoint.Add(center,displacement);
        if (!(FootMath.DistanceSquared(feet,center)<=2.25f)) return false;
        float existing=bodyOwner==player && port is UnityFootPort unity ? unity.ProvidedMass() : 0;
        result=new(player,truck,point,speed,center,kg,existing,solid,point);
        return true;
    }

    private bool Plant(Vec boot,Vec shift,out Vec point)
    {
        point=DeckPoint.Add(boot,shift);
        if (!FootMath.Valid(point) || !ground.TryFloor(point,out var floor) ||
            !Trail.Standable(ground,point,floor) || !(MathF.Abs(point.Y-floor.Height)<=.10f)) return false;
        point=point with {Y=floor.Height};
        return true;
    }
}
