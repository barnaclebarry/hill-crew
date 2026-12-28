#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Seats;

public sealed partial class SeatModule
{
    private const int BrakeLeaseMs=350;
    private readonly Dictionary<int,(BrakeHold Value,long Seen)> levers=new();

    private bool ValidRider(int player,Truck truck,int seat) =>
        seat is >=1 and <=3 && actors.TryGetValue(player,out var state) && state.Mode==Mode.Riding &&
        state.Current==truck && state.Seat==seat && state.Home!=truck &&
        trucks.TryGetValue(state.Home,out var home) && home.Driver==player &&
        trucks.TryGetValue(truck,out var occupied) && occupied.Driver!=player;

    private void ReceiveBrake(BrakeState state)
    {
        var hold=state.Value;
        if(hold.Sequence==0 || !ValidRider(state.Player,hold.Truck,hold.Seat)) return;
        if(levers.TryGetValue(state.Player,out var previous) &&
            unchecked((int)(hold.Sequence-previous.Value.Sequence))<=0) return;
        levers[state.Player]=(hold,bus.Current.NowMs);
    }

    private bool Active(int player,Truck truck,long now)
    {
        if(!levers.TryGetValue(player,out var entry) || entry.Value.Truck!=truck ||
            !entry.Value.Held || now-entry.Seen is <0 or >=BrakeLeaseMs) return false;
        return ValidRider(player,truck,entry.Value.Seat);
    }

    private void EndPassenger(int player)
    {
        if(levers.TryGetValue(player,out var last))
            levers[player]=(last.Value with {Held=false},last.Seen);
    }

    public string BrakeSources
    {
        get
        {
            if(!Local(out var actor) || actor.Mode==Mode.Walking) return "";
            string line="";
            foreach(var player in levers.Keys)
                if(Active(player,actor.Current,bus.Current.NowMs))
                    line+=(line.Length==0 ? "Handbrake   " : " + ")+"P"+player;
            return line;
        }
    }

    // Only the driver's fresh local Fusion input is passed here. Add the
    // same bit stock UpdateHandbrakeInput uses. Never clear a bit, mutate
    // the original button object, change the latch, or touch another axis.
    public bool MergePassengerBrake(Truck truck,object input,long now)
    {
        if(disposed || !Local(out var owner) || owner.Home!=truck || owner.Current!=truck ||
            owner.Mode!=Mode.Driving || owner.Seat!=0 || !trucks.TryGetValue(truck,out var car) ||
            car.Driver!=owner.Player || now<bus.Current.NowMs || now-bus.Current.NowMs>=BrakeLeaseMs) return false;
        foreach(var player in levers.Keys)
            if(Active(player,truck,now)) return AddParkingButton(input);
        return false;
    }

    private static Type? brakeType;
    private static int brakeBit;
    internal static bool AddParkingButton(object input)
    {
        if(input==null) return false;
        try
        {
            var type=input.GetType();
            if(type!=brakeType)
            {
                var actions=type.GetNestedType("VehicleButtons",BindingFlags.Public|BindingFlags.NonPublic);
                if(actions==null || !actions.IsEnum || !Enum.TryParse(actions,"ParkingBrake",out var key) ||
                    Convert.ToInt32(key) is <0 or >=32) return false;
                brakeBit=Convert.ToInt32(key);
                brakeType=type;
            }
            var buttons=Live.Get(input,"Buttons");
            if(buttons==null || !buttons.GetType().IsValueType ||
                Live.Call(buttons,"IsSet",brakeBit) is not bool already) return false;
            return already || Live.Invoke(buttons,"Set",out _,brakeBit,true) &&
                Live.Call(buttons,"IsSet",brakeBit) is true && Live.Set(input,"Buttons",buttons);
        }
        catch(Exception) { return false; }
    }
}
