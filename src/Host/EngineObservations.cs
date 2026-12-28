#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

// On builds where a proxy keeps its old engine bit after receiving a stock
// toggle, the simulation owner still observes both transitions. Display its
// fresh observation and leave the native ignition/input path untouched.
internal sealed partial class TruckIgnition
{
    // Changes still leave on the first observation. One idle update per second
    // leaves room for movement, remote inputs and footsteps on the reliable link.
    private const long PollMs=125, RefreshMs=1000, LifetimeMs=1500;
    private readonly Dictionary<Truck,(EngineReading value,long at)> readings=new();
    private readonly Dictionary<Truck,long> nextSample=new();
    private uint sample;

    private void Observe(TruckView view)
    {
        var frame=bus.Current;
        if(!frame.IsHost || frame.NowMs<nextSample.GetValueOrDefault(view.Truck)) return;
        nextSample[view.Truck]=frame.NowMs+PollMs;
        try
        {
            if(!Read(view.Truck,out _,out _,out bool on,out bool starting,out _,authority:true)) return;
            if(readings.TryGetValue(view.Truck,out var last) && frame.NowMs-last.at<RefreshMs &&
                last.value.Started==on && last.value.Starting==starting) return;
            if(++sample==0) ++sample;
            var status=new EngineReading(view.Truck,sample,on,starting);
            readings[view.Truck]=(status,frame.NowMs);
            bus.Emit(status);
        }
        catch(Exception) { /* Stale or disappearing components simply expire. */ }
    }

    private void Receive(EngineReading value)
    {
        var frame=bus.Current;
        if(frame.IsHost || value.Serial==0 || value.Truck.Generation==0 || value.Truck.NetworkId==0 ||
            bus.FindTruck(value.Truck)==null || readings.TryGetValue(value.Truck,out var prior) &&
            unchecked((int)(value.Serial-prior.value.Serial))<=0) return;
        readings[value.Truck]=(value,frame.NowMs);
    }

    internal EngineReading? Latest(Truck truck)
    {
        if(!readings.TryGetValue(truck,out var row) || bus.FindTruck(truck)==null ||
            bus.Current.NowMs-row.at is <0 or >LifetimeMs) return null;
        return row.value;
    }

    internal EngineReading? Find(uint networkId)
    {
        EngineReading? current=null;
        foreach(var key in readings.Keys)
            if(key.NetworkId==networkId && Latest(key) is { } row)
            {
                if(current.HasValue) return null;
                current=row;
            }
        return current;
    }

    internal string? Label(Truck truck) => Latest(truck) is { } row
        ? row.Starting ? "starting" : row.Started ? "running" : "off"
        : null;

    private bool Effective(Truck truck,ref bool on,ref bool starting)
    {
        if(bus.Current.IsHost) return true;
        if(Latest(truck) is not { } value) return false;
        on=value.Started;
        starting=value.Starting;
        return true;
    }
}
