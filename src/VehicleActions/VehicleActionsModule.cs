using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

// Runtime wiring is intentionally local. Network messages carry value observations only.
public sealed partial class VehicleActionsModule : IModule, IVehicleActions
{
    private ICrew bus;
    private Panels panels;
    private Repairs repairs;
    private readonly List<IDisposable> subscriptions = new();
    private Truck home;
    private Pose? local;
    private Panel? menuAim;
    private HookModule hooks;

    public Func<bool> Grounded { get; set; }
    public Func<bool> Focused { get; set; }
    public ToolOutcome? LastRepair { get; private set; }
    public bool ReadyToRepair => repairs?.Ready == true;
    public string RepairPrompt => repairs?.Prompt ?? "";
    public bool BeginRepair() => repairs?.Begin() == true;
    public void CancelRepair() => repairs?.Cancel();
    public Truck? IgnitionTruck => Target(null,out var hit) && hit.Reach<=2f ? hit.Vehicle.Truck : null;

    public void Bind(ICrew crew)
    {
        if (bus!=null) throw new InvalidOperationException("Vehicle actions already bound.");
        bus=crew ?? throw new ArgumentNullException(nameof(crew));
        panels=new Panels(bus);
        BindPush();
        var services=bus as IServiceProvider;
        hooks=services?.GetService(typeof(HookModule)) as HookModule;
        var tools=services?.GetService(typeof(IPortablePort)) as NativePortablePort;
        repairs=new Repairs(bus,new NativeRepair(bus,tools,RepairTarget));
        subscriptions.Add(bus.On<TruckView>(view => panels.Trucks[view.Truck]=view));
        subscriptions.Add(bus.On<TruckLost>(lost => Forget(lost.Truck)));
        subscriptions.Add(bus.On<MemberLeft>(left => Forget(left.Home)));
        subscriptions.Add(bus.On<CrewState>(actor =>
        {
            if (actor.Player!=bus.Current.Me) return;
            var next=actor.Mode==Mode.Walking ? actor.Home : default;
            if (next==home) return;
            ClearActor();
            home=next;
        }));
        subscriptions.Add(bus.On<LocalPose>(pose =>
        {
            if (pose.Value.Player==bus.Current.Me && home!=default) local=pose.Value;
        }));
        subscriptions.Add(bus.On<Input>(input =>
        {
            if (input.Kind==ActionKind.Plant && input.Held)
                menuAim=Target(null,out var panel) ? panel : null;
        }));
        subscriptions.Add(bus.On<ToolGrant>(repairs.Grant));
        subscriptions.Add(bus.On<ToolOutcome>(receipt =>
        {
            if (receipt.Player==bus.Current.Me) LastRepair=receipt;
        }));
        subscriptions.Add(bus.On<Frame>(repairs.Tick));
        subscriptions.Add(bus.On<Reset>(_ => Reset()));
    }

    private bool Target(Panel? previous,out Panel panel)
    {
        panel=default;
        return home!=default && local is { Carrying:false } pose && Grounded?.Invoke()==true &&
            Focused?.Invoke()==true && panels.Find(pose,previous,out panel);
    }

    private (Truck,Panel?) RepairTarget()
    {
        if (hooks?.PortablePreview?.Screen!=PortableScreen.Repair || !Target(menuAim,out var panel))
            return default;
        return (home,panel);
    }

    private void Forget(Truck truck)
    {
        panels.Trucks.Remove(truck);
        queue.Lost(truck);
        repairs.Lost(truck);
        if (truck==home) ClearActor();
    }

    private void ClearActor()
    {
        hold.Release();
        repairs.Cancel();
        local=null;
        home=default;
        menuAim=null;
    }

    private void Reset()
    {
        walkers.Clear();
        others.Clear();
        physics.Reset();
        queue.Reset();
        hold=new ShoveHold(bus);
        LastRepair=null;
        repairs.Reset();
        panels.Trucks.Clear();
        ClearActor();
    }

    public void Dispose()
    {
        if (bus==null) return;
        foreach (var s in subscriptions) s.Dispose();
        subscriptions.Clear();
        Reset();
        hooks=null;
        hold=null;
        physics=null;
        repairs=null;
        bus=null;
    }
}
