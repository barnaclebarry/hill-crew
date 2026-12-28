using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace HillCrew.Local;

// Observe stock driver's handbrake sampling, passenger renewals and the
// independently confirmed Fusion packet. No setter or gameplay method here.
internal static class PassengerBrakeTrial
{
    private const int Limit=1024;
    private static readonly ConditionalWeakTable<CrewBus,Listener> listeners=new();
    private static Action<string> append;
    private static string run,role;
    private static int thread,sequence,owner,lastTick;
    private static uint truck;
    private static long lastMs,next;
    private static bool? native;
    private static bool convoy;
    private static long sampleUntil;
    // Resolve the release edge inside the existing 450 ms deadline.
    // The four-window run sampled 373 ms still held, then 473 ms off.
    // Spend extra frames only on peers with an actual brake event.
    internal static bool Tracking => Enabled && convoy && Environment.TickCount64<sampleUntil;
    private static bool Enabled => append!=null && Environment.CurrentManagedThreadId==thread;

    private static WeakReference<CrewBus> releasing;
    private static uint epoch;
    private static long watchUntil;
    private static Truck watched;
    private static int sampledTick;

    // At 43 FPS a 27 ms interval skips alternate frames. Between full samples
    // watch only the releasing rider's truck for a new Fusion confirmation.
    // Never inspect the bit to decide whether to take an observation.
    internal static bool ConfirmationChanged(long now)
    {
        if (!convoy || !Enabled || now>watchUntil || releasing==null ||
            !releasing.TryGetTarget(out var bus) || bus.Current.Epoch!=epoch) return false;
        try
        {
            if (bus.FindTruck(watched) is not VehicleBase car || car==null) return false;
            var player=car.CachedFusionPlayer;
            var obj=player?.Object;
            return obj!=null && obj.IsValid && obj.Id.Raw==watched.NetworkId &&
                !obj.HasInputAuthority && !obj.HasStateAuthority && obj.Runner!=null &&
                obj.Runner.IsRunning && !obj.Runner.IsResimulation &&
                player.lastConfirmedInputTick!=sampledTick;
        }
        catch (Exception) { return false; }
    }

    internal static void Watch(HarmonyLib.Harmony harmony,Action<string> save,bool fleet=false)
    {
        if (append!=null || sequence!=0 || save==null) return;
        run=Environment.GetEnvironmentVariable("HILL_FIELD_RUN");
        role=Environment.GetEnvironmentVariable("HILL_FIELD_ROLE");
        if (!Guid.TryParseExact(run,"N",out _) ||
            role is not ("Host" or "Guest") && !(fleet && role is ("Third" or "Fourth"))) return;
        thread=Environment.CurrentManagedThreadId;
        convoy=fleet;
        append=save;
        try
        {
            // The IL2CPP build may inline UpdateHandbrakeInput. Observe the
            // completed outgoing packet before any Hill Crew edits instead.
            // No setters or patches on the game's handbrake path.
            var method=AccessTools.DeclaredMethod(typeof(GameSession),nameof(GameSession.Filter),
                new[]{typeof(object),typeof(object),typeof(long)}) ?? throw new MissingMethodException();
            harmony.Patch(method,prefix:new HarmonyMethod(typeof(PassengerBrakeTrial),nameof(Stock)));
            Row("watch",new {source="outgoing before filter"});
        }
        catch(Exception) { Row("unsupported",null); }
    }

    private static void Row(string action,object data)
    {
        if (!Enabled || sequence>=Limit) return;
        try
        {
            if (convoy && action is ("request" or "accepted")) sampleUntil=Environment.TickCount64+850;
            if (++sequence==Limit) { action="truncated"; data=null; }
            append(JsonSerializer.Serialize(new
            {
                run,role,pid=Environment.ProcessId,sequence,
                atMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),action,data
            }));
            if (sequence==Limit) append=null;
        }
        catch(Exception) { append=null; }
    }

    private static bool Parking(NetworkInputData data) =>
        data.Buttons.IsSet((int)NetworkInputData.VehicleButtons.ParkingBrake);

    private static void Stock(object __0,object __1)
    {
        if (!Enabled || __0 is not VehicleInput input || __1 is not NetworkInputData packet) return;
        try
        {
            var obj=input.Object;
            if (obj==null || !obj.IsValid || !obj.HasInputAuthority || obj.Id.Raw==0 ||
                obj.Runner==null || !obj.Runner.IsRunning || obj.Runner.IsResimulation ||
                obj.Runner.LocalPlayer.RawEncoded!=obj.InputAuthority.RawEncoded) return;
            owner=obj.InputAuthority.RawEncoded;
            lastMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lastTick=obj.Runner.Tick.Raw;
            if (native==Parking(packet) && lastMs<next && truck==obj.Id.Raw) return;
            next=lastMs+500;
            truck=obj.Id.Raw;
            native=Parking(packet);
            Row("stock",new {owner,truck,tick=lastTick,parking=native,brake=input.handbrakeState.ToString(),
                throttle=packet.Throttle,pedal=packet.Brake,steering=packet.Steering});
        }
        catch(Exception) { Row("fault",null); }
    }

    private sealed class Listener
    {
        internal Listener(CrewBus bus)
        {
            bus.On<BrakeHold>(h=>
            {
                if (convoy && Enabled && !h.Held)
                {
                    releasing=new(bus);
                    epoch=bus.Current.Epoch;
                    watched=h.Truck;
                    watchUntil=Environment.TickCount64+500;
                }
                Notice("request",bus.Current.Me,h);
            });
            bus.On<BrakeState>(s=>Notice("accepted",s.Player,s.Value));
        }

        private static void Notice(string action,int player,BrakeHold h)
        {
            if (Enabled) Row(action,new {player,truck=h.Truck.NetworkId,generation=h.Truck.Generation,
                seat=h.Seat,serial=h.Sequence,held=h.Held});
        }
    }

    internal static object Sample(GameSession active)
    {
        if (!Enabled) return null;
        try
        {
            var host=active?.Host;
            if (host?.Complete!=true || host.Module<SeatModule>() is not SeatModule seats ||
                Live.Get(active,"self") is not CrewState me || me.Player!=host.Bus.Current.Me) return null;
            var bus=host.Bus;
            if (!listeners.TryGetValue(bus,out _)) listeners.Add(bus,new Listener(bus));
            var target=me.Mode==Mode.Walking ? me.Home : me.Current;
            if (bus.FindTruck(target) is not VehicleBase car || car==null) return null;
            var player=car.CachedFusionPlayer;
            var obj=player?.Object;
            if (obj==null || !obj.IsValid || obj.Id.Raw!=target.NetworkId || target.Generation==0 ||
                !Live.Same(obj.Runner,active.Runner) || obj.Runner.IsResimulation ||
                !Live.Same(player.vehicleBase,car)) return null;
            var body=player.rigidbody ?? car.cachedRigidbody;
            if (body==null) return null;
            var accepted=new List<int>();
            if (Live.Get(seats,"actors") is not Dictionary<int,CrewState> actors) return null;
            foreach (int id in actors.Keys)
                if (Live.Call(seats,"Active",id,target,bus.Current.NowMs) is true) accepted.Add(id);
            // State authority consumes the current frame even for a remote
            // driver's truck. Its last-confirmed packet can stay empty.
            // An observing client still needs the replicated confirmation.
            bool local=obj.HasInputAuthority,stateAuthority=obj.HasStateAuthority;
            bool current=local || stateAuthority;
            var frameInput=player.CurrentFrameInput;
            var confirmed=player.lastConfirmedInput;
            var confirmedTick=player.lastConfirmedInputTick;
            if (convoy && !current) sampledTick=confirmedTick;
            var data=current ? frameInput : confirmed;
            var input=(Live.VehicleWinch(car) as VehicleWinchSystem)?.vehicleInput;
            var keyboard=Live.Get(Live.TypeOf("UnityEngine.InputSystem.Keyboard") ??
                Live.TypeOf("Il2CppUnityEngine.InputSystem.Keyboard"),"current");
            return new
            {
                frame=Time.frameCount, me=me.Player, seat=me.Seat,truck=target.NetworkId,generation=target.Generation,
                driver=obj.InputAuthority.RawEncoded, local, stateAuthority, speed=body.linearVelocity.magnitude,
                inputTick=current ? player.FrameInputTick : confirmedTick,
                frameTick=player.FrameInputTick,confirmedTick,
                frameBrake=Parking(frameInput),confirmedBrake=Parking(confirmed),
                parking=Parking(data), throttle=data.Throttle, pedal=data.Brake,
                gas=local && GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed(),
                parkKey=local && GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_ParkingBrake.IsPressed(),
                physicalHandbrake=VPVehicleToolkit.GetHandbrake(car),physicalPedal=VPVehicleToolkit.GetBrake(car),
                steering=data.Steering, brake=input?.handbrakeState.ToString(),accepted,
                stock=local && owner==me.Player && truck==target.NetworkId ? native : null,
                stockTick=lastTick, stockAgeMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-lastMs,
                g=Live.Get(Live.Get(keyboard,"gKey"),"isPressed") as bool?,
                binding=active.Control(LocalButton.PassengerBrake)=="G",
                prompt=active.BrakePrompt.Length!=0, shown=seats.BrakeSources.Length!=0
            };
        }
        catch(Exception e) { return new {issue=e.GetBaseException().GetType().Name}; }
    }
}
