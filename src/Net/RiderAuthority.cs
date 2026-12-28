#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

public delegate bool GripLookup(GripContact grip,out Vec world,out Vec normal,out Vec velocity);

public sealed partial class NetworkModule
{
    private GripLookup? grip;
    private Func<GripContact,bool>? canBeginRoofGrip;
    private Func<Truck,int>? capacity;
    private Func<RideContact,bool>? bedSurface;
    public void SetRiders(Func<Truck,int>? seats, GripLookup? holds, Func<RideContact,bool>? bed,
        Func<GripContact,bool>? beginRoofGrip=null)
    {
        capacity=seats;
        grip=holds;
        canBeginRoofGrip=beginRoofGrip;
        bedSurface=bed;
        if(authority==null) return;
        authority.CabinCapacity=seats;
        authority.ResolveGrip=holds;
        authority.CanBeginRoofGrip=beginRoofGrip;
        authority.BedSurface=bed;
    }
}

internal sealed partial class CrewAuthority
{
    internal Func<Truck,int>? CabinCapacity {get;set;}
    internal GripLookup? ResolveGrip {get;set;}
    internal Func<GripContact,bool>? CanBeginRoofGrip {get;set;}
    internal Func<RideContact,bool>? BedSurface {get;set;}
    private readonly Dictionary<int,(BrakeHold Lever,long Until)> brakes=new();
    private readonly Dictionary<int,uint> leverWatermark=new();

    // The original two-seat fixtures have no vehicle geometry. A measured
    // cabin must positively identify both rear slots to use either.
    private bool PassengerSlot(Truck truck,int seat)
    {
        int count=CabinCapacity?.Invoke(truck) ?? 2;
        return count is 2 or 4 && seat>0 && seat<count;
    }

    private void TellCabin(int player,BrakeHold hold)
    {
        if(!trucks.TryGetValue(hold.Truck,out var truck)) return;
        var next=new BrakeState(player,hold);
        send(truck.Driver,next);
        foreach(var s in members.Values)
            if(s.Mode==Mode.Riding && s.Current==hold.Truck && s.Player!=truck.Driver)
                send(s.Player,next);
    }

    private bool PassengerBrake(CrewState actor,BrakeHold input,long now)
    {
        if(actor.Mode!=Mode.Riding || actor.Current!=input.Truck || actor.Seat!=input.Seat ||
            actor.Home==input.Truck || !trucks.ContainsKey(input.Truck) || !PassengerSlot(input.Truck,input.Seat) ||
            input.Sequence==0 || leverWatermark.TryGetValue(actor.Player,out uint old) &&
            unchecked((int)(input.Sequence-old))<=0) return false;
        leverWatermark[actor.Player]=input.Sequence;
        // Input and authoritative publications have distinct sequence spaces
        // so an expired hold can retire even when its key-up was lost.
        var state=input with {Sequence=NextActivity()};
        if(input.Held) brakes[actor.Player]=(state,now+350);
        else brakes.Remove(actor.Player);
        TellCabin(actor.Player,state);
        return true;
    }

    private void ReleaseBrake(int player)
    {
        if(!brakes.Remove(player,out var previous)) return;
        TellCabin(player,previous.Lever with {Sequence=NextActivity(),Held=false});
    }

    private void ExpireBrakes()
    {
        if(brakes.Count==0) return;
        foreach(var (id,current) in brakes.ToArray())
            if(time>=current.Until || !members.TryGetValue(id,out var actor) ||
                actor.Mode!=Mode.Riding || actor.Current!=current.Lever.Truck || actor.Seat!=current.Lever.Seat ||
                !PassengerSlot(actor.Current,actor.Seat))
                ReleaseBrake(id);
    }

    private void RetireBrakes(int player,Truck truck)
    {
        ReleaseBrake(player);
        leverWatermark.Remove(player);
        foreach(var pair in brakes.ToArray())
            if(pair.Value.Lever.Truck==truck) ReleaseBrake(pair.Key);
    }
}
