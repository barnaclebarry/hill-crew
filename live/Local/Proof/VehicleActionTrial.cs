using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HarmonyLib;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.Lab;
using HillCrew.VehicleActions;
using HillCrew.V1;
using Il2Cpp;
using FunselektorFusionVPStandardInput = Il2CppVehiclePhysics.FunselektorFusionVPStandardInput;
using Il2CppFusion;
using MelonLoader;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Passive telemetry only. The ordinary driving action and the disposable
// profile are controlled by the stock exercise, never by this recorder.
internal static class VehicleActionTrial
{
    private static StreamWriter output;
    private static int sequence;
    private static string session;
    private static bool stopped;

    // Reuse the stock observer's main-thread, lifetime and fault guards.
    // A failed projection stays visible in the trace and invalidates the reader.
    internal static void Watch(HarmonyLib.Harmony harmony, StockTrace trace)
    {
        void Add(Type type,string method,string observer,bool after=false)
        {
            try
            {
                var call=AccessTools.DeclaredMethod(type,method) ?? throw new MissingMethodException();
                var patch=new HarmonyMethod(typeof(VehicleActionTrial),observer);
                if (after) harmony.Patch(call,postfix:patch);
                else harmony.Patch(call,prefix:patch);
            }
            catch (Exception e)
            {
                trace.Record("vehicle probe unavailable",new {method,error=e.GetBaseException().GetType().Name});
            }
        }
        Add(typeof(StateCarRepair),"HealPlayer",nameof(RepairButton));
        Add(typeof(CarDamageSystem),"HealPlayer",nameof(Repair));
        Add(typeof(CarDamageSystem),"HealDamage",nameof(Healed));
        Add(typeof(CarHealthUI),"VehicleHealChanged",nameof(HealthChanged));
        Add(typeof(StateTerrainObjectPlacement),"IsPlacementDistanceValid",nameof(WithinRange),true);
        Add(typeof(StateTerrainObjectPlacement),"IsPlacementHeightValid",nameof(WithinHeight),true);
    }

    private static void RepairButton(StateCarRepair __instance,PlayerRef __0,CarDamageSystem __1) =>
        StockTrace.Observe("RepairButton",()=>new { target=__0.RawEncoded, item=__instance.repairKitID,
            truck=__1.Object.Id.Raw, range=__instance.maxRepairRange });

    private static void Repair(CarDamageSystem __instance,PlayerRef __0,PlayerRef __1,float __2,
        CarDamageSystem.HealthChangingReason __3) =>
        StockTrace.Observe("RepairRequested",()=>new { target=__0.RawEncoded, actor=__1.RawEncoded,
            amount=__2, reason=__3.ToString(), sourceTruck=__instance.Object.Id.Raw });

    private static void Healed(CarDamageSystem __instance,PlayerRef __0,float __1,
        CarDamageSystem.HealthChangingReason __2) =>
        StockTrace.Observe("RepairApplied",()=>new { target=__instance.Object.InputAuthority.RawEncoded,
            actor=__0.RawEncoded, amount=__1, reason=__2.ToString(), truck=__instance.Object.Id.Raw });

    private static void HealthChanged(PlayerRef __0,PlayerRef __1,CarDamageSystem __2,
        CarDamageSystem.HealthChangingReason __3) =>
        StockTrace.Observe("RepairChanged",()=>new { target=__0.RawEncoded, actor=__1.RawEncoded,
            damage=__2.DamageAmount, reason=__3.ToString(), truck=__2.Object.Id.Raw });

    private static object Range(StateTerrainObjectPlacement state,Vector3 point,bool accepted)
    {
        var source=state.playerCarTransform;
        var session=Live.Get(Melon<CrewMod>.Instance,"session") as GameSession;
        return new { item=state.consumableItemId, accepted, point=At(point),
            actor=Actor(session?.Host?.Module<VehicleActionsModule>()),
            source=source!=null ? At(source.position) : (Point?)null,
            distance=state.MaxPlacementDistance, height=state.MaxPlacementHeightDifference };
    }

    private static void WithinRange(StateTerrainObjectPlacement __instance,Vector3 __0,bool __result) =>
        StockTrace.Observe("PlacementDistance",()=>Range(__instance,__0,__result),true);
    private static void WithinHeight(StateTerrainObjectPlacement __instance,Vector3 __0,bool __result) =>
        StockTrace.Observe("PlacementHeight",()=>Range(__instance,__0,__result),true);

    private static object Actor(VehicleActionsModule actions)
    {
        if (Live.Get(actions,"local") is not HillCrew.V1.Pose p) return null;
        var v=p.Position;
        return new { player=p.Player, crouch=p.Crouched, feet=new Point(v.X,v.Y,v.Z),
            eye=new Point(v.X,v.Y+(p.Crouched ? 1.06f : 1.55f),v.Z) };
    }

    private static object Inventory(FusionPlayer player)
    {
        var inventory=player.CarInventory;
        if (inventory==null || !Live.Same(inventory.Object,player.Object)) return null;
        var available=inventory.GetAvailableItems();
        var equipped=inventory.GetEquippedItems();
        if (available==null || equipped==null) return null;
        var ids=new SortedDictionary<uint,int[]>();
        void Add(uint id,int kind)
        {
            if (id==0) return;
            if (!ids.TryGetValue(id,out var counts)) ids.Add(id,counts=new int[2]);
            counts[kind]++;
        }
        for (int i=0;i<equipped.Count;i++) Add(equipped[i],0);
        for (int i=0;i<available.Count;i++) Add(available[i],1);
        var items=new List<object>();
        foreach (var (id,count) in ids) items.Add(new {id,equipped=count[0],available=count[1]});
        return items;
    }

    internal static void Stop()
    {
        stopped=true;
        output?.Dispose();
        output=null;
    }

    internal static void Record(string run,string path,int calls=0)
    {
        if (stopped) return;
        try
        {
            var game=OverlandNetworkRunner.Instance;
            var runner=game?.NetworkRunner;
            var mod=Melon<CrewMod>.Instance;
            if (runner==null || !runner.IsRunning || !OverlandNetworkRunner.IsLocalPlayerSpawned) return;
            if (runner.IsShutdown || !runner.IsSinglePlayer || runner.GameMode!=GameMode.Single ||
                !FieldSaves.Selected || mod==null || Live.Get(mod,"settings") is not CrewSettings { Enabled:false } ||
                Live.Get(mod,"session")!=null || game.GameSetupContext?.AreaInfo?.name!="R1A1_Valley" ||
                !Time.inFixedTimeStep || runner.IsResimulation || session!=null && session!=run)
                throw new InvalidOperationException("Stock recorder outside the selected solo trial.");
            var obj=game.LocalPlayerNetworkObject;
            if (obj==null || !obj.IsValid || !obj.HasInputAuthority || !obj.HasStateAuthority ||
                obj.Id.Raw==0 || obj.InputAuthority!=runner.LocalPlayer || !GameInput.IsReady) return;
            var player=Live.Component(obj,typeof(FusionPlayer)) as FusionPlayer;
            if (player?.vehicleBase==null) return;
            var kick=Live.Component(player.vehicleBase,typeof(CarKicker)) as CarKicker ??
                Live.Component(obj,typeof(CarKicker)) as CarKicker;
            var body=kick?.carRigidbody;
            var winch=Live.VehicleWinch(player.vehicleBase) as VehicleWinchSystem;
            if (body==null || winch==null || !Live.Same(body,player.vehicleBase.cachedRigidbody) ||
                !Live.Same(kick.Object,obj) || !Live.Same(kick.vehicleInput?.Object,obj)) return;
            var action=GameInput.PlayerInputActions.m_Driving_PushCar;
            if (action==null || !action.enabled || StockExercise.Top<StateGame>()==null) return;
            if (output==null)
            {
                session=run;
                output=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
            }
            if (sequence>=2400) throw new InvalidOperationException("Stock trace limit.");
            var input=player.CurrentFrameInput;
            int support=0;
            float up=1,totalUp=0;
            foreach (var wheel in player.vehicleBase.wheelState)
            {
                if (wheel.wheelCol==null || !wheel.grounded || !wheel.enabled) continue;
                ++support;
                up=MathF.Min(up,wheel.wheelContact.normal.y);
                totalUp+=wheel.wheelContact.normal.y;
            }
            var ignition=Live.Component(player.vehicleBase,typeof(CarIgnition)) as CarIgnition ??
                Live.Component(obj,typeof(CarIgnition)) as CarIgnition;
            var dynamics=Live.Component(player.vehicleBase,typeof(Il2CppVehiclePhysics.VPVehicleToolkit))
                as Il2CppVehiclePhysics.VPVehicleToolkit;
            var control=Live.Component(player.vehicleBase,typeof(FunselektorFusionVPStandardInput))
                as FunselektorFusionVPStandardInput ?? Live.Component(obj,typeof(FunselektorFusionVPStandardInput))
                as FunselektorFusionVPStandardInput;
            var status=control?.networkedVehicleStatus ??
                Live.Component(obj,typeof(NetworkedVehicleStatus)) as NetworkedVehicleStatus;
            var drivetrain=new
            {
                status=status==null ? null : new
                {
                    status.EngineRunning, status.EngineRpm, status.EngineFuelRate, status.ThrottleValue,
                    status.GearboxGear, status.HandbrakeSet, status.VehicleSpeed, status.WheelsMaxBrakeTorque
                },
                controller=control==null ? null : new
                {
                    locked=(bool)control.drivelineLocked, enabled=(bool)control.inputIsEnabled,
                    control.motion, control.SelectedManualGear
                },
                started=ignition?.IsEngineStarted,
                cranking=ignition?.IsEngineStarting,
                running=ignition==null ? (bool?)null : (bool)ignition.EngineRunning,
                blocked=ignition==null ? (bool?)null : (bool)ignition.EngineStartBlocked,
                ignitionHeld=GameInput.PlayerInputActions.m_Driving_Ignition?.IsPressed(),
                rpm=dynamics?.engineRpm,gear=dynamics?.engagedGear,stalled=dynamics?.hasEngineStalled,
                toolkitStarted=dynamics?.isEngineStarted,
                gas=Il2CppVehiclePhysics.VPVehicleToolkit.GetThrottle(player.vehicleBase),
                clutch=Il2CppVehiclePhysics.VPVehicleToolkit.GetClutch(player.vehicleBase),
                brake=Il2CppVehiclePhysics.VPVehicleToolkit.GetBrake(player.vehicleBase),
                handbrake=Il2CppVehiclePhysics.VPVehicleToolkit.GetHandbrake(player.vehicleBase)
            };
            var row=new
            {
                drivetrain,run, calls, sequence=++sequence, owner=runner.LocalPlayer.RawEncoded, truck=obj.Id.Raw,
                time=Time.fixedTimeAsDouble, step=Time.fixedDeltaTime, tick=runner.Tick.Raw,
                inputTick=player.FrameInputTick, driving=true, held=action.IsPressed(),
                phase=action.phase.ToString(), performed=action.triggered,
                confirmed=player.lastConfirmedInput.Buttons.IsSet((int)NetworkInputData.VehicleButtons.CarKick),
                bit=input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.CarKick),
                throttle=input.Throttle, steering=input.Steering,brake=input.Brake,
                park=kick.vehicleInput.handbrakeState.ToString(),trying=input.IsTryingToDrive,
                gas=GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed(),gravity=At(Physics.gravity),
                parkBit=input.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake),
                pending=kick.vehicleInput.buttons.IsSet((int)NetworkInputData.VehicleButtons.CarKick),
                cable=winch.WinchIsAttached, dynamicBody=!body.isKinematic, authority=obj.HasStateAuthority,
                support,up,meanUp=support>0?totalUp/support:0, mass=body.mass, position=At(body.position),center=At(body.worldCenterOfMass),
                forward=At(body.transform.forward), right=At(body.transform.right), roof=At(body.transform.up),
                linear=At(body.linearVelocity), angular=At(body.angularVelocity),
                last=kick.lastKickTime, strength=kick.kickStrength, scale=kick.KickMultiplier,
                cooldown=kick.kickCooldown, maxSpeed=kick.kickMaxSpeed
            };
            output.WriteLine(JsonSerializer.Serialize(row));
            if (sequence%20==0) output.Flush();
        }
        catch (Exception error)
        {
            output?.WriteLine(JsonSerializer.Serialize(new {run,fault=error.GetType().Name}));
            Stop();
        }
    }

    private static object Receipt(ToolOutcome? receipt)
    {
        if (receipt is not ToolOutcome r) return null;
        var use=r.Value;
        return new { actor=r.Player,sequence=r.Sequence,attempt=use.Attempt,item=use.Item,
            home=use.Inventory.NetworkId,target=use.Target.NetworkId,
            homeGeneration=use.Inventory.Generation,targetGeneration=use.Target.Generation,
            eye=new Point(use.Origin.X,use.Origin.Y,use.Origin.Z),
            contact=new Point(use.Contact.X,use.Contact.Y,use.Contact.Z),
            status=r.Status.ToString(),quantity=r.Quantity,damage=r.Damage };
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        var crew=active?.Host;
        if (crew?.Complete!=true || player?.Object==null || !player.Object.IsValid ||
            !player.Object.HasInputAuthority || player.Object.InputAuthority.RawEncoded!=crew.Bus.Current.Me ||
            active.Runner==null || !Live.Same(player.Object.Runner,active.Runner)) return null;
        var actions=crew.Module<VehicleActionsModule>();
        if (actions==null) return null;
        var tools=crew.Module<HookModule>()?.PortablePreview;
        var repair=StockExercise.Top<StateCarRepair>();
        var placement=StockExercise.Top<StateTerrainObjectPlacement>();
        var list=new List<object>();
        var buttons=repair?.contextUICarRepair?.CarRepairButtons;
        if (buttons!=null)
        {
            foreach (var b in buttons)
            {
                var node=b?.WorldTrackingRectTransform;
                var tracked=node?.transformToTrack;
                var root=node?.trackedObjectRoot;
                var btn=b?.Button;
                var target=(root ?? tracked)?.GetComponentInParent<FusionPlayer>()?.Object;
                list.Add(new { root=root!=null ? At(root.position) : (Point?)null,
                    tracked=tracked!=null ? At(tracked.position) : (Point?)null,
                    target=target?.InputAuthority.RawEncoded, truck=target?.Id.Raw,
                    active=btn?.isActiveAndEnabled, enabled=btn?.IsInteractable() });
            }
        }
        var damage=Live.Component(player.vehicleBase,typeof(CarDamageSystem)) as CarDamageSystem ??
            Live.Component(player.Object,typeof(CarDamageSystem)) as CarDamageSystem;
        var body=player.vehicleBase.cachedRigidbody;
        return new
        {
            frame=Time.frameCount, time=Time.fixedTimeAsDouble, truck=player.Object.Id.Raw,
            owner=player.Object.InputAuthority.RawEncoded, authority=player.Object.HasStateAuthority,
            generation=Live.Get(active,"self") is CrewState state ? state.Home.Generation : 0u,
            damage=damage?.DamageAmount, maxDamage=damage?.MaxDamageAmount,
            actor=Actor(actions), inventory=Inventory(player),
            item=tools?.ItemId, quantity=tools?.Available, tool=tools?.Screen.ToString(),
            repairSelectable=StockExercise.Top<StateSelectTool>()!=null && RepairSetup.Selectable(),
            canRepair=actions.ReadyToRepair, repairRange=repair?.maxRepairRange, buttons=list,
            car=At(player.vehicleBase.transform.position),
            source=placement?.playerCarTransform!=null ? At(placement.playerCarTransform.position) : (Point?)null,
            canPush=actions.CanPush,
            dynamicBody=body!=null && !body.isKinematic,
            linear=body==null ? (Point?)null : At(body.linearVelocity),
            angular=body==null ? (Point?)null : At(body.angularVelocity),
            pushes=actions.Pushes, receipt=Receipt(actions.LastRepair)
        };
    }
}
