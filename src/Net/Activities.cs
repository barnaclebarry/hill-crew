#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

internal sealed partial class CrewAuthority
{
    private readonly Dictionary<int,(LampAim aim,long at)> lights = new();
    private readonly Dictionary<int,(ShoveApplied push,long at)> pushes = new();
    private readonly Dictionary<Truck,RadioState> radios = new();
    private readonly Dictionary<int,long> lastStep = new(), lastTool = new();
    private readonly Dictionary<int,uint> toolWatermark = new();
    private readonly Dictionary<Truck,long> ignition = new();
    private uint activitySerial;
    private uint NextActivity() => checked(++activitySerial);
    private static bool Unit(Vec v) => Finite(v) && v.X*v.X+v.Y*v.Y+v.Z*v.Z is >=.96f and <=1.04f;

    internal bool Activity(int player,object input,long now)
    {
        if (now<time || !members.TryGetValue(player,out var actor)) return false;
        if(input is Wear dyes) return Appearance(player,dyes,now);
        if(input is WheelSpray mist) return Spray(player,mist,now);
        if(falling.ContainsKey(player)) return false;
        bool walking=actor.Mode==Mode.Walking && !Swimming(player);
        bool Approachable(Truck key,Vec contact) => walking && trucks.TryGetValue(key,out var target) &&
            Finite(contact) && Near(actor.Position,contact,ReachM) && Near(contact,target.Position,6);
        switch (input)
        {
            case BrakeHold brake:
                return PassengerBrake(actor,brake,now);
            case TrailSignal trail:
                return ObserveTrail(actor,trail,now);
            case LampAim lamp:
                if (actor.Mode==Mode.Driving || !Finite(lamp.Direction) || lamp.On && !Unit(lamp.Direction)) return false;
                if (lamp.On)
                {
                    if (lights.TryGetValue(player,out var prior) && now-prior.at<40) return false;
                    lights[player]=(lamp,now);
                }
                else if (!lights.Remove(player)) return false;
                send(null,new LampState(player,lamp,false));
                return true;
            case Footstep foot:
                bool swimming=actor.Mode==Mode.Walking && Swimming(player);
                if ((!walking && !swimming) || foot.Kind>GroundKind.ShallowWater ||
                    !(foot.Strength is >0 and <=1.5f) || !Near(actor.Position,foot.World,2.25f) ||
                    lastStep.TryGetValue(player,out var previous) && now-previous<(swimming ? 180 : 45)) return false;
                if (swimming)
                {
                    var pose=poses[player];
                    // Only hand impacts beside the swimmer at the observed waterline.
                    if (foot.Kind!=GroundKind.ShallowWater || foot.Landing || foot.Strength>1 ||
                        MathF.Abs(foot.World.Y-pose.SurfaceY)>.15f ||
                        !Near(foot.World with {Y=pose.Position.Y},pose.Position,1)) return false;
                }
                lastStep[player]=now;
                send(null,new StepHeard(player,foot,NextActivity()));
                return true;
            case Shove shove:
                if (!shove.Active) return EndPush(player,shove.Truck);
                if (!Approachable(shove.Truck,shove.Contact) || carries.ContainsKey(player) ||
                    !Unit(shove.Direction) || MathF.Abs(shove.Direction.Y)>.15f) return false;
                uint sequence;
                if (pushes.TryGetValue(player,out var entry))
                {
                    if (entry.push.Value.Truck!=shove.Truck || now-entry.at<40) return false;
                    sequence=entry.push.Sequence;
                }
                else sequence=NextActivity();
                var update=new ShoveApplied(player,sequence,shove);
                pushes[player]=(update,now);
                send(null,update);
                return true;
            case ToolUse tool:
                // Only an acting player can use their own inventory. The
                // native item and damage UI still decides and consumes locally.
                if (tool.Attempt==0 || tool.Attempt<=toolWatermark.GetValueOrDefault(player)) return false;
                toolWatermark[player]=tool.Attempt;
                if (tool.Inventory!=actor.Home || !Approachable(tool.Target,tool.Contact) ||
                    !Near(actor.Position,tool.Origin,2.25f) || carries.ContainsKey(player) ||
                    lastTool.TryGetValue(player,out var last) && now-last<350) return false;
                lastTool[player]=now;
                send(player,new ToolGrant(player,NextActivity(),tool));
                return true;
            case IgnitionRequest starter:
                if (!walking || !trucks.TryGetValue(starter.Truck,out var car) ||
                    !Near(actor.Position,car.Position,BoardingM) || MathF.Abs(car.SpeedMps)>ParkedMps ||
                    ignition.TryGetValue(starter.Truck,out var lastKey) && now-lastKey<500) return false;
                ignition[starter.Truck]=now;
                send(car.Driver,new IgnitionAccepted(player,NextActivity(),starter.Truck));
                return true;
            case RadioChoice choice:
                if (actor.Mode is not (Mode.Driving or Mode.Riding) ||
                    actor.Current!=choice.Truck || !trucks.ContainsKey(choice.Truck) ||
                    choice.Album is <0 or >1023 || choice.Track is <0 or >4095) return false;
                if (radios.TryGetValue(choice.Truck,out var current) && !choice.Restart &&
                    (current.Value with {Restart=false})==choice) return false;
                var accepted=new RadioState(player,NextActivity(),choice,false);
                radios[choice.Truck]=accepted;
                Cabin(accepted);
                return true;
        }
        return false;
    }

    private void Cabin(RadioState state)
    {
        foreach(var actor in members.Values)
            if(actor.Mode!=Mode.Walking && actor.Current==state.Value.Truck) send(actor.Player,state);
    }

    private bool EndPush(int player,Truck truck)
    {
        if (!pushes.TryGetValue(player,out var old) || old.push.Value.Truck!=truck) return false;
        pushes.Remove(player);
        send(null,old.push with { Value=old.push.Value with { Active=false } });
        return true;
    }

    private void EndLight(int player)
    {
        if (lights.Remove(player)) send(null,new LampState(player,default,false));
    }

    private void ExpireActivities()
    {
        ExpireBrakes();
        if (pushes.Count!=0)
            foreach (var (player,old) in pushes.ToArray())
                if (time-old.at>=350 || !members.TryGetValue(player,out var actor) || actor.Mode!=Mode.Walking ||
                    !Near(actor.Position,old.push.Value.Contact,ReachM)) EndPush(player,old.push.Value.Truck);
        // Lamp aim refreshes periodically. Recover from a lost off edge or a
        // disappearing sender without preserving a beam for the full session.
        if(lights.Count!=0)
            foreach(var entry in lights.ToArray())
                if(time-entry.Value.at>=1500) EndLight(entry.Key);
    }

    private void ClearActivities(int player,Truck truck)
    {
        RetireBrakes(player,truck);
        attempts.Remove(truck);
        EndLight(player);
        lastStep.Remove(player);
        lastTool.Remove(player);
        toolWatermark.Remove(player);
        ignition.Remove(truck);
        radios.Remove(truck);
        foreach (var pair in pushes.ToArray())
            if (pair.Key==player || pair.Value.push.Value.Truck==truck)
                EndPush(pair.Key,pair.Value.push.Value.Truck);
    }

    private void ActivityTransition(CrewState before,CrewState after)
    {
        if (before.Mode==after.Mode && before.Current==after.Current && before.Seat==after.Seat) return;
        if (before.Mode==Mode.Riding) ReleaseBrake(before.Player);
        if (before.Mode==Mode.Driving) EndTrail(before.Current);
        if (after.Mode==Mode.Riding) ShowTrail(after);
        if (pushes.TryGetValue(after.Player,out var previous)) EndPush(after.Player,previous.push.Value.Truck);
        if (after.Mode==Mode.Driving) EndLight(after.Player);
        bool entering=after.Mode!=Mode.Walking;
        var seat=entering ? after : before;
        if (trucks.ContainsKey(seat.Current))
            send(null,new DoorClosed(after.Player,seat.Current,seat.Seat,entering,NextActivity()));
        if (entering && radios.TryGetValue(after.Current,out var source))
            send(after.Player,Snapshot(source));
    }

    private static RadioState Snapshot(RadioState s) => s with { Snapshot=true, Value=s.Value with {Restart=false} };

    private void ActivitySnapshot(int player)
    {
        foreach(var row in worn) send(player,new WearState(row.Key,row.Value.dyes,true));
        if(members.TryGetValue(player,out var rider)) ShowTrail(rider);
        foreach (var light in lights) send(player,new LampState(light.Key,light.Value.aim,true));
        if (members.TryGetValue(player,out var actor) && actor.Mode!=Mode.Walking &&
            radios.TryGetValue(actor.Current,out var radio)) send(player,Snapshot(radio));
    }
}

public sealed partial class NetworkModule
{
    private void BindActivities()
    {
        subscriptions.Add(crew.On<LampAim>(LocalActivity));
        subscriptions.Add(crew.On<Footstep>(LocalActivity));
        subscriptions.Add(crew.On<Shove>(LocalActivity));
        subscriptions.Add(crew.On<ToolUse>(LocalActivity));
        subscriptions.Add(crew.On<EngineReading>(reading=>
        {
            if (host && reading.Serial!=0 && views.ContainsKey(reading.Truck)) Broadcast(reading);
        }));
        subscriptions.Add(crew.On<IgnitionRequest>(LocalActivity));
        subscriptions.Add(crew.On<RadioChoice>(LocalActivity));
        subscriptions.Add(crew.On<TrailSignal>(LocalActivity));
        subscriptions.Add(crew.On<BrakeHold>(LocalActivity));
    }

    private void LocalActivity<T>(T value) where T:struct
    {
        EnsureStarted();
        if (host) authority!.Activity(me,value,crew.Current.NowMs);
        else if (Paired(hostId)) Send(hostId,value);
    }
}
