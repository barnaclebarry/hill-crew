using System;
using HillCrew.V1;

namespace HillCrew.Host;

public sealed partial class GameSession
{
    private IVehicleActions VehicleActions => host?.Bus.GetService(typeof(IVehicleActions)) as IVehicleActions;
    private IVehicleActions pushing;
    private bool repairUse, repairCancel;
    private bool wantsLamp, localLamp;
    private long nextLamp;
    private Vec lampDirection;
    public bool FlashlightOn { get; private set; }

    public string PushHint
    {
        get
        {
            if(!CanBrace || VehicleActions is not {CanPush:true} panel) return "";
            return $"Hold {Control(LocalButton.Push)}   {panel.PushPrompt}";
        }
    }

    public string RepairHint
    {
        get
        {
            var actions=VehicleActions;
            if(string.IsNullOrEmpty(actions?.RepairPrompt)) return "";
            if(Swimming) return $"Reach ground to repair     {Control(LocalButton.Cancel)} cancel";
            string prefix=actions.ReadyToRepair ? $"{Control(LocalButton.Use)}   " : "";
            return $"{prefix}{actions.RepairPrompt}     {Control(LocalButton.Cancel)} cancel";
        }
    }

    private bool CanBrace => !Swimming && !paused && self?.Mode==Mode.Walking && !Picker.Open &&
        !hooks.Carrying && !hooks.Awaiting && !hooks.PortableUiActive && buttons.Bound(LocalButton.Push);

    private void ConnectFieldControls(CrewBus bus)
    {
        wantsLamp=localLamp=FlashlightOn=false;
        nextLamp=0;
        bus.On<LampState>(state=>
        {
            if(state.Player!=world.Me || self?.Mode is not (Mode.Walking or Mode.Riding)) return;
            // A delayed echo must not reverse a more recent local toggle.
            if(state.Snapshot && !localLamp)
            {
                wantsLamp=state.Value.On;
                lampDirection=state.Value.Direction;
            }
            if(state.Value.On==wantsLamp) FlashlightOn=state.Value.On;
        });
        bus.On<CrewState>(state=>
        {
            if(state.Player!=world.Me || state.Mode!=Mode.Driving) return;
            bool notify=wantsLamp || FlashlightOn;
            wantsLamp=FlashlightOn=false;
            if(notify) bus.Emit(new LampAim(false,lampDirection));
        });
    }

    private void UpdateFieldControls(CrewState actor)
    {
        bool shove=CanBrace && buttons.Down(LocalButton.Push) && !buttons.Down(LocalButton.Use) &&
            (pushing!=null || buttons.Press(LocalButton.Push));
        if(shove && VehicleActions is {CanPush:true} owner && (pushing==null || pushing==owner))
        {
            pushing=owner;
            owner.HoldPush(true);
        }
        else StopPush();

        if(actor.Mode is not (Mode.Walking or Mode.Riding)) return;
        bool toggle=buttons.Press(LocalButton.Flashlight);
        if(toggle && wantsLamp)
        {
            wantsLamp=false;
            localLamp=true;
            host.Bus.Emit(new LampAim(false,lampDirection));
            return;
        }
        if(!toggle && (!wantsLamp || last<nextLamp)) return;
        if(!InteractionTarget.Look(out _,out var direction)) return;
        float length=InteractionTarget.Distance(default,direction);
        if(!float.IsFinite(length) || length<.8f) return;
        lampDirection=new(direction.X/length,direction.Y/length,direction.Z/length);
        wantsLamp=localLamp=true;
        nextLamp=last+100;
        host.Bus.Emit(new LampAim(true,lampDirection));
    }

    private void StopPush()
    {
        var owner=pushing;
        pushing=null;
        owner?.HoldPush(false);
    }

    private void HandleRepair(bool connected)
    {
        bool use=repairUse, cancel=repairCancel;
        repairUse=repairCancel=false;
        if(!(use || cancel) || !connected || !hooks.PortableUiActive || self?.Mode!=Mode.Walking ||
            VehicleActions is not IVehicleActions actions) return;
        if(cancel) actions.CancelRepair();
        else if(actions.ReadyToRepair && !actions.BeginRepair()) Inform("Repair target changed. Check the vehicle and kit.");
    }
}
