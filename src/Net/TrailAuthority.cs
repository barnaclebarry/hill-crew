#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Net;

internal sealed partial class CrewAuthority
{
    // Cabin notifications only. All actual progress originates in the game.
    // Never call a reward, profile or completion method from a network message.
    private sealed record Attempt(TrailState Latest,long At,bool Retired=false)
    {
        internal bool Active => !Retired && Latest.Value.Step is not (TrailStep.Finish or TrailStep.Abandon);
    }
    private readonly Dictionary<Truck,Attempt> attempts=new();

    private bool ObserveTrail(CrewState actor,TrailSignal signal,long now)
    {
        var key=signal.Truck;
        if(actor.Mode!=Mode.Driving || actor.Current!=key || !trucks.TryGetValue(key,out var car) ||
            car.Driver!=actor.Player || signal.Trail==0 || signal.Attempt==0 || signal.Step>TrailStep.Progress ||
            signal.Count is <1 or >4096 || signal.Index<0 || signal.Index>signal.Count ||
            signal.ElapsedMs is <0 or >86400000) return false;
        attempts.TryGetValue(key,out var before);
        if(signal.Step is TrailStep.Start or TrailStep.Restart)
        {
            if(before!=null && before.Latest.Value.Attempt>=signal.Attempt) return false;
        }
        else
        {
            if(before==null || !before.Active) return false;
            var old=before.Latest.Value;
            if(old.Trail!=signal.Trail || old.Attempt!=signal.Attempt || old.Count!=signal.Count ||
                signal.Index<old.Index || signal.ElapsedMs<old.ElapsedMs ||
                signal.Step==TrailStep.Progress && (now-before.At<400 || signal.ElapsedMs==old.ElapsedMs) ||
                signal.Step==TrailStep.Waypoint && signal.Index==old.Index) return false;
        }
        var state=new TrailState(actor.Player,NextActivity(),signal,false);
        attempts[key]=new(state,now);
        PublishTrail(state);
        return true;
    }

    private void PublishTrail(TrailState state)
    {
        foreach(var member in members.Values)
            if(member.Mode is Mode.Driving or Mode.Riding && member.Current==state.Value.Truck)
                send(member.Player,state);
    }

    private void ShowTrail(CrewState rider)
    {
        // Match the cabin HUD's 3.5 s freshness window. Joining a quiet
        // cabin must not turn a stale start into a fresh observation.
        if(rider.Mode is Mode.Driving or Mode.Riding &&
            attempts.TryGetValue(rider.Current,out var entry) && entry.Active && time-entry.At is >=0 and <=3500)
            send(rider.Player,entry.Latest with {Snapshot=true});
    }

    private void EndTrail(Truck key)
    {
        if(!attempts.TryGetValue(key,out var entry) || !entry.Active) return;
        // Everyone also receives the seat transition. Retire the local
        // roster without claiming the game has abandoned the challenge.
        attempts[key]=entry with {Retired=true};
    }
}
