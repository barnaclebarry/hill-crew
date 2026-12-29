#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Net;

public delegate bool FallContact(Truck truck,Vec local,out Vec point,out Vec velocity,out Vec angular);

public sealed partial class NetworkModule
{
    private FallContact? resolveImpact;
    private Func<FallRecovery,bool>? verifyLanding;

    public void SetImpacts(FallContact? resolve,Func<FallRecovery,bool>? verify)
    {
        resolveImpact=resolve;
        verifyLanding=verify;
        if (authority==null) return;
        authority.ResolveImpact=resolve;
        authority.VerifyLanding=verify;
    }

    private void BindOutdoors()
    {
        // The foot module also consumes the same events on observing peers.
        // Publish only the local solver's own events, with no self echo.
        subscriptions.Add(crew.On<FallStart>(v=>LocalFall(v.Player,v)));
        subscriptions.Add(crew.On<FallSample>(v=>LocalFall(v.Player,v)));
        subscriptions.Add(crew.On<FallRecovery>(v=>LocalFall(v.Player,v)));
        subscriptions.Add(crew.On<Wear>(LocalActivity));
        subscriptions.Add(crew.On<WheelSpray>(LocalActivity));
    }

    private void LocalFall(int actor,object value)
    {
        if (!started || actor!=me) return;
        if (value is FallStart or FallRecovery) lastPose=null;
        if (host) authority!.Fall(me,value);
        else if (Paired(hostId)) Send(hostId,value);
    }
}

internal sealed partial class CrewAuthority
{
    internal FallContact? ResolveImpact { get; set; }
    internal Func<FallRecovery,bool>? VerifyLanding { get; set; }

    private readonly record struct ContactFrame(long At,Truck Truck,Vec Local,Vec World,Vec Velocity,Vec Angular);
    private sealed class Tumble
    {
        internal FallStart Start;
        internal FallSample Sample;
        internal uint QuietStep;
        internal long Started;
    }

    private readonly Dictionary<int,Tumble> falling=new();
    private readonly Dictionary<int,uint> fallIds=new();
    private readonly Dictionary<int,Queue<ContactFrame>> contacts=new();

    private static (Truck Truck,Vec Local) Anchor(Pose pose)
    {
        if (pose.Water!=WaterMotion.Dry || pose.Support==default && !pose.Hanging) return default;
        return pose.Grip!=default ? (pose.Grip.Truck,pose.Grip.LocalPoint) :
            (pose.Support.Truck,pose.Support.LocalPoint);
    }

    private void SampleContact(Pose pose)
    {
        var (key,local)=Anchor(pose);
        if (key==default || !trucks.TryGetValue(key,out var car) || ResolveImpact==null)
        {
            contacts.Remove(pose.Player);
            return;
        }
        if (!contacts.TryGetValue(pose.Player,out var queue))
            contacts[pose.Player]=queue=new();
        while (queue.Count>0 && (time-queue.Peek().At>400 || queue.Peek().Truck!=key || queue.Count>=32))
            queue.Dequeue();
        if (!ResolveImpact(key,local,out var point,out var speed,out var spin) ||
            !Near(point,car.Position,10) || !Near(speed,default,100) || !Near(spin,default,40)) return;
        queue.Enqueue(new(time,key,local,point,speed,spin));
    }

    private void RefreshContacts()
    {
        if (ResolveImpact==null) return;
        foreach (var p in poses.Values)
            if (p.Support!=default || p.Hanging) SampleContact(p);
    }

    // The roll, brake or impact may already have changed the latest chassis
    // velocity. Compare position AND velocity with the same recent instant,
    // always on the original approved contact. Never accept a client impulse.
    private bool MatchesChassis(Pose last,long sampledAt,FallStart f)
    {
        var (key,local)=Anchor(last);
        if (key==default || key!=f.Truck || !trucks.ContainsKey(key)) return false;
        SampleContact(last);
        if (!contacts.TryGetValue(last.Player,out var history)) return false;
        bool nearby=Near(f.Feet,last.Position,3.5f);
        ContactFrame? origin=null;
        foreach(var frame in history)
        {
            if (frame.Truck!=key || time-frame.At>400 || !Near(frame.Local,local,.8f)) continue;
            if (frame.At==sampledAt && frame.Local==local) origin=frame;
            if (!Near(f.Contact,frame.World,1.5f) || !Near(f.Velocity,frame.Velocity,5) ||
                !Near(f.AngularVelocity,frame.Angular,4)) continue;
            if (nearby || origin is ContactFrame first && time-first.At<=300 &&
                FollowedContact(last,first,frame,f)) return true;
        }
        return false;
    }

    // One missing 10 Hz pose can leave a rider several metres behind
    // the launch in world space. Credit only the travel of the *same*
    // contact observed at both ends, with a tighter body-relative check.
    private static bool FollowedContact(Pose last,ContactFrame first,ContactFrame end,FallStart release)
    {
        long span=end.At-first.At;
        if (span is <=0 or >250 || first.Truck!=end.Truck || first.Local!=end.Local ||
            !Near(release.Contact,end.World,.20f) || !Near(release.Velocity,end.Velocity,1) ||
            !Near(release.AngularVelocity,end.Angular,1)) return false;
        var travel=World(end.World)-World(first.World);
        var integrated=(World(first.Velocity)+World(end.Velocity))*(.0005f*span);
        var before=World(last.Position)-World(first.World);
        var after=World(release.Feet)-World(end.World);
        if (!(Vector3.Distance(travel,integrated)<=.50f && Vector3.Distance(before,after)<=.24f)) return false;
        var reported=World(release.Feet)-World(release.Contact);
        // A braced hand on foot is never a moving suspension.
        if (!last.Hanging) return last.Support!=default && last.Grip==default &&
            before.Length()<=.24f && after.Length()<=.24f && reported.Length()<=.24f;
        static bool Hung(Vector3 v) => -v.Y is >=1.66f and <=1.88f &&
            MathF.Sqrt(v.X*v.X+v.Z*v.Z) is >=.21f and <=.48f;
        return Hung(before) && Hung(after) && Hung(reported);
    }

    internal bool Fall(int player,object value)
    {
        if (!members.TryGetValue(player,out var actor) || actor.Mode!=Mode.Walking) return false;
        switch(value)
        {
            case FallStart f when f.Player==player && f.Id!=0:
                if (falling.ContainsKey(player) || fallIds.TryGetValue(player,out var old) &&
                    unchecked((int)(f.Id-old))<=0) return false;
                fallIds[player]=f.Id;
                if (!poses.TryGetValue(player,out var last) || !travel.TryGetValue(player,out var move) ||
                    time-move.time>800 || f.Cause is < FallCause.Brake or > FallCause.Bump ||
                    !float.IsFinite(f.Yaw) || !Near(f.Feet,f.Contact,2.5f) ||
                    !Near(f.Velocity,default,125) || !Near(f.AngularVelocity,default,60) ||
                    !MatchesChassis(last,move.time,f))
                {
                    send(player,new FallDeclined(player,f.Id,actor.Position));
                    return false;
                }
                falling[player]=new Tumble{Start=f,Started=time};
                contacts.Remove(player);
                poses.Remove(player);
                carriedSpeed.Remove(player);
                swimBudget.Remove(player);
                if (pushes.TryGetValue(player,out var push)) EndPush(player,push.push.Value.Truck);
                EndLight(player);
                foreach (var stroke in strokes.ToArray())
                    if (stroke.Value.control.Operator==player) Revoke(stroke.Key);
                send(null,f);
                return true;
            case FallSample m when m.Player==player && falling.TryGetValue(player,out var tumble) && m.Id==tumble.Start.Id:
                var prior=tumble.Sample;
                if (m.Step is 0 or >1000000 || m.Step<=prior.Step || !(m.MaxSpeed is >=0 and <=160) ||
                    !Near(m.Velocity,default,125) || !Unit(m.Up) || !Unit(m.Forward) ||
                    MathF.Abs(Vector3.Dot(World(m.Up),World(m.Forward)))>=.05f ||
                    m.Step>(time-tumble.Started+500)*.13f) return false;
                var origin=prior.Step>0 ? prior.Pelvis : tumble.Start.Feet;
                float speed=Math.Max(m.MaxSpeed,prior.Step>0 ? prior.MaxSpeed : World(tumble.Start.Velocity).Length());
                if (!Near(origin,m.Pelvis,MathF.Min(125,2+(m.Step-prior.Step)*.04f*speed))) return false;
                bool quiet=m.Supported && m.MaxSpeed<=1.4f && Near(m.Velocity,default,.75f);
                if (!quiet || tumble.QuietStep==0) tumble.QuietStep=quiet ? m.Step : 0;
                tumble.Sample=m;
                members[player]=actor with { Position=m.Pelvis };
                if (carries.TryGetValue(player,out var hold) && !InRange(player,hold.Intent.Truck)) Drop(player);
                send(null,m);
                return true;
            case FallRecovery end when end.Player==player && falling.TryGetValue(player,out var flight) && end.Id==flight.Start.Id:
                var lastBody=flight.Sample;
                // First and last samples are ordered. The rider requires .35s
                // of actual quiet. A second check here allows one 10 Hz sample
                // of quantization and requires independently resolved support.
                if (lastBody.Step==0 || end.Step<lastBody.Step || end.Step-lastBody.Step>12 ||
                    end.Step>1000000 || !Near(lastBody.Pelvis,end.Feet,2.5f) || !float.IsFinite(end.Yaw) ||
                    !float.IsFinite(end.SurfaceY) || end.Swimming && (end.Support!=default || end.Crouched) ||
                    !end.Swimming && (end.SurfaceY!=0 || !lastBody.Supported || flight.QuietStep==0 ||
                        lastBody.Step-flight.QuietStep<10 || lastBody.Step<18) ||
                    end.Support!=default && (!trucks.ContainsKey(end.Support.Truck) || !Unit(end.Support.LocalNormal) ||
                        !Near(end.Support.LocalPoint,default,6)) || VerifyLanding?.Invoke(end)!=true)
                {
                    falling.Remove(player);
                    travel[player]=(time,3);
                    send(null,new FallDeclined(player,end.Id,actor.Position));
                    return false;
                }
                falling.Remove(player);
                members[player]=actor with { Position=end.Feet };
                travel[player]=(time,3);
                poses[player]=new Pose(player,end.Feet,end.Yaw,0,carries.ContainsKey(player))
                {
                    Crouched=end.Crouched,Support=end.Support,
                    Water=end.Swimming ? WaterMotion.Swimming : WaterMotion.Dry,SurfaceY=end.SurfaceY
                };
                if (end.Swimming) swimBudget[player]=(time,.55f);
                send(null,end);
                return true;
            default: return false;
        }
    }

    private void SnapshotFalls(int player)
    {
        foreach(var flight in falling.Values)
        {
            send(player,flight.Start);
            if(flight.Sample.Step>0) send(player,flight.Sample);
        }
    }
}
