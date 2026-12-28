using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Host;

public sealed partial class GameSession
{
    private readonly List<Intent> offers=new();
    private readonly Dictionary<Truck,int> drivers=new();
    private Intent? pendingSeat;
    private long seatDeadline;
    private readonly record struct ExitHold(Truck Truck, int Seat, Vec Ground, long Start);
    private ExitHold? exitHold;
    public Func<Vec?> PreviewEmergencyExit { get; set; }
    public Func<bool> TryEmergencyExit { get; set; }
    public Vec? EmergencySpot
    {
        get
        {
            if(paused || DisposedOrAway() || Picker.Open || hooks.PortableUiActive ||
                !buttons.Bound(LocalButton.Use) || self is not { Mode:Mode.Driving or Mode.Riding } actor ||
                !drivers.ContainsKey(actor.Current) || seats.CanExit!=false || TryEmergencyExit==null ||
                pendingSeat.HasValue && last<seatDeadline || PreviewEmergencyExit?.Invoke() is not Vec point ||
                !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) return null;
            return point;
        }
    }
    public string ExitPrompt
    {
        get
        {
            string use=Control(LocalButton.Use);
            if(seats?.CanExit!=false) return $"{use}   get out";
            if(!EmergencySpot.HasValue) return "No safe exit. Reposition or recover the truck.";
            string progress=exitHold is ExitHold hold ? $"  {Math.Clamp((last-hold.Start)/10,0,100)}%" : "";
            return $"Hold {use} for safe exit{progress}";
        }
    }
    private DoorTag? nearbyDoor;
    public string TruckLabel(Truck truck) =>
        drivers.TryGetValue(truck,out int id) ? $"P{id}" : $"Truck {truck.NetworkId}";
    private CabStatus? Cab(Truck truck) => drivers.ContainsKey(truck) ?
        seats?.Occupancy(truck,last<seatDeadline ? pendingSeat : null) : null;
    public string SeatStatus(Truck truck) => Cab(truck)?.ToString() ?? "";
    internal (Vec Point, string Text)? DoorLabel
    {
        get
        {
            if(!ShowCrosshair || !settings.ShowHints && !Detailed || Picker.Open || hooks.Carrying || hooks.Awaiting ||
                displayed?.Kind is ActionKind.TakeHook or ActionKind.Clip) return null;
            var tag=displayed is {Kind:ActionKind.Board} board ?
                new DoorTag(board.Truck,board.Seat,board.Target.World) : nearbyDoor;
            if(tag is not DoorTag door || Cab(door.Truck) is not CabStatus cab) return null;
            return (door.World,cab.Label(door.Seat));
        }
    }
    private readonly ContextInput buttons;
    private Vec? feet;
    private WaterMotion water;
    private float? waterline;
    private bool placementPress,hovering, nextHeld, previousHeld, mouseHeld;
    private int radialKeys;
    private bool holdingReel,holdingPay;
    private bool crouched;
    private GripContact grip;
    private bool seatedOnBed,grabbing,hanging;
    private BrakeHold? brake;
    private long renewBrake;
    private uint brakeSequence;
    public Func<GripContact> GripTarget { get; set; }
    public Func<bool> CanSitOnBed { get; set; }
    private long afterUse, nextOffer;
    private Intent? displayed;
    private bool offeredCarry;
    private Target? offeredAnchor;
    private LocalView? view;
    public Intent? Offered => displayed;
    public PickerMenu Picker {get;}=new();
    internal float? PickerDistanceM
    {
        get
        {
            if(Picker.Point is not Intent point || self is not CrewState actor || actor.Mode!=Mode.Walking) return null;
            float metres=InteractionTarget.Distance(feet??actor.Position,point.Target.World);
            return float.IsFinite(metres) ? metres : null;
        }
    }
    public bool Scripted { get; set; }
    public bool FirstPerson => self?.Mode==Mode.Walking && view?.FirstPerson==true;
    public bool Crouched => self?.Mode==Mode.Walking && crouched;
    public bool Swimming => self?.Mode==Mode.Walking && water==WaterMotion.Swimming;
    public string BrakePrompt => !paused && !Picker.Open && self?.Mode==Mode.Riding &&
        buttons.Bound(LocalButton.PassengerBrake) ?
        $"Hold {Control(LocalButton.PassengerBrake)}   handbrake" : "";
    public string GripPrompt
    {
        get
        {
            if(paused || self?.Mode!=Mode.Walking || Picker.Open || !buttons.Bound(LocalButton.Grip)) return "";
            string keyName=Control(LocalButton.Grip);
            if(grip.Part!=GripPart.None) return $"Release {keyName}   let go";
            if(!HandsFree || seatedOnBed || GripTarget?.Invoke() is not {Part:not GripPart.None} target) return "";
            string part=target.Part switch
            {
                GripPart.RoofRack=>"roof rack",
                GripPart.RoofEdge=>"roof edge",
                GripPart.RollBar=>"roll bar",
                _=>target.Part.ToString().ToLowerInvariant()
            };
            return $"Hold {keyName}   grip {TruckLabel(target.Truck)} {part}";
        }
    }
    private bool HandsFree => hooks!=null && !hooks.Carrying && !hooks.Awaiting && !hooks.PortableUiActive;
    private bool BedReady => seatedOnBed || !Swimming && grip.Part==GripPart.None &&
        !grabbing && CanSitOnBed?.Invoke()==true;
    public string BedPrompt => !paused && !Picker.Open && self?.Mode==Mode.Walking &&
        buttons.Bound(LocalButton.BedSit) && BedReady ?
        $"{Control(LocalButton.BedSit)}   {(seatedOnBed ? "stand up" : "sit in bed")}" : "";
    public string SwimHint => !Swimming ? "" :
        walker?.CanClimbShore==true && buttons.Bound(LocalButton.Jump)
            ? $"WASD swim     W + {Control(LocalButton.Jump)} climb out" : "WASD swim";
    public string Control(LocalButton b) => buttons.Bound(b) ? settings.Controls[b.ToString()] : "(rebind "+b+")";
    public bool ShowCrosshair => !paused && !DisposedOrAway() && walker?.Fallen!=true && self?.Mode==Mode.Walking &&
        !hooks.PortableUiActive && Picker.Page!=PickerPage.Radial;
    private bool DisposedOrAway() => disposed || host==null || !self.HasValue;

    public void RenderCamera()
    {
        if(DisposedOrAway()) return;
        PlacePhoto();
        host.Bus.Emit(new RenderView { Crouched=Crouched, BedSeated=seatedOnBed,
            Fallen=walker?.Fallen==true,
            Waterline=self?.Mode==Mode.Walking ? waterline : null });
        bool passenger=!paused && self?.Mode==Mode.Riding && seats?.PassengerEye==true;
        effects?.RenderPassenger(passenger);
        equipment?.RenderBrake(passenger);
    }

    private void ConnectContext(CrewBus bus)
    {
        ConnectMap(bus);
        ConnectFieldControls(bus);
        bus.On<TruckView>(v=>drivers[v.Truck]=v.Driver);
        void Lost(Truck truck)
        {
            drivers.Remove(truck);
            if(brake?.Truck==truck) StopBrake();
            if(grip.Truck==truck) StopGrip();
            if(exitHold?.Truck==truck) exitHold=null;
            if(pendingSeat?.Truck==truck) pendingSeat=null;
            if(nearbyDoor?.Truck==truck) nearbyDoor=null;
        }
        bus.On<TruckLost>(e=>Lost(e.Truck));
        bus.On<MemberLeft>(e=>Lost(e.Home));
        bus.On<Intent>(request=>
        {
            if(request.Kind is not (ActionKind.Exit or ActionKind.Board or ActionKind.ReturnHome)) return;
            pendingSeat=request;
            seatDeadline=last+2400;
        });
        bus.On<Decision>(reply=>
        {
            // Acceptance alone does not assign a seat. Wait for CrewState.
            if(!reply.Accepted && reply.Request.Epoch==bus.Current.Epoch &&
                reply.Request.Sender==world.Me && pendingSeat==reply.Request.Intent) pendingSeat=null;
        });
        bus.On<StanceChanged>(p=>{if(p.Player==world.Me) SetStance(!Swimming && p.Crouched);});
        bus.On<FallStart>(f=>
        {
            if(f.Player!=world.Me) return;
            EndLevers();
            CloseMenu();
            CloseMap();
            ClearRings();
            grip=default;
            hanging=seatedOnBed=repairUse=repairCancel=placementPress=false;
            wantsLamp=FlashlightOn=false;
            localLamp=true;
            buttons.ConsumeHeld();
        });
        bus.On<GripReleased>(e=>
        {
            if(e.Player!=world.Me) return;
            StopGrip();
            grip=default;
            hanging=false;
            buttons.Consume(LocalButton.Grip);
        });
        bus.On<LocalPose>(p=>
        {
            if(p.Value.Player!=world.Me || self?.Mode!=Mode.Walking) return;
            feet=p.Value.Position;
            seatedOnBed=p.Value.BedSeated;
            grip=p.Value.Grip;
            hanging=p.Value.Hanging;
            waterline=p.Value.Water!=WaterMotion.Dry && float.IsFinite(p.Value.SurfaceY) ?
                p.Value.SurfaceY : null;
            if(water!=p.Value.Water)
            {
                water=p.Value.Water;
                nextOffer=0;
                nearbyDoor=null;
                ClearRings();
                if(Swimming)
                {
                    StopPush();
                    GroundButtons();
                }
            }
            SetStance(!Swimming && p.Value.Crouched);
        });
        bus.On<ImpactLens>(lens=>walker?.SetImpactLens(lens.Position));
        bus.On<LocalView>(v=>
        {
            view=v;
            walker?.SetView(v.Yaw,v.FirstPerson,v.Steer,v.Pitch);
        });
        bus.On<CrewState>(e=>
        {
            nextOffer=0;
            if(displayed is { Kind:ActionKind.Board } board && e.Seat==board.Seat &&
                e.Mode==Mode.Riding && e.Current==board.Truck) displayed=null;
            if(e.Player==world.Me && e.Mode==Mode.Driving && pendingSeat is { Kind:ActionKind.ReturnHome } home &&
                e.Current==home.Truck) pendingSeat=null;
            if(e.Player!=world.Me || self is CrewState old && old.Mode==e.Mode &&
               old.Current==e.Current && old.Seat==e.Seat) return;
            ClearInteraction();
        });
    }

    private void SetStance(bool lowered)
    {
        if(crouched==lowered) return;
        crouched=lowered;
        nextOffer=0;
        displayed=null;
        ClearRings();
    }

    private void ClearInteraction()
    {
        CloseMenu();
        CloseMap();
        expectedScreen=null;
        EndPhoto();
        EndLevers();
        offers.Clear();
        ClearRings();
        placementPress=false;
        nearbyDoor=null;
        pendingSeat=null;
        displayed=null;
        feet=null;
        water=WaterMotion.Dry;
        grip=default;
        hanging=seatedOnBed=false;
        waterline=null;
        crouched=false;
        view=null;
        nextOffer=0;
        afterUse=0;
        buttons.Reset();
        hovering=nextHeld=previousHeld=mouseHeld=false;
        radialKeys=0;
    }

    private void EndLevers()
    {
        StopBrake();
        StopGrip();
        SetLever(ActionKind.ReelIn,ref holdingReel,false);
        SetLever(ActionKind.PayOut,ref holdingPay,false);
    }

    private uint BrakeSequence()
    {
        if(++brakeSequence==0) ++brakeSequence;
        return brakeSequence;
    }

    private void StopBrake()
    {
        if(brake is not BrakeHold previous) return;
        brake=null;
        host?.Bus.Emit(previous with {Sequence=BrakeSequence(), Held=false});
    }

    private void StopGrip()
    {
        if(!grabbing) return;
        grabbing=false;
        host?.Bus.Emit(new GripHold(false));
    }

    private void RiderInput(bool active)
    {
        if(active && self is {Mode:Mode.Riding, Seat:>=1 and <=3} rider &&
            drivers.ContainsKey(rider.Current) && seats.Capacity(rider.Current)>rider.Seat &&
            buttons.Down(LocalButton.PassengerBrake) &&
            (brake!=null || buttons.Press(LocalButton.PassengerBrake)))
        {
            if(brake==null || last>=renewBrake)
            {
                var request=new BrakeHold(rider.Current,rider.Seat,BrakeSequence(),true);
                brake=request;
                renewBrake=last+100;
                host.Bus.Emit(request);
            }
        }
        else StopBrake();

        bool walking=active && self?.Mode==Mode.Walking;
        if(walking && HandsFree && !seatedOnBed && buttons.Down(LocalButton.Grip) &&
            (grabbing || buttons.Press(LocalButton.Grip)) &&
            (grip.Part!=GripPart.None || GripTarget?.Invoke() is {Part:not GripPart.None}))
        {
            StopPush();
            buttons.Consume(LocalButton.Push);
            grabbing=true;
            host.Bus.Emit(new GripHold(true));
        }
        else StopGrip();
        if(walking && buttons.Press(LocalButton.BedSit) && BedReady) host.Bus.Emit(new BedToggle());
    }

    private void SetLever(ActionKind action,ref bool current,bool down)
    {
        if(current==down) return;
        current=down;
        Dispatch(new Input(action,down));
    }

    private void Pulse(ActionKind action)
    {
        Dispatch(new Input(action,true));
        Dispatch(new Input(action,false));
    }

    internal Vec InteractionEye(Vec floor) => floor with { Y=floor.Y+(seatedOnBed ? .77f : Crouched ? 1.06f : 1.55f) };

    private bool CanSee(Intent candidate)
    {
        if (candidate.Kind is ActionKind.TakeHook or ActionKind.Clip &&
            !UnityOverlay.CanAim(candidate.Target.World)) return false;
        if(!feet.HasValue) return true;
        var from=InteractionEye(feet.Value);
        if (candidate.Kind==ActionKind.TakeHook || candidate.Target.Kind==TargetKind.Vehicle)
            return RingClear(from,candidate);
        return InteractionTarget.Clear(from,candidate,host.Bus.FindTruck(candidate.Truck));
    }

    private Intent? LookForUse(CrewState actor, bool force)
    {
        if(actor.Mode!=Mode.Walking) return new Intent(ActionKind.Exit,actor.Current,actor.Seat);
        if(hooks.Awaiting || Picker.Open || pendingSeat.HasValue && last<seatDeadline) return null;
        Target? anchor=hooks.Preview is {CanClip:true} line ? line.Target : null;
        if(force || last>=nextOffer || offeredCarry!=hooks.Carrying || offeredAnchor!=anchor)
        {
            offeredCarry=hooks.Carrying;
            offeredAnchor=anchor;
            offers.Clear();
            nextOffer=last+65;
            nearbyDoor=hooks.Carrying ? null : seats.NearestDoor();
            if(nearbyDoor is DoorTag door && feet.HasValue && !InteractionTarget.DoorClear(
                InteractionEye(feet.Value),door.World,host.Bus.FindTruck(door.Truck))) nearbyDoor=null;
            if(!hooks.Carrying) seats.CollectDoors(offers);
            hooks.CollectUses(offers);
        }
        if(offers.Count==0) return null;
        var ok=InteractionTarget.Look(out var position,out var forward);
        return InteractionTarget.Pick(offers,position,forward,feet??actor.Position,ok,CanSee);
    }

    private void Use(CrewState actor)
    {
        if(last<afterUse) return;
        var previous=displayed;
        var current=LookForUse(actor,true);
        displayed=current;
        if(!current.HasValue || !previous.HasValue ||
            !InteractionTarget.Same(previous.Value,current.Value))
        {
            Inform(current.HasValue ? "Target changed. Check the prompt." : "Look at a nearby door, hook or winch point.");
            return;
        }
        var choice=previous.Value;
        if(choice.Kind==ActionKind.Exit)
        {
            if(EmergencySpot is Vec spot)
            {
                exitHold=new ExitHold(actor.Current,actor.Seat,spot,last);
                return;
            }
            // Ordinary E stays on the usual speed and door check.
            Pulse(ActionKind.Exit);
        }
        else if(choice.Kind==ActionKind.Board ? !seats.UseDoor(choice) : !hooks.Use(choice))
        {
            Inform("That target is no longer available.");
            displayed=null;
            nextOffer=0;
            return;
        }
        displayed=null;
        afterUse=last+180;
        nextOffer=0;
    }

    private void HoldExit(CrewState actor)
    {
        if(exitHold is not ExitHold hold) return;
        if(!buttons.Down(LocalButton.Use) || hold.Truck!=actor.Current || hold.Seat!=actor.Seat ||
            EmergencySpot is not Vec ground || InteractionTarget.Distance(hold.Ground,ground)>.2f)
        {
            exitHold=null;
            return;
        }
        if(last-hold.Start<1000) return;
        // Consume the edge before calling the movement module. It rechecks
        // current support and clearance and can synchronously change seats.
        exitHold=null;
        if(!TryEmergencyExit()) Inform("Exit changed. Check the marked spot and try again.");
    }

    private void ReleaseLine()
    {
        if(hooks.Carrying || hooks.Awaiting) Pulse(ActionKind.CancelHook);
        else if(cables.TryGetValue(winch.SelectedTruck,out var w) && w.Attached) Pulse(ActionKind.Detach);
        else Inform("No hook or attached line selected.");
    }

    private void GroundButtons()
    {
        buttons.Consume(LocalButton.Crouch);
        buttons.Consume(LocalButton.Sprint);
        buttons.Consume(LocalButton.Push);
    }

    // Leave the driver's native Q, Space, V and gear-shift actions alone.
    private void BeforeFrame(bool hasPlayer)
    {
        seats.DoorClearance??=DoorClearance;
        ObserveScreen();
        PlacePhoto();
        bool tools=hooks.PortableUiActive;
        bool background=!Scripted && InputMap?.Invoke()=="No focus";
        bool focus=hasPlayer && !paused && !walker.Fallen;
        bool walking=self?.Mode==Mode.Walking;
        bool preview=tools && walking && !Swimming && hasPlayer && !background &&
            hooks.PortablePreview?.Placeable==true;
        var repair=tools && walking && hasPlayer && !background && !preview ? VehicleActions : null;
        bool repairing=repair!=null && (repair.ReadyToRepair || !string.IsNullOrEmpty(repair.RepairPrompt));
        buttons.Sample(focus || preview || repairing,key);
        if(Swimming) GroundButtons();
        repairUse=!Swimming && repair?.ReadyToRepair==true && buttons.Press(LocalButton.Use);
        repairCancel=repairing && buttons.Press(LocalButton.Cancel);
        placementPress=preview && buttons.Press(LocalButton.Use);
        // Only a locally opened radial belongs in the passenger seat. A stale
        // picker or on-foot submenu cannot inherit that seat's controls.
        if(!focus || self?.Mode is not (Mode.Walking or Mode.Riding) ||
            !walking && Picker.Open && (!hovering || Picker.Page!=PickerPage.Radial))
        {
            CloseMap();
            if(Picker.Open || hovering) CloseMenu();
            EndLevers();
            hovering=false;
        }
        else if(buttons.Press(LocalButton.Menu))
        {
            if(Picker.Open) CloseMenu();
            else
            {
                EndLevers();
                StopPush();
                router.Suspend();
                walker.Suspend();
                hovering=true;
                displayed=null;
                radialKeys=Directions();
                mouseHeld=Live.Get(Live.Get(Mouse,"leftButton"),"isPressed") is true;
                ShowWheel(self.Value);
            }
        }
        if(hovering && !Picker.Open) CloseMenu();
        RiderInput(focus && !tools && !Picker.Open);
        if(focus && !tools && !Picker.Open && self is { Mode: Mode.Walking or Mode.Riding } actor)
            UpdateMap(actor);
        if(focus && walking && !tools && !Picker.Open && buttons.Press(LocalButton.Crouch))
            host.Bus.Emit(new CrouchToggle());
        walker.SetModifiers(focus && !Picker.Open && buttons.Down(LocalButton.Sprint),
            focus && !Picker.Open && buttons.Down(LocalButton.Jump));
        host.Bus.Emit(new ViewInput(focus && Picker.Page!=PickerPage.Radial,tools || paused && !background,
            focus && !Picker.Open && buttons.Press(LocalButton.View)) {
                AllowCursor=!Scripted, Picking=MapOpen || Picker.Page is PickerPage.Sockets or PickerPage.Points,
                Radial=focus && Picker.Page==PickerPage.Radial
            });
    }

    private bool DoorClearance(Vec at,Vec handle,Truck truck) =>
        InteractionTarget.DoorClear(InteractionEye(at),handle,host.Bus.FindTruck(truck));

    private void CloseMenu()
    {
        EndWheel();
        StopPush();
        exitHold=null;
        Picker.Close(hooks);
        if(hovering && !paused) walker?.Resume();
        hovering=false;
        nextOffer=0;
        displayed=null;
        buttons.ConsumeHeld();
    }

    private int Directions() =>
        (key("wKey") ? 1 : 0) | (key("dKey") ? 2 : 0) | (key("sKey") ? 4 : 0) | (key("aKey") ? 8 : 0) |
        (key("upArrowKey") ? 16 : 0) | (key("rightArrowKey") ? 32 : 0) |
        (key("downArrowKey") ? 64 : 0) | (key("leftArrowKey") ? 128 : 0);

    private static bool Edge(bool current,ref bool prior)
    {
        bool edge=current && !prior;
        prior=current;
        return edge;
    }

    private static object Mouse => Live.Get(Live.TypeOf("UnityEngine.InputSystem.Mouse") ??
        Live.TypeOf("Il2CppUnityEngine.InputSystem.Mouse"),"current");

    private static float Axis(object control,string direction) =>
        Live.Get(Live.Call(control,"ReadValue"),direction) as float? ?? 0;

    private void OpenWinch()
    {
        nextHeld=key("rightArrowKey") || key("dKey") || key("tabKey");
        previousHeld=key("leftArrowKey") || key("aKey");
        Picker.BeginSockets(hooks);
        Picker.Refresh(hooks,last,InteractionEye(feet??default),default,false);
        if(hooks.Carrying && Picker.Count==1 && Picker.ConfirmSocket(hooks)) return;
        if(Picker.Count==0)
        {
            Inform("No free hook in range. Park the truck first.");
            CloseMenu();
        }
    }

    private void MenuFrame()
    {
        var mouse=Mouse;
        bool click=Edge(Live.Get(Live.Get(mouse,"leftButton"),"isPressed") is true,ref mouseHeld);
        bool confirm=buttons.Press(LocalButton.Use) || click;
        if(buttons.Press(LocalButton.Cancel) || key("leftCtrlKey") || key("rightCtrlKey"))
        {CloseMenu();return;}
        if(Picker.Page==PickerPage.Radial)
        {
            // Motion from turning the camera in the opening frame and walk
            // keys held before Q belong to gameplay, not to a choice.
            if(buttons.Press(LocalButton.Menu)) return;
            int down=Directions();
            int edge=down & ~radialKeys;
            WheelItem? sector=(edge & 15) switch
            {
                1=>WheelItem.Winch, 2=>WheelItem.Tools, 4=>WheelItem.Release, 8=>WheelItem.Back,
                0=>null, _=>WheelItem.Neutral
            };
            if((edge & 240)!=0)
                sector=Picker.Direction(((down&32)!=0?10:0)-((down&128)!=0?10:0),
                    ((down&16)!=0?10:0)-((down&64)!=0?10:0));
            radialKeys=down;
            var delta=Live.Get(mouse,"delta");
            Picker.Aim(Axis(delta,"x"),Axis(delta,"y"),sector);
            installed?.Surface?.Select(Picker.Sector);
            if(!buttons.Release(LocalButton.Menu) && !confirm) return;
            if(Swimming && Picker.Sector is WheelItem.Tools or WheelItem.Ignition)
            {
                CloseMenu();
                Inform("Reach solid ground first.");
                return;
            }
            ChooseWheel(Picker.Sector);
            return;
        }
        // Confirm the precise item that was painted before this key edge.
        // Each API checks the current actor, socket and native target again.
        if(confirm && Picker.Index>=0)
        {
            if(Picker.Page==PickerPage.Sockets)
            {
                if(Picker.ConfirmSocket(hooks)) return;
                Inform("The selected socket is no longer free.");
            }
            else if(!Picker.ConfirmPoint(hooks))
                Inform("The point moved or is no longer reachable.");
            CloseMenu();
            return;
        }
        bool look=InteractionTarget.Look(out var from,out var direction);
        if(!Picker.Refresh(hooks,last,look ? from : InteractionEye(feet??default),direction,look))
        {
            Inform("Selection changed. Open the winch menu again.");
            CloseMenu(); return;
        }
        var wheel=Axis(Live.Get(mouse,"scroll"),"y");
        var next=Edge(key("rightArrowKey") || key("dKey") || key("tabKey"),ref nextHeld);
        var prev=Edge(key("leftArrowKey") || key("aKey"),ref previousHeld);
        if(next || wheel<0) Picker.Cycle(1);
        else if(prev || wheel>0) Picker.Cycle(-1);
    }

    private void ConfirmPlacement()
    {
        if(!hooks.ConfirmPlacement())
            Inform("Use the stock confirm control on a clear placement.");
    }

    private void AfterFrame(bool connected)
    {
        // The motor can cross the waterline between sampling and dispatch.
        if(Swimming) repairUse=placementPress=false;
        HandleRepair(connected);
        if(placementPress && connected && hooks.PortableUiActive &&
            hooks.PortablePreview?.Placeable==true) ConfirmPlacement();
        placementPress=false;
        if(!connected || paused || hooks.PortableUiActive || self is not CrewState actor)
        {
            StopPush();
            exitHold=null;
            displayed=null;
            router.Suspend();
            return;
        }
        if(walker.Fallen)
        {
            // Keep the deliberate recovery chord available through a tumble.
            // Dispatch filters active commands while allowing key releases.
            router.Sample(true,key);
            return;
        }
        if(Picker.Open)
        {
            StopPush();
            exitHold=null;
            MenuFrame();
            return;
        }
        UpdateFieldControls(actor);
        if(actor.Mode==Mode.Walking)
        {
            SetLever(ActionKind.ReelIn,ref holdingReel,buttons.Down(LocalButton.Reel));
            SetLever(ActionKind.PayOut,ref holdingPay,buttons.Down(LocalButton.Pay));
            if(buttons.Press(LocalButton.Cancel)) { ReleaseLine(); return; }
        }
        if(buttons.Press(LocalButton.Use)) Use(actor);
        else
        {
            displayed=buttons.Bound(LocalButton.Use) ? LookForUse(actor,false) : null;
            HoldExit(actor);
        }
        router.Sample(true,key);
    }

    internal string DestinationName(Target target) => target.Kind switch
    {
        TargetKind.Vehicle => $"{TruckLabel(target.Destination)}   /   Hook {target.DestinationSocket}",
        TargetKind.Portable => "Ground anchor",
        TargetKind.World => "Anchor",
        TargetKind.Tree => hooks?.IsStump(target)==true ? "Stump" : "Tree",
        _ => "Point"
    };

    public string UsePrompt
    {
        get
        {
            if(displayed is not Intent choice || !buttons.Bound(LocalButton.Use)) return "";
            if(choice.Kind==ActionKind.Exit) return ExitPrompt;
            string action=choice.Kind switch
            {
                ActionKind.Board when choice.Seat>=2 =>
                    $"take {TruckLabel(choice.Truck)} rear {(choice.Seat==2 ? "left" : "right")} seat",
                ActionKind.Board => choice.Seat==0 ? "drive" : Cab(choice.Truck)?.DriverAway==true ?
                    $"take {TruckLabel(choice.Truck)} passenger seat" : $"ride with {TruckLabel(choice.Truck)}",
                ActionKind.TakeHook => $"take {TruckLabel(choice.Truck)} hook {choice.Target.Socket}",
                ActionKind.Clip => choice.Target.Kind == TargetKind.Vehicle
                    ? $"clip {TruckLabel(choice.Target.Destination)} hook {choice.Target.DestinationSocket}"
                    : "clip " + DestinationName(choice.Target).ToLowerInvariant(),
                _ => ""
            };
            return action.Length==0 ? "" : $"{Control(LocalButton.Use)}   {action}";
        }
    }
}
