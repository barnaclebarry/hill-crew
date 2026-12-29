#nullable enable
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

internal sealed partial class CrewAuthority
{
    private readonly Dictionary<int,(Wear dyes,long at)> worn=new();
    private readonly Dictionary<(int Player,int Wheel),long> recentSpray=new();

    private bool Appearance(int player,Wear value,long now)
    {
        // Quantized channels, four updates per second plus a quiet keepalive.
        // Allow ordinary delay variation without creating an extra send loop.
        if (worn.TryGetValue(player,out var old) && now-old.at<(old.dyes==value ? 1500 : 180)) return false;
        worn[player]=(value,now);
        send(null,new WearState(player,value,false));
        return true;
    }

    private bool Spray(int player,WheelSpray value,long now)
    {
        if (!trucks.TryGetValue(value.Truck,out var truck) || truck.Driver!=player ||
            value.Wheel is <0 or >=8 || value.Kind is not (GroundKind.Mud or GroundKind.Snow or GroundKind.Sand or
                GroundKind.Dirt or GroundKind.Gravel or GroundKind.ShallowWater) ||
            !(value.Strength is >0 and <=1) || !Near(truck.Position,value.Origin,8) ||
            !Near(value.Velocity,default,75)) return false;
        var key=(player,value.Wheel);
        if (recentSpray.TryGetValue(key,out var stamp) && now-stamp<180) return false;
        recentSpray[key]=now;
        send(null,new SpraySeen(player,value,NextActivity()));
        return true;
    }

    private void ForgetOutdoor(int player)
    {
        fallIds.Remove(player);
        worn.Remove(player);
        foreach(var key in recentSpray.Keys.Where(k=>k.Player==player).ToArray()) recentSpray.Remove(key);
    }
}
