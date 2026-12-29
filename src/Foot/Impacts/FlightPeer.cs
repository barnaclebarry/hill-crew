using System;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class WalkerModule
{
    private static bool StartValid(FallStart s) =>
        s.Player>=0 && s.Id!=0 && s.Truck.NetworkId!=0 && s.Truck.Generation!=0 &&
        s.Cause is >=FallCause.Brake and <=FallCause.Bump && float.IsFinite(s.Yaw) &&
        FootMath.Valid(s.Feet) && FootMath.Valid(s.Contact) && FootMath.DistanceSquared(s.Feet,s.Contact)<=6.25f &&
        FootMath.DistanceSquared(default,s.Velocity)<=125*125 && FootMath.DistanceSquared(default,s.AngularVelocity)<=60*60;

    private static bool MotionValid(FallSample s) => s.Step is >0 and <=1000000 &&
        FootMath.Valid(s.Pelvis) && FootMath.DistanceSquared(default,s.Velocity)<=125*125 &&
        s.MaxSpeed is >=0 and <=160 && ImpactWindow.Unit(s.Up) && ImpactWindow.Unit(s.Forward) &&
        MathF.Abs(s.Up.X*s.Forward.X+s.Up.Y*s.Forward.Y+s.Up.Z*s.Forward.Z)<.05f;

    private static bool EndValid(FallRecovery e) =>
        e.Id!=0 && e.Step is >0 and <=1000000 && FootMath.Valid(e.Feet) && float.IsFinite(e.Yaw) &&
        (e.Swimming ? e.Support==default && !e.Crouched && MathF.Abs(e.SurfaceY-e.Feet.Y-FootMotor.SwimDepth)<.01f :
            e.SurfaceY==0 && (e.Support==default || DeckPoint.Plausible(e.Support)));

    // The authority has already checked the originating support on receipt.
    // A peer may receive an in-flight snapshot after the source truck despawns.
    private void BeginRemote(FallStart start)
    {
        if (start.Player==crew.Current.Me || !StartValid(start) || !actors.TryGetValue(start.Player,out var actor) ||
            actor.State.Mode!=Mode.Walking || actor.LastFall!=0 && unchecked((int)(start.Id-actor.LastFall))<=0)
            return;
        CancelFall(actor);
        try { StartFlight(actor,start,false); }
        catch (Exception e) { Report(e); }
    }

    // Corrections pumped during Frame are dispatched after Tick has already
    // drawn the peer. Coalesce that batch and publish the final bones before
    // the camera pass, without another simulation step or hand event.
    private readonly record struct RedrawFall(Actor Actor,Flight Flight,uint AuthorityStep);

    private void RedrawRemote(RedrawFall request)
    {
        var flight=request.Flight;
        if (flight.Authority.Step!=request.AuthorityStep) return;
        if (!actors.TryGetValue(flight.Start.Player,out var actor) || actor!=request.Actor ||
            !actor.Visible || actor.LastFall!=flight.Start.Id) return;
        // A terminal correction and recovery can arrive in the same batch.
        // Recovery starts on those corrected bones, a cancellation does not.
        if (actor.Fall!=flight && (actor.Fall!=null || actor.Rig.RecoveryWeight<=0)) return;
        Show(actor,publishHand:false);
    }

    private void CorrectRemote(FallSample sample)
    {
        if (!actors.TryGetValue(sample.Player,out var actor) || actor.Fall is not { Local:false } flight ||
            sample.Id!=flight.Start.Id || sample.Step<=flight.Authority.Step || !MotionValid(sample)) return;
        // Compare against the previous authority sample. Render prediction can
        // already be several steps ahead and must not discard a late update.
        if (flight.Authority.Step>0)
        {
            float limit=MathF.Min(125,2+(sample.Step-flight.Authority.Step)*.04f*160);
            if (FootMath.DistanceSquared(flight.Authority.Pelvis,sample.Pelvis)>limit*limit) return;
        }
        try
        {
            flight.Solver.Correct(sample);
            flight.Authority=sample;
            actor.LastPose=crew.Current.NowMs;
            actor.WalkFeet=sample.Pelvis;
            // The local prediction clock can be ahead of the authority.
            // Only replace the pose belonging to the same predicted step.
            if (flight.Sample.Step>0 && flight.Solver.TrySample(sample.Player,sample.Id,out var actual) &&
                actual.Player==sample.Player && actual.Id==sample.Id && actual.Step==flight.Sample.Step &&
                MotionValid(actual)) flight.Sample=actual;
            if (actor.Visible) crew.Emit(new RedrawFall(actor,flight,sample.Step));
        }
        catch (Exception e) { Report(e); }
    }

    private void EndRemote(FallRecovery end)
    {
        if (!actors.TryGetValue(end.Player,out var actor) || actor.Fall is not { Local:false } flight ||
            end.Id!=flight.Start.Id || !EndValid(end)) return;
        var last=flight.Authority;
        if (last.Step==0 || end.Step<last.Step || end.Step-last.Step>12 ||
            !end.Swimming && !last.Supported || FootMath.DistanceSquared(last.Pelvis,end.Feet)>6.25f) return;
        CompleteFall(actor,flight,end);
    }

    private void DeclineFall(FallDeclined decline)
    {
        if (!FootMath.Valid(decline.LastAccepted) ||
            !actors.TryGetValue(decline.Player,out var actor) || actor.Fall is not Flight flight ||
            flight.Start.Id!=decline.Id) return;
        if (flight.Local)
        {
            flight.Declined??=decline.LastAccepted;
            return;
        }
        // The authority retired an already broadcast flight. Hold the last
        // accepted root until the rider resumes sending ordinary poses.
        CancelFall(actor);
        var stopped=new Pose(decline.Player,decline.LastAccepted,flight.Start.Yaw,0,actor.Hook.HasValue);
        actor.Remote.Start(stopped);
        actor.WalkFeet=decline.LastAccepted;
        actor.Displayed=stopped;
        actor.LastPose=crew.Current.NowMs;
    }
}
