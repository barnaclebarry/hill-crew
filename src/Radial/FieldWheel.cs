using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Host;

public sealed partial class GameSession
{
    private InstalledWheel installed;
    private CrewState wheelActor;
    private Truck? ignition;
    private string engine;
    private readonly Dictionary<WheelItem,string> unavailable=new();
    private string expectedScreen;
    private PhotoOrigin photo;

    private void EndPhoto()
    {
        photo?.Dispose();
        photo=null;
    }

    private void PlacePhoto()
    {
        if(photo!=null && !photo.Update(last)) EndPhoto();
    }
    private long screenDeadline;
    internal bool StockWheelVisible => installed?.Surface!=null;
    internal bool WheelAvailable(WheelItem action) => !unavailable.ContainsKey(action);
    public string WheelPrompt
    {
        get
        {
            var choice=Picker.Sector;
            if(choice==WheelItem.Neutral) return "Center to cancel";
            if(unavailable.TryGetValue(choice,out var why)) return $"{choice}   /   {why}";
            return choice switch
            {
                WheelItem.Ignition when ignition is Truck target => $"Ignition   /   {TruckLabel(target)}   /   {engine}",
                WheelItem.Release => "Release cable",
                WheelItem.Tools => $"Tools   /   P{world.Me} inventory",
                WheelItem.Music when wheelActor.Mode==Mode.Riding => $"Music   /   {TruckLabel(wheelActor.Current)} cabin",
                _ => choice.ToString()
            };
        }
    }

    private string EngineState(Truck truck)
    {
        if(starter!=null && !host.Bus.Current.IsHost) return starter.Label(truck);
        var vehicle=host.Bus.FindTruck(truck);
        var type=Live.TypeOf("Il2Cpp.CarIgnition");
        var value=Live.Component(vehicle,type);
        if(!Live.Alive(value) && type!=null)
        {
            var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type)??type;
            value=Live.Project(Live.Call(vehicle,"GetComponentInChildren",native),type);
        }
        if(!Live.Alive(value) || Live.Get(value,"IsEngineStarted") is not bool on) return null;
        var owner=Live.Get(value,"Object");
        if(owner!=null && (!Live.Alive(owner) || Live.Get(Live.Get(owner,"Id"),"Raw") is not uint id ||
            id!=truck.NetworkId)) return null;
        return Live.Get(value,"IsEngineStarting") is true ? "starting" : on ? "running" : "off";
    }

    private void ShowWheel(CrewState actor)
    {
        wheelActor=actor;
        unavailable.Clear();
        ignition=actor.Mode==Mode.Walking ? VehicleActions?.IgnitionTruck : null;
        engine=ignition is Truck truck ? EngineState(truck) : null;
        try { installed=InstalledWheel.Find(host.Bus,actor.Home); }
        catch(Exception) { installed=null; }
        Picker.Begin(installed?.Order);
        foreach(var item in Picker.Order)
        {
            if(installed!=null && !installed.Allowed(item)) unavailable[item]="Unavailable in game";
            else if(installed==null && item is WheelItem.Music or WheelItem.Photo or WheelItem.Compendium)
                unavailable[item]="Game menu unavailable";
        }
        if(actor.Mode!=Mode.Walking)
        {
            foreach(var item in new[]{WheelItem.Winch,WheelItem.Release,WheelItem.Tools,WheelItem.Ignition})
                unavailable[item]="Step out first";
        }
        else
        {
            if(ignition==null) unavailable[WheelItem.Ignition]="Face a nearby vehicle";
            else if(engine==null || engine=="starting")
                unavailable[WheelItem.Ignition]=engine??"Engine status unavailable";
            if(host.Bus.GetService(typeof(IPortablePort))==null) unavailable[WheelItem.Tools]="No local inventory";
            if(Swimming)
            {
                unavailable[WheelItem.Tools]="Reach ground before using tools";
                unavailable[WheelItem.Ignition]="Reach ground before using a panel";
            }
        }
        installed?.Show(WheelAvailable);
    }

    private void EndWheel()
    {
        var wheel=installed;
        installed=null;
        wheel?.Hide();
    }

    private void ChooseWheel(WheelItem choice)
    {
        var wheel=installed;
        bool direct=choice is WheelItem.Neutral or WheelItem.Back or WheelItem.Release;
        var prompt=WheelPrompt;
        bool allowed=WheelAvailable(choice) && self is CrewState actor &&
            actor.Mode==wheelActor.Mode && actor.Current==wheelActor.Current && actor.Home==wheelActor.Home &&
            actor.Seat==wheelActor.Seat && actor.Player==world.Me;
        EndWheel();
        if(!allowed || !direct && wheel!=null && !wheel.Current(choice))
        {
            CloseMenu();
            Inform(!allowed ? prompt : "The game menu changed. Open it again.");
            return;
        }
        if(choice==WheelItem.Winch) { OpenWinch(); return; }
        CloseMenu();
        switch(choice)
        {
            case WheelItem.Release: ReleaseLine(); break;
            case WheelItem.Tools: Pulse(ActionKind.Plant); break;
            case WheelItem.Camera:
                host.Bus.Emit(new ViewInput(true,false,true) { AllowCursor=!Scripted });
                break;
            case WheelItem.Map: ToggleMap(wheelActor); break;
            case WheelItem.Ignition:
                if(ignition is Truck truck && VehicleActions?.IgnitionTruck==truck && engine!=null &&
                    EngineState(truck)==engine) host.Bus.Emit(new IgnitionRequest(truck));
                else Inform("Vehicle or engine changed. Aim and choose again.");
                break;
            case WheelItem.Photo:
            case WheelItem.Music:
            case WheelItem.Compendium:
                var camera=choice==WheelItem.Photo ? PhotoOrigin.Capture(wheelActor.Mode==Mode.Riding ?
                    Live.Get(host.Bus.FindTruck(wheelActor.Current),"transform") : null,last) : null;
                if(wheel?.Perform(choice)!=true) { Inform($"{choice} unavailable here."); break; }
                if(camera!=null)
                {
                    EndPhoto();
                    photo=camera;
                    PlacePhoto();
                }
                expectedScreen=choice==WheelItem.Photo ? "StatePhotoModeMenu" : $"State{choice}Menu";
                screenDeadline=last+1500;
                break;
        }
    }

    private void ObserveScreen()
    {
        if(expectedScreen==null) return;
        var state=InstalledWheel.State();
        // The co-op wheel can open the stock animal camera instead of the
        // free photo editor. Both are legitimate results of Photo alone.
        if(Live.Project(state,Live.TypeOf("Il2Cpp."+expectedScreen))!=null ||
            expectedScreen=="StatePhotoModeMenu" && Live.Project(state,Live.TypeOf("Il2Cpp.StatePolaroidModeMenu"))!=null)
            expectedScreen=null;
        else if(last>=screenDeadline)
        {
            expectedScreen=null;
            Inform("The game did not open that screen.");
        }
    }
}
