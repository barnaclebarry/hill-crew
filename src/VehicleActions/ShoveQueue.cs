using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

// An actor press can renew the brace animation. It cannot queue another
// impulse until release. The owner applies contributions in the physics step.
internal sealed class ShoveHold
{
    private readonly ICrew bus;
    private Shove? active;
    private bool pressed;
    private long sent;

    internal ShoveHold(ICrew bus) => this.bus=bus;
    internal bool Active => active.HasValue;

    internal void Sample(bool down,Shove? contact,long now)
    {
        bool edge=down && !pressed;
        pressed=down;
        if (!down || contact is not { Active:true } current)
        {
            Release();
            return;
        }
        if (active is { } old)
        {
            if (old.Truck!=current.Truck || now-sent>=ShoveQueue.Timeout ||
                !(InteractionTarget.Distance(old.Contact,current.Contact)<=.25f))
            {
                Release();
                return;
            }
            if (now-sent<100) return;
        }
        else if (!edge) return;
        sent=now;
        active=current;
        bus.Emit(current);
    }

    internal void Release()
    {
        if (active is not { } value) return;
        active=null;
        bus.Emit(value with { Active=false });
    }
}

// A push at a body panel is a Hill Crew interaction. The stock seated key
// produced no observable impulse in the parked controls. Its strength and
// multiplier do not describe a horizontal human shove.
public readonly record struct PushSupport(float Mass,int Wheels,int Loaded,float MeanUp,
    float Compression,float Load,float Speed);

internal readonly record struct PanelProfile(float MaxImpulseNs,float MaxDeltaMps,float Cooldown)
{
    internal const float SpeedLimit=.35f;
    internal bool Valid => MaxImpulseNs is >0 and <=144 && MaxDeltaMps is >0 and <=.09f && Cooldown>=.75f &&
        float.IsFinite(Cooldown);

    internal float Limit(PushSupport ground)
    {
        if (!Valid || !(ground.Mass>0) || ground.Wheels is <2 or >24 ||
            ground.Loaded<2 || ground.Loaded>ground.Wheels || !(ground.MeanUp is >=.5f and <=1f) ||
            !(ground.Compression>=0 && ground.Load>0 && ground.Speed is >=0 and <SpeedLimit) ||
            !float.IsFinite(ground.Mass+ground.Compression+ground.Load)) return 0;
        // Reserve headroom for a second simultaneous human. Unity resolves
        // lateral load, grip and angular response at the real contact.
        float delta=MathF.Min(MaxDeltaMps,(SpeedLimit-ground.Speed)*.5f);
        float support=ground.MeanUp*ground.Loaded/ground.Wheels;
        return MathF.Min(MaxImpulseNs,ground.Mass*delta)*support;
    }
}

internal readonly record struct ShoveBody(float Impulse, float Cooldown, Vec Contact, Vec Direction)
{
    internal PushSupport Support { get;init; } = default;
    internal static bool DirectionAt(Pose actor,Panel panel,out Vec direction)
    {
        direction=default;
        Vec at=panel.Contact, normal=panel.Normal, feet=actor.Position;
        float x=at.X-feet.X, y=at.Y-feet.Y, z=at.Z-feet.Z;
        float gap=MathF.Sqrt(x*x+z*z);
        // The arms must push against a body other than the one beneath
        // the boots. Recheck both when offering H and on the physics owner.
        if (actor.Support.Truck==panel.Vehicle.Truck || actor.Water==WaterMotion.Swimming ||
            actor.Carrying || !panel.Nearby(feet) || !(gap>=.30f && gap<=.90f) ||
            !(y>=(actor.Crouched ? .45f : .55f) && y<=(actor.Crouched ? 1.16f : 1.66f)) ||
            !(MathF.Abs(normal.Y)<=.72f) || !(MathF.Abs(panel.Vehicle.SpeedMps)<=.35f) ||
            !(MathF.Abs(actor.SpeedMps)<=.35f)) return false;
        // Pushing a side panel from an oblique angle can turn the vehicle,
        // but a glancing ray or a hand resting on its roof cannot pull it.
        if (!((normal.X*x+normal.Z*z)/gap<=-.45f)) return false;
        direction=new Vec(x/gap,0,z/gap);
        return true;
    }
}

internal interface IShovePort
{
    bool Contact(ShoveApplied message, out ShoveBody body);
    bool Apply(ShoveApplied message, ShoveBody body, double step);
}

internal sealed class ShoveQueue
{
    internal const long Timeout=350;
    private sealed class Brace
    {
        internal ShoveApplied Message;
        internal long Expires;
        internal bool Queued;
    }
    private readonly IShovePort port;
    private readonly Dictionary<int,Brace> presses=new();
    private readonly Dictionary<(int,Truck),double> cooldown=new();

    internal ShoveQueue(IShovePort port) => this.port=port;

    internal void Observe(ShoveApplied next,long now)
    {
        if (next.Player<=0 || next.Sequence==0 || next.Value.Truck.Generation==0) return;
        if (!presses.TryGetValue(next.Player,out var active))
            presses.Add(next.Player,active=new Brace());
        var old=active.Message;
        if (next.Sequence<old.Sequence) return;
        if (next.Sequence==old.Sequence)
        {
            if (!old.Value.Active || now>=active.Expires || old.Value.Truck!=next.Value.Truck ||
                !next.Value.Active || !(InteractionTarget.Distance(old.Value.Contact,next.Value.Contact)<=.25f))
            {
                End(active);
                return;
            }
        }
        else active.Queued=next.Value.Active;
        active.Message=next;
        active.Expires=now+Timeout;
    }

    private static void End(Brace active)
    {
        active.Queued=false;
        active.Message=active.Message with { Value=active.Message.Value with { Active=false } };
    }

    internal void Step(long now,double time)
    {
        foreach (var entry in presses.Values)
        {
            if (!entry.Message.Value.Active) continue;
            if (now>=entry.Expires) { End(entry); continue; }
            if (!entry.Queued) continue;
            entry.Queued=false;
            var msg=entry.Message;
            var key=(msg.Player,msg.Value.Truck);
            if (!double.IsFinite(time) || cooldown.TryGetValue(key,out double until) && time<until) continue;
            try
            {
                if (!port.Contact(msg,out var current) || !(current.Impulse>0 && current.Cooldown>=0) ||
                    !float.IsFinite(current.Impulse+current.Cooldown) ||
                    !(InteractionTarget.Distance(current.Contact,msg.Value.Contact)<=.14f) ||
                    !(InteractionTarget.Distance(current.Direction,msg.Value.Direction)<=.15f)) continue;
                // Latch before a potentially reentrant stock callback.
                cooldown[key]=time+current.Cooldown;
                port.Apply(msg,current,time);
            }
            catch (Exception) { End(entry); }
        }
    }

    internal void Stop(int player)
    {
        if (presses.TryGetValue(player,out var active)) End(active);
    }

    internal void Lost(Truck truck)
    {
        foreach (var entry in presses.Values)
            if (entry.Message.Value.Truck==truck) End(entry);
        foreach (var key in cooldown.Keys)
            if (key.Item2==truck) cooldown.Remove(key);
    }

    internal void Reset()
    {
        presses.Clear();
        cooldown.Clear();
    }
}
