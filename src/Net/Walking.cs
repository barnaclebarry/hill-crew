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
    private const float ReachM = 3.5f, MaxDistanceM = 60;
    private readonly Dictionary<int, Request> carries = new();
    private readonly Dictionary<int, (long time,float budget)> travel = new();
    private readonly Dictionary<int, Pose> poses = new();
    private readonly Dictionary<int, uint> publicSequences = new();

    private uint NextSequence(int player)
        => publicSequences[player] = checked(publicSequences.GetValueOrDefault(player)+1);

    public bool Walk(int player, Pose pose)
    {
        if (pose.Player != player || !members.TryGetValue(player,out var m) || m.Mode != Mode.Walking ||
            !Finite(pose.Position) || !float.IsFinite(pose.Yaw) || !float.IsFinite(pose.SpeedMps) ||
            pose.SpeedMps is < 0 or > 15 || !travel.TryGetValue(player,out var last)) return false;
        float remaining = Math.Min(18,last.budget + (time-last.time)*.012f);
        var a = m.Position;
        var b = pose.Position;
        float x = a.X-b.X, y = a.Y-b.Y, z = a.Z-b.Z;
        remaining -= MathF.Sqrt(x*x + y*y + z*z);
        if (remaining < 0) return false;
        travel[player] = (time,remaining);
        members[player] = m with { Position = b };
        if (carries.TryGetValue(player,out var carry) &&
            !Near(b,trucks[carry.Intent.Truck].Position,MaxDistanceM)) Drop(player);
        poses[player] = pose with { Carrying = carries.ContainsKey(player) };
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
        CancelPlant(player);
    }

    private void CancelPlant(int player)
    {
        foreach (var pair in prompts.ToArray())
        {
            var r = pair.Value.value.Request;
            if (r.Sender == player && r.Intent.Kind is ActionKind.Plant or ActionKind.Clip)
                CancelPrompt(pair.Key,"Hook released");
        }
    }

    private void DropTruck(Truck key)
    {
        foreach (var pair in carries.ToArray())
            if (pair.Value.Intent.Truck == key) Drop(pair.Key);
    }

    private string? InvalidHook(Request r, CrewState member, TruckView truck)
    {
        var i = r.Intent;
        var t = i.Target;
        if (member.Mode != Mode.Walking || !Near(t.World,member.Position,ReachM) ||
            !Near(member.Position,truck.Position,MaxDistanceM) || !Finite(t.World) ||
            t.Socket is < 1 or > 256) return "Hook out of reach";
        if (cables.GetValueOrDefault(i.Truck).Attached) return "Cable already attached";
        if (i.Kind == ActionKind.TakeHook)
        {
            if (t.Kind != TargetKind.None || t.ObjectId != 0 || !Near(t.World,truck.Position,6) ||
                carries.ContainsKey(r.Sender) || carries.Values.Any(x => x.Intent.Truck == i.Truck))
                return "Socket unavailable";
            return null;
        }
        if (!carries.TryGetValue(r.Sender,out var carry) || carry.Intent.Truck != i.Truck ||
            carry.Intent.Target.Socket != t.Socket) return "Pick up this hook first";
        if (i.Kind == ActionKind.Plant)
            return t.Kind == TargetKind.Ground && t.ObjectId == 0 ? null : "Invalid placement";
        return (t.Kind == TargetKind.Tree && t.ObjectId == 0) ||
            (t.Kind == TargetKind.Portable && t.ObjectId != 0) ? null : "Invalid anchor";
    }
}

public sealed partial class NetworkModule
{
    private long nextPose;

    private void LocalWalk(LocalPose update)
    {
        if (!started || update.Value.Player != me || crew.Current.NowMs < nextPose) return;
        nextPose = crew.Current.NowMs + 100;
        if (host) authority!.Walk(me,update.Value);
        else Send(hostId,update.Value);
    }
}
