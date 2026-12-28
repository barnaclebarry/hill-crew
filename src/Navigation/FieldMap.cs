using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

public sealed partial class GameSession
{
    private readonly Dictionary<int,CrewState> mapActors=new();
    private readonly Dictionary<int,(Vec Point,long At)> mapWalkers=new();
    private int mapZoom=4;
    private long nextMarks;
    internal NativeMap Inset { get; private set; }
    internal int MapRequests { get; private set; }
    internal string MapStage { get; private set; }
    public bool MapOpen=>Inset!=null;
    public string MapHint=>MapOpen ? $"{Control(LocalButton.Map)} close map   /   Scroll to zoom   {mapZoom}x" :
        $"{Control(LocalButton.Map)} map";

    private void ConnectMap(CrewBus bus)
    {
        mapActors.Clear();
        mapWalkers.Clear();
        bus.On<CrewState>(state=>
        {
            mapActors[state.Player]=state;
            if(state.Mode!=Mode.Walking) mapWalkers.Remove(state.Player);
        });
        bus.On<MemberLeft>(member=>
        {
            mapActors.Remove(member.Player);
            mapWalkers.Remove(member.Player);
        });
        bus.On<RemotePose>(pose=>mapWalkers[pose.Value.Player]=(pose.Value.Position,bus.Current.NowMs));
    }

    private void CloseMap()
    {
        Inset=null;
        nextMarks=0;
    }

    private void ToggleMap(CrewState actor)
    {
        ++MapRequests;
        if(MapOpen) { MapStage="closed"; CloseMap(); return; }
        string stage="lookup";
        try
        {
            Inset=NativeMap.Find(out stage);
            if(Inset!=null)
            {
                if(RefreshMap(actor)) return;
            }
            else MapStage=stage;
        }
        catch(Exception ex) { MapStage=(Inset==null ? stage : MapStage)+" "+ex.GetBaseException().GetType().Name; }
        CloseMap();
        Inform("World map or fog unavailable. Check the in-game map.");
    }

    private void UpdateMap(CrewState actor)
    {
        if(buttons.Press(LocalButton.Map)) { ToggleMap(actor); return; }
        if(!MapOpen) return;
        try
        {
            var scroll=Axis(Live.Get(Mouse,"scroll"),"y");
            if(float.IsFinite(scroll) && scroll!=0) mapZoom=Math.Clamp(scroll>0 ? mapZoom*2 : mapZoom/2,1,8);
            if(RefreshMap(actor)) return;
        }
        catch(Exception ex) { MapStage+=" "+ex.GetBaseException().GetType().Name; }
        CloseMap();
        Inform("World map changed. Open it again.");
    }

    private bool RefreshMap(CrewState actor)
    {
        MapStage="anchor";
        Vec position,direction;
        object Vehicle(Truck truck) => Live.Get(host.Bus.FindTruck(truck),"transform");
        if(actor.Mode==Mode.Riding)
        {
            var transform=Vehicle(actor.Current);
            if(!Live.TryPosition(Live.Get(transform,"position"),out position) ||
                !Live.TryPosition(Live.Get(transform,"forward"),out direction)) return false;
        }
        else if(actor.Mode==Mode.Walking && feet.HasValue && view.HasValue)
        {
            position=feet.Value;
            float yaw=view.Value.Yaw*MathF.PI/180;
            direction=new Vec(MathF.Sin(yaw),0,MathF.Cos(yaw));
        }
        else return false;
        MapStage="projection";
        if(!Inset.Follow(position,direction,mapZoom)) return false;
        if(last<nextMarks) { MapStage="active"; return true; }
        nextMarks=last+250;
        MapStage="symbols";
        Inset.ReadSymbols(world.Runner);
        foreach(var member in mapActors.Values)
        {
            if(member.Player==actor.Player) continue;
            if(member.Mode==Mode.Walking)
            {
                if(mapWalkers.TryGetValue(member.Player,out var walk) && last-walk.At is >=0 and <=1250)
                    Inset.Mark(walk.Point,"P"+member.Player);
            }
            else if((actor.Mode!=Mode.Riding || member.Current!=actor.Current) &&
                Live.TryPosition(Live.Get(Vehicle(member.Current),"position"),out var car))
                Inset.Mark(car,"P"+member.Player);
        }
        MapStage="active";
        return true;
    }
}
