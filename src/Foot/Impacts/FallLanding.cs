using System;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class WalkerModule
{
    // Use the stopped rider's current pelvis. A roof, bed or river can be
    // the first real landing; the original vehicle and exit stay irrelevant.
    private bool Landing(Flight flight,out FallRecovery result)
    {
        result=default;
        var sample=flight.Sample;
        var p=sample.Pelvis;
        float yaw=view?.Yaw ?? flight.Start.Yaw;
        var attempt=new FallRecovery(sample.Player,sample.Id,sample.Step,p,yaw,false);
        if (sample.Velocity.Y<=0 && TryWaterSurface(p,out var water) && p.Y<=water &&
            water-p.Y<=FootMotor.SwimDepth+1)
        {
            var swim=attempt with {Feet=p with {Y=water-FootMotor.SwimDepth},Swimming=true,SurfaceY=water};
            if (VerifyFallLanding(swim)) { result=swim; return true; }
        }
        if (flight.Quiet<.35f) return false;

        // A correction can prefer a *nearby* approved point. Never snap
        // across a wall, back to a lost support, or to the home vehicle.
        if (flight.Declined is Vec prior && FootMath.DistanceSquared(prior,p)>4 &&
            FootMath.DistanceSquared(prior,p)<=6.25f && At(prior,attempt,out var earlier) &&
            ClearReturn(p,earlier)) { result=earlier; return true; }
        if (At(p,attempt,out result)) return true;
        for (int i=0;i<8;i++)
        {
            var beside=FootMath.Offset(p,i*45,0,0,.22f);
            if (At(beside,attempt,out var side) && ClearReturn(p,side)) { result=side; return true; }
        }
        return false;
    }

    private bool ClearReturn(Vec origin,FallRecovery end)
    {
        var start=origin with {Y=end.Feet.Y};
        var travel=DeckPoint.Subtract(end.Feet,start);
        float distance=MathF.Sqrt(FootMath.DistanceSquared(default,travel));
        int steps=(int)MathF.Ceiling(distance/.075f);
        for (int i=1;i<steps;i++)
        {
            float fraction=i/(float)steps;
            var p=new Vec(start.X+travel.X*fraction,start.Y,start.Z+travel.Z*fraction);
            if (!trail.CanStand(p,ExitSolver.Radius,ExitSolver.BodyHeight(end.Crouched))) return false;
        }
        return true;
    }

    private bool At(Vec test,FallRecovery attempt,out FallRecovery landing)
    {
        landing=default;
        if (!trail.TryFloor(test,out var floor) || attempt.Feet.Y-floor.Height is < -.04f or >1.30f)
            return false;
        var feet=test with { Y=floor.Height };
        if (!(FootMath.DistanceSquared(attempt.Feet,feet)<=6.25f)) return false;
        var support=trail is IRideGround world && world.TryDeck(feet,out var deck) ? deck.Contact : default;
        var stand=attempt with { Feet=feet,Support=support };
        if (VerifyFallLanding(stand)) { landing=stand; return true; }
        var crouch=stand with { Crouched=true };
        if (!VerifyFallLanding(crouch)) return false;
        landing=crouch;
        return true;
    }

    // Called independently by the local simulation and the authority.
    public bool VerifyFallLanding(FallRecovery end)
    {
        if (trail==null || !EndValid(end)) return false;
        try
        {
            var feet=end.Feet;
            if (!Unoccupied(feet,end.Player) ||
                !trail.CanStand(feet,ExitSolver.Radius,ExitSolver.BodyHeight(end.Crouched))) return false;
            if (end.Swimming)
            {
                if (!TryWaterSurface(feet,out var surface) || MathF.Abs(surface-end.SurfaceY)>.10f) return false;
                // A short ray from submerged feet could miss a shallow bed above them.
                return !trail.TryFloor(feet with { Y=surface },out var bottom) ||
                    surface-bottom.Height>=FootMotor.EnterDepth;
            }
            if (end.Crouched && TryWaterSurface(feet,out var y) && y-feet.Y>=.80f) return false;
            if (!BootsSupported(feet,out var centre) || MathF.Abs(centre.Height-feet.Y)>.09f) return false;
            const float pad=ExitSolver.Radius*.78f;
            for (int i=0;i<4;i++)
            {
                var edge=FootMath.Offset(feet,i*90,0,0,pad);
                if (!BootsSupported(edge,out var side) || MathF.Abs(side.Height-feet.Y)>ExitSolver.MaxStep)
                    return false;
            }
            if (end.Support==default)
                return ground.TryFloor(feet,out var dry) && MathF.Abs(dry.Height-feet.Y)<=.09f &&
                    (trail is not IRideGround ride || !ride.TryDeck(feet,out _));
            return ResolveSupport(end.Support,out var deck,out _,out var speed) &&
                FootMath.DistanceSquared(feet,deck)<=.01f && FootMath.DistanceSquared(speed,default)<=.75f*.75f;
        }
        catch (Exception error) { Report(error); return false; }
    }

    private bool BootsSupported(Vec at,out Floor floor)
    {
        if (!trail.TryFloor(at,out floor)) return false;
        if (floor.WaterDepth>0 && TryWaterSurface(at,out var level) &&
            MathF.Abs(level-floor.Height-floor.WaterDepth)<=.1f)
        {
            if (level-floor.Height>=FootMotor.EnterDepth) return false;
            floor=floor with { WaterDepth=0 };
        }
        return ExitSolver.Walkable(floor);
    }
}
