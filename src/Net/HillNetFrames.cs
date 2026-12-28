#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Net;

// The two original channels share one reliable Fusion connection. A single
// display frame can contain several players' footsteps, poses and indicators.
// Keep the ordinary packet bytes, sequence numbers and sender checks. Control
// messages never wait for the presentation timer and never enter this channel.
public sealed partial class HillNetTransport
{
    private const string Presentation = "HillCrew.view.v1";
    // Version, epoch and connection generation are identical for all parts.
    private const int Prefix = 1+4+8, MaxParts = 10, IntervalMs = 100;
    private bool grouped;
    private readonly Dictionary<int,Outgoing> outgoing = new();

    private static bool Observation(object value) => value is Pose or Footstep or StepHeard or
        EngineReading or LampAim { On:true } or LampState { Value.On:true, Snapshot:false };

    private bool CanGroup(int peer,object player) => grouped && Supports(peer,player,Presentation) &&
        Supports(peer,player,Commands) && Supports(peer,player,Poses);

    private sealed class Outgoing
    {
        internal readonly List<(byte[] Bytes,bool Pose)> Parts = new(MaxParts);
        internal int Size = 1+Prefix;
        internal long First, LastPose = -IntervalMs;
        internal bool HasPose;
    }

    internal void ForgetPeer(int peer) => outgoing.Remove(peer);

    internal void SendPacket(int peer,Wire.Packet packet,long now)
    {
        byte[] bytes=Wire.Encode(packet);
        bool pose=packet.Value is Pose;
        if (disposed || !players.TryGetValue(peer,out var player)) return;
        try
        {
            outgoing.TryGetValue(peer,out var q);
            if (q!=null && q.Parts.Count>0 &&
                !bytes.AsSpan(0,Prefix).SequenceEqual(q.Parts[0].Bytes.AsSpan(0,Prefix)))
            {
                // Never flush a previous generation to a returning player.
                outgoing.Remove(peer);
                q=null;
            }
            if (!Observation(packet.Value) || !CanGroup(peer,player))
            {
                if (q!=null) Flush(peer,q,now);
                Send(peer,bytes,pose);
                return;
            }
            if (q==null) outgoing[peer]=q=new Outgoing();
            int extra=1+bytes.Length-Prefix;
            if (q.Size+extra>Wire.MaxBytes || q.Parts.Count==MaxParts) Flush(peer,q,now);
            if (q.Size+extra>Wire.MaxBytes) { Send(peer,bytes,pose); return; }
            if (q.Parts.Count==0) q.First=now;
            q.Parts.Add((bytes,pose));
            q.Size+=extra;
            q.HasPose|=pose;
            // Align on a real 10 Hz pose when possible. One sender walking
            // alone does not incur another interpolation interval.
            if (pose && now-q.LastPose>=IntervalMs) Flush(peer,q,now);
        }
        catch (Exception e) { Report(e); }
    }

    internal void FlushDue(long now)
    {
        foreach (var pair in outgoing)
            if (pair.Value.Parts.Count>0 && now-pair.Value.First>=IntervalMs)
                Flush(pair.Key,pair.Value,now);
    }

    private void Flush(int peer,Outgoing q,long now)
    {
        if (q.Parts.Count==0) return;
        try
        {
            if (disposed || !players.TryGetValue(peer,out var player)) return;
            if (q.HasPose) q.LastPose=now;
            if (q.Parts.Count==1 || !CanGroup(peer,player))
            {
                foreach (var item in q.Parts) Send(peer,item.Bytes,item.Pose);
                return;
            }
            var data=new byte[q.Size];
            data[0]=(byte)q.Parts.Count;
            q.Parts[0].Bytes.AsSpan(0,Prefix).CopyTo(data.AsSpan(1));
            int offset=1+Prefix;
            foreach (var part in q.Parts)
            {
                var body=part.Bytes.AsSpan(Prefix);
                data[offset++]=(byte)body.Length;
                body.CopyTo(data.AsSpan(offset));
                offset+=body.Length;
            }
            Transmit(peer,player,Presentation,data);
        }
        catch (Exception e) { Report(e); }
        finally
        {
            q.Parts.Clear();
            q.HasPose=false;
            q.Size=1+Prefix;
        }
    }

    private static void ReceivePresentation<TRunner,TPlayer>(TRunner runner,TPlayer sender,Envelope data)
        => current?.Unpack(runner,sender,data);

    private void Unpack(object? source,object? sender,Envelope? data)
    {
        if (!grouped || source==null || sender==null || !TryUnpack(data,out var parts)) return;
        lock (gate)
        {
            if (disposed) return;
            foreach (var part in parts)
                Enqueue(new Incoming(source,sender,"",part.Bytes),part.Pose);
        }
    }

    internal static bool TryUnpack(Envelope? data,out (byte[] Bytes,bool Pose)[] result)
    {
        result=Array.Empty<(byte[],bool)>();
        if (data?.Data is not {Length:>0 and <=344}) return false;
        byte[] bytes;
        try { bytes=Convert.FromBase64String(data.Data); }
        catch (FormatException) { return false; }
        if (bytes.Length is <=1+Prefix or >Wire.MaxBytes || bytes[0] is <2 or >MaxParts) return false;

        // Stage every record before enqueueing any of them. A partial frame,
        // a control tag or a sequence reversal invalidates the whole frame.
        var parts=new (byte[] Bytes,bool Pose)[bytes[0]];
        int offset=1+Prefix;
        uint sequence=0;
        for (int i=0;i<parts.Length;i++)
        {
            if (offset>=bytes.Length) return false;
            int length=bytes[offset++];
            if (length<5 || offset+length>bytes.Length) return false;
            var record=new byte[Prefix+length];
            bytes.AsSpan(1,Prefix).CopyTo(record);
            bytes.AsSpan(offset,length).CopyTo(record.AsSpan(Prefix));
            if (!Wire.TryDecode(record,out var packet) || !Observation(packet.Value) || packet.Sequence<=sequence)
                return false;
            sequence=packet.Sequence;
            parts[i]=(record,packet.Value is Pose);
            offset+=length;
        }
        if (offset!=bytes.Length) return false;
        result=parts;
        return true;
    }
}
