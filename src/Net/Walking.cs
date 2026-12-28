#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

internal sealed partial class CrewAuthority
{
    // Root-to-hand offset plus reach and a small allowance for the pose interval.
    // D and F still have to resolve the real socket, range and target locally.
    private const float ReachM = 3.5f, MaxDistanceM = WinchReadback.MaxOperatorDistanceM;
    private readonly Dictionary<int, Request> carries = new();
    private readonly Dictionary<int, (long time,float budget)> travel = new();
    private readonly Dictionary<int, Pose> poses = new();
    private readonly Dictionary<int, uint> publicSequences = new();

    private uint NextSequence(int player)
        => publicSequences[player] = checked(publicSequences.GetValueOrDefault(player)+1);

    public bool Walk(int player, Pose pose)
    {
        if (pose.Player != player || falling.ContainsKey(player) || !members.TryGetValue(player,out var m) || m.Mode != Mode.Walking ||
            !Finite(pose.Position) || !float.IsFinite(pose.Yaw) || !float.IsFinite(pose.SpeedMps) ||
            pose.SpeedMps is < 0 or > 15 || !travel.TryGetValue(player,out var last)) return false;
        float remaining = Math.Min(18,last.budget + (time-last.time)*.012f);
        var b = pose.Position;
        if(!TerrainDistance(m,pose,time-last.time,out var distance,out var speed,out var swim)) return false;
        remaining -= distance;
        if (remaining < 0) return false;
        CommitTerrain(pose,speed,swim);
        travel[player] = (time,remaining);
        members[player] = m with { Position = b };
        if (carries.TryGetValue(player,out var carry) &&
            !Near(b,trucks[carry.Intent.Truck].Position,MaxDistanceM)) Drop(player);
        poses[player] = pose with { Carrying = carries.ContainsKey(player) };
        SampleContact(pose);
        send(null,poses[player]);
        return true;
    }

    private void Drop(int player)
    {
        if (!carries.Remove(player,out var carry)) return;
        // Reserve one public sequence for the authoritative cancellation. The
        // next raw client sequence is still accepted by the independent watermark.
        var cancel = new Request(epoch,player,NextSequence(player),
            new Intent(ActionKind.CancelHook,carry.Intent.Truck));
        Decide(cancel,true);
    }

    private void DropTruck(Truck key)
    {
        foreach (var pair in carries.ToArray())
            if (pair.Value.Intent.Truck == key) Drop(pair.Key);
    }

    private static bool NoVehicle(Target t) => t.Destination == default &&
        t.DestinationSocket == 0 && t.DestinationLocal == default;

    // Check both generations before dispatch. Only the game can confirm the
    // destination slot, line and range against the current rigidbody pose.
    private bool Anchor(Truck source, Target t) => t.Kind switch
    {
        TargetKind.Tree or TargetKind.World => t.ObjectId == 0 && NoVehicle(t),
        TargetKind.Portable => t.ObjectId != 0 && NoVehicle(t),
        TargetKind.Vehicle => t.ObjectId == 0 && t.Destination.NetworkId != source.NetworkId &&
            t.Destination.Generation != 0 && trucks.ContainsKey(t.Destination) &&
            t.DestinationSocket is >= 1 and <= 128 && Finite(t.DestinationLocal),
        _ => false
    };

    private string? InvalidHook(Request r, CrewState member, TruckView truck)
    {
        var i = r.Intent;
        var t = i.Target;
        if (member.Mode != Mode.Walking || !Near(member.Position,truck.Position,MaxDistanceM) ||
            !Finite(t.World) || t.Socket is < 1 or > 128 || i.Cable != 0 || i.Seat != 0)
            return "Hook out of reach";
        if (cables.GetValueOrDefault(i.Truck).Attached) return "Cable already attached";
        if (i.Kind==ActionKind.TakeHook && poses.TryGetValue(r.Sender,out var rider) && rider.Grip!=default)
            return "Let go of the vehicle first";
        // A manual point selection uses the game's reach from the
        // socket. The driver resolves the current point again using the game.
        // A physical carry still needs a reachable hook close to the walker.
        if (i.Kind == ActionKind.Clip && i.Ref == 1)
        {
            if (!Anchor(i.Truck,t)) return "Invalid selection";
            foreach (var hold in carries)
            {
                if (hold.Key == r.Sender)
                {
                    if (hold.Value.Intent.Truck != i.Truck || hold.Value.Intent.Target.Socket != t.Socket)
                        return "Use the hook in your hand";
                }
                else if (hold.Value.Intent.Truck == i.Truck) return "Hook already in hand";
            }
            return null;
        }
        if (i.Ref != 0 || !Near(t.World,member.Position,ReachM)) return "Hook out of reach";
        if (i.Kind == ActionKind.TakeHook)
        {
            if (!NoVehicle(t) || t.Kind != TargetKind.None || t.ObjectId != 0 || !Near(t.World,truck.Position,6) ||
                carries.ContainsKey(r.Sender) || carries.Values.Any(x => x.Intent.Truck == i.Truck))
                return "Socket unavailable";
            return null;
        }
        if (!carries.TryGetValue(r.Sender,out var carry) || carry.Intent.Truck != i.Truck ||
            carry.Intent.Target.Socket != t.Socket) return "Pick up this hook first";
        return Anchor(i.Truck,t) ? null : "Invalid anchor";
    }
}

public sealed partial class NetworkModule
{
    private (Pose Value,long At)? lastPose;

    private void LocalWalk(LocalPose update)
    {
        var pose = update.Value;
        if (!started || pose.Player != me) return;
        long now = crew.Current.NowMs;
        if (lastPose is { } sent)
        {
            // Stationary duplicates share a reliable stream with motor releases.
            // Stay below RemoteMotion's 600 ms reset. Compare with the last send
            // so a turn, carry change or vertical step can resume at 10 Hz.
            int interval = pose.SpeedMps == 0 && pose == sent.Value ? 400 : 100;
            if (now - sent.At < interval) return;
        }
        if (host)
        {
            if (!authority!.Walk(me,pose)) return;
        }
        else
        {
            if (!Paired(hostId)) return;
            Send(hostId,pose);
        }
        lastPose = (pose,now);
    }
}
