using System;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class WalkerModule
{
    private sealed class Flight
    {
        internal readonly IFallRig Solver;
        internal readonly FallStart Start;
        internal readonly bool Local;
        internal Vec? Declined;
        internal float Quiet,SinceSend;
        internal uint LastSent;
        internal FallSample Sample,Authority;
        internal bool Warned;
        internal Flight(IFallRig solver,FallStart start,bool local)
        {
            Solver=solver;
            Start=start;
            Local=local;
        }
    }

    private readonly ImpactWindow impacts=new();
    private double? lastPhysics;
    private uint nextFall;
    public IFallRig FallRig { get; set; }
    public bool Fallen => crew!=null && actors.TryGetValue(crew.Current.Me,out var self) && self.Fall!=null;
    public ImpactReading LastImpact { get; private set; }
    public ImpactReading? Trigger { get; private set; }
    public FallSample? Falling(int player) =>
        actors.TryGetValue(player,out var actor) && actor.Fall is { Sample.Step: >0 } flight ? flight.Sample : null;

    private void ResetImpulse()
    {
        impacts.Clear();
        LastImpact=default;
    }

    // Read before the deck follower can release an overturned support and
    // before applying this step's rider weight. No render-frame integration.
    public void FixedImpact(double fixedTime)
    {
        if (crew==null || !double.IsFinite(fixedTime) || fixedTime<=lastPhysics) return;
        float dt=(float)(fixedTime-(lastPhysics??fixedTime));
        lastPhysics=fixedTime;
        if (dt>0 && dt<=.1f)
        {
            foreach (var actor in actors.Values)
            {
                if (actor.Fall is not Flight fall) continue;
                try { Simulate(actor,fall,dt); }
                catch (Exception e) { fall.Quiet=0; Report(e); }
            }
        }
        else foreach (var actor in actors.Values)
            if (actor.Fall!=null) actor.Fall.Quiet=0;

        if (FallRig==null || bodyOwner!=crew.Current.Me || !actors.TryGetValue(crew.Current.Me,out var rider) ||
            rider.Fall!=null || rider.State.Mode!=Mode.Walking || ground is not IImpactProbe sensor ||
            motor.Pose.Support==default && motor.Pose.Grip==default)
        { ResetImpulse(); return; }
        try
        {
            var pose=motor.Pose;
            var (truck,local)=pose.Grip!=default ? (pose.Grip.Truck,pose.Grip.LocalPoint) :
                (pose.Support.Truck,pose.Support.LocalPoint);
            if (!trucks.ContainsKey(truck) || !sensor.ReadImpact(truck,local,out var raw) ||
                raw.Truck!=truck || raw.Local!=local)
            { ResetImpulse(); return; }
            bool thrown=impacts.Test(fixedTime,raw,pose,out var reading,out var launch);
            LastImpact=reading;
            if (!thrown) return;
            if (++nextFall==0) nextFall++;
            var start=new FallStart(pose.Player,nextFall,truck,reading.Cause,pose.Position,pose.Yaw,
                launch.Contact,launch.Velocity,launch.Angular);
            if (!StartValid(start) || !StartFlight(rider,start,true)) return;
            Trigger=reading;
            // DropGrip(false) and LoseDeck() retire contacts without another
            // velocity transfer. The solver already owns the measured inertia.
            ReleaseBody();
            blockSprint=blockJump=true;
            crew.Emit(start);
        }
        catch (Exception e) { ResetImpulse(); Report(e); }
    }

    private bool StartFlight(Actor actor,FallStart start,bool local)
    {
        var release=new Pose(start.Player,start.Feet,start.Yaw,0,actor.Hook.HasValue);
        if (!local && actor.Rig.Seated) actor.Rig.Walk(release,.02f);
        if (FallRig==null || !FallRig.Begin(start)) return false;
        if (!local) actor.Remote.Start(release);
        actor.LastFall=start.Id;
        actor.Fall=new Flight(FallRig,start,local);
        actor.LastPose=crew.Current.NowMs;
        actor.BedBoots=null;
        actor.Displayed=release;
        actor.WalkFeet=start.Feet;
        return true;
    }

    private void CancelFall(Actor actor)
    {
        if (actor.Fall is not Flight fall) return;
        if (fall.Local) Trigger=null;
        actor.Fall=null;
        try { fall.Solver.Cancel(actor.State.Player,fall.Start.Id); }
        catch (Exception e) { Report(e); }
    }

    private void DisplayFall(Actor actor,Frame frame)
    {
        var flight=actor.Fall;
        if (!flight.Local && frame.NowMs-actor.LastPose>3000) { Hide(actor); return; }
        if (flight.Local)
        {
            var centre=flight.Sample.Step==0 ? flight.Start.Feet with {Y=flight.Start.Feet.Y+.86f} : flight.Sample.Pelvis;
            crew.Emit(new CameraTarget(centre with {Y=centre.Y+.45f},view?.Yaw??flight.Start.Yaw));
        }
        Show(actor);
    }

    private void Simulate(Actor actor,Flight flight,float dt)
    {
        int player=actor.State.Player;
        uint id=flight.Start.Id;
        if (!flight.Solver.Step(player,id,dt) || !flight.Solver.TrySample(player,id,out var sample) ||
            sample.Id!=id || sample.Player!=player || sample.Step<=flight.Sample.Step || !MotionValid(sample))
        {
            flight.Quiet=0;
            if (flight.Local && !flight.Warned)
            {
                flight.Warned=true;
                Notify("Waiting for body contact. Ctrl+Home returns to your truck.");
            }
            return;
        }
        flight.Sample=sample;
        actor.WalkFeet=sample.Pelvis;
        if (!flight.Local) return;

        flight.SinceSend+=dt;
        bool resting=sample.Supported && sample.MaxSpeed<=1.4f &&
            FootMath.DistanceSquared(sample.Velocity,default)<=.75f*.75f;
        flight.Quiet=resting ? flight.Quiet+dt : 0;
        bool landing=Landing(flight,out var end);
        if (landing) FootMotor.BindBody(port,end.Feet,ExitSolver.BodyHeight(end.Crouched));
        // The terminal upper bound is the same fixed sample as recovery.
        // Send it even if the previous periodic correction was very recent.
        if ((landing || flight.LastSent==0 || flight.SinceSend>=.0999f) && flight.Declined==null)
        {
            flight.SinceSend=0;
            flight.LastSent=sample.Step;
            crew.Emit(sample);
        }
        if (landing)
        {
            if (actor.Fall!=flight) { port?.SetBody(false,default); return; }
            CompleteFall(actor,flight,end);
            if (flight.Declined==null) crew.Emit(end);
        }
        else if (flight.Quiet>1 && !flight.Warned)
        {
            flight.Warned=true;
            Notify("Waiting for space to get up. Ctrl+Home returns to your truck.");
        }
    }

    private void CompleteFall(Actor actor,Flight flight,FallRecovery end)
    {
        actor.Fall=null;
        actor.LastPose=crew.Current.NowMs;
        actor.WalkFeet=end.Feet;
        actor.BedBoots=null;
        // Recovery can drain from the network after this frame's walking
        // pass. Keep the get-up pose bound to the right person at once.
        // Only the next posed frame can establish a new load-bearing deck.
        actor.Displayed=new Pose(end.Player,end.Feet,end.Yaw,0,actor.Hook.HasValue)
        {
            Crouched=end.Crouched,
            Water=end.Swimming ? WaterMotion.Swimming : WaterMotion.Dry,SurfaceY=end.SurfaceY
        };
        if (flight.Local)
        {
            Trigger=null;
            motor.Land(end);
            actor.Started=true;
            actor.RetryBody=0;
            bodyOwner=end.Player;
            AcceptStance(actor,end.Crouched);
        }
        else
        {
            actor.Crouched=end.Crouched;
            actor.Remote.Start(actor.Displayed with {Support=end.Support});
        }
        try { flight.Solver.Recover(end); }
        catch (Exception e) { Report(e); }
    }
}

internal sealed partial class FootMotor
{
    internal void Land(FallRecovery end)
    {
        Start(end.Player,end.Feet,end.Yaw,end.Crouched);
        if (end.Swimming) Wet(end.SurfaceY,end.Feet,true);
        else Pose=Pose with { Support=end.Support };
    }
}
