#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.V1;

namespace HillCrew.Host;

// One normal ignition input on the current truck's input owner. No network
// fields or engine state writes. A button press is not proof of a running engine.
internal sealed partial class TruckIgnition : IDisposable
{
    private readonly ICrew bus;
    private readonly List<IDisposable> listeners=new();
    private Truck target;
    private object? pending;
    private bool original;
    private long deadline;
    internal uint Sequence { get; private set; }
    internal int Sent { get; private set; }
    internal int Confirmed { get; private set; }
    internal int Refused { get; private set; }
    internal bool Waiting => pending!=null;
    internal TruckIgnition(ICrew bus)
    {
        this.bus=bus;
        listeners.Add(bus.On<Reset>(_=>{ pending=null;Sequence=0; readings.Clear(); nextSample.Clear(); }));
        listeners.Add(bus.On<EngineReading>(Receive));
        listeners.Add(bus.On<TruckView>(Observe));
        listeners.Add(bus.On<TruckLost>(lost=>{ readings.Remove(lost.Truck); nextSample.Remove(lost.Truck); if(target==lost.Truck && Waiting) Fail(); }));
        listeners.Add(bus.On<IgnitionAccepted>(Press));
        listeners.Add(bus.On<Frame>(Verify));
    }

    private bool Read(Truck key,out object? input,out object? ignition,out bool running,out bool starting,out bool blocked,bool authority=false)
    {
        input=ignition=null;
        running=starting=blocked=false;
        if(key.NetworkId==0 || key.Generation==0) return false;
        var vehicle=bus.FindTruck(key);
        var winch=Live.VehicleWinch(vehicle);
        input=Live.Get(winch,"vehicleInput");
        var player=Live.Get(winch,"fusionPlayer");
        var net=Live.Get(input,"Object");
        var runner=Live.Get(net,"Runner");
        if(!Live.Alive(vehicle) || !Live.Alive(input) || !Live.Alive(net) || !Live.Same(net,Live.Get(player,"Object")) ||
            !Live.Same(vehicle,Live.Get(player,"vehicleBase")) || Live.Get(net,"IsValid") is not true ||
            (authority ? Live.Get(net,"HasStateAuthority") is not true :
                Live.Get(net,"HasInputAuthority") is not true || GameWorld.Id(Live.Get(net,"InputAuthority"))!=bus.Current.Me) ||
            Live.Get(Live.Get(net,"Id"),"Raw") is not uint id || id!=key.NetworkId ||
            Live.Get(runner,"IsRunning") is not true || Live.Get(runner,"IsResimulation") is not false) return false;
        var type=Live.TypeOf("Il2Cpp.CarIgnition");
        ignition=Live.Component(vehicle,type) ?? Live.Component(net,type);
        if(!Live.Alive(ignition) || !Live.Same(net,Live.Get(ignition,"Object")) ||
            Live.Get(ignition,"IsEngineStarted") is not bool on || Live.Get(ignition,"IsEngineStarting") is not bool cranking ||
            NativeHookPort.Flag(Live.Get(ignition,"EngineStartBlocked")) is not bool locked) return false;
        running=on;
        starting=cranking;
        blocked=locked;
        return true;
    }

    private void Press(IgnitionAccepted command)
    {
        if(command.Player<=0 || command.Sequence==0 || Sequence!=0 && unchecked((int)(command.Sequence-Sequence))<=0) return;
        Sequence=command.Sequence;
        if(Waiting) { ++Refused; return; }
        try
        {
            if(!Read(command.Truck,out var input,out var engine,out original,out var starting,out var blocked) ||
                !Effective(command.Truck,ref original,ref starting) || starting || blocked && !original || !Live.Invoke(input,"SendIgnitionToggleInput",out _)) { Fail(); return; }
            pending=engine;
            target=command.Truck;
            deadline=bus.Current.NowMs+6000;
            ++Sent;
        }
        catch(Exception) { Fail(); }
    }

    private void Verify(Frame frame)
    {
        if(!Waiting) return;
        try
        {
            if(frame.NowMs>deadline || !Read(target,out _,out var engine,out var on,out var starting,out _) ||
                !Live.Same(engine,pending)) { Fail(); return; }
            if(Effective(target,ref on,ref starting) && !starting && on!=original) { pending=null; ++Confirmed; }
        }
        catch(Exception) { Fail(); }
    }

    private void Fail()
    {
        pending=null;
        ++Refused;
        bus.Report("Ignition","The game did not confirm the ignition change.");
    }

    public void Dispose()
    {
        pending=null;
        foreach(var item in listeners) item.Dispose();
        listeners.Clear();
    }
}
