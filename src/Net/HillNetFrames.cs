#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Net;

// The two original channels share one reliable Fusion connection. A single
// display frame can contain several players' footsteps, poses and indicators.
// Keep the ordinary packet bytes, sequence numbers and sender checks. Control
// inputs and state changes stay immediate. Only the host can group renewals.
public sealed partial class HillNetTransport
{
    private const string Presentation = "HillCrew.view.v1";
    // Version, epoch and connection generation are identical for all parts.
    private const int Prefix = 1+4+8, MaxParts = 10, IntervalMs = 100;
    private bool grouped;
    private readonly Dictionary<int,Outgoing> outgoing = new();

    private static bool Observation(object value) => value is Pose or Footstep or StepHeard or
        EngineReading or LampAim { On:true } or LampState { Value.On:true, Snapshot:false };

    private static bool HostRelay(object value) => value is
        BrakeState { Player: >0, Value: { Held:true, Seat: >=1 and <=3, Sequence: >0, Truck.Generation: >0 } } or
        WearState { Snapshot:false } or SpraySeen or FallSample { Step: >0 };

    private static bool ClientReport(object value) => value is Wear or WheelSpray;

    private bool CanGroup(int peer,object player) => grouped && Supports(peer,player,Presentation) &&
        Supports(peer,player,Commands) && Supports(peer,player,Poses);

    private sealed class Outgoing
    {
        internal readonly List<(byte[] Bytes,bool Pose,long? BrakeAt)> Parts = new(MaxParts);
        internal int Size = 1+Prefix;
        internal long Due = long.MaxValue, LastPose = -IntervalMs;
        internal bool HasPose;
        internal readonly uint Epoch;
        internal readonly long Session;
        internal Outgoing(Wire.Packet packet) { Epoch=packet.Epoch; Session=packet.Session; }

        // Match an uninterrupted press on this exact cabin and link. Only
        // concurrent repeats can share a frame. Every edge is sent immediately.
        private readonly (BrakeState State,long At)[] brakes = new (BrakeState,long)[3];
        internal int RelayDelay(object value,long now)
        {
            if (value is WearState or SpraySeen) return IntervalMs;
            if (value is FallSample) return 50; // remote solver corrections only
            if (value is CrewState or MemberLeft) Array.Clear(brakes);
            if (value is not BrakeState b) return 0;
            if (!HostRelay(value)) { Array.Clear(brakes); return 0; }
            int seat=b.Value.Seat-1;
            var old=brakes[seat];
            brakes[seat]=(b,now);
            if (old.State.Player!=b.Player || old.State.Value.Truck!=b.Value.Truck ||
                now-old.At is <0 or >150 || unchecked((int)(b.Value.Sequence-old.State.Value.Sequence))<=0) return 0;
            for (int i=0;i<brakes.Length;i++)
                if (i!=seat && brakes[i].State.Value.Truck==b.Value.Truck &&
                    brakes[i].State.Player!=b.Player && now-brakes[i].At is >=0 and <=150) return 50;
            return 0;
        }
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
            if (q!=null && (q.Epoch!=packet.Epoch || q.Session!=packet.Session))
            {
                // Never flush a previous generation to a returning player.
                outgoing.Remove(peer);
                q=null;
            }
            bool host=leader==local && peer!=leader;
            bool relay=host && HostRelay(packet.Value);
            bool report=leader!=local && peer==leader && ClientReport(packet.Value);
            if (!relay && !report && !Observation(packet.Value))
            {
                if (q!=null)
                {
                    if (host) q.RelayDelay(packet.Value,now);
                    Flush(peer,q,now);
                }
                Send(peer,bytes,pose);
                return;
            }
            if (!CanGroup(peer,player))
            {
                if (q!=null) Flush(peer,q,now);
                ForgetPeer(peer);
                Send(peer,bytes,pose);
                return;
            }
            if (q==null) outgoing[peer]=q=new Outgoing(packet);
            int delay=relay ? q.RelayDelay(packet.Value,now) : IntervalMs;
            if (delay==0)
            {
                Flush(peer,q,now);
                Send(peer,bytes,pose);
                return;
            }
            int extra=1+bytes.Length-Prefix;
            if (q.Size+extra>Wire.MaxBytes || q.Parts.Count==MaxParts) Flush(peer,q,now);
            if (q.Size+extra>Wire.MaxBytes) { Send(peer,bytes,pose); return; }
            // Wheel emissions arrive in a single producer tick. Send with
            // the first pump so a moving target still intersects the spray
            // and arrival times stay close to the 250ms sampling cadence.
            bool thisTick=report || packet.Value is SpraySeen;
            q.Due=Math.Min(q.Due,thisTick ? now : now+delay);
            q.Parts.Add((bytes,pose,packet.Value is BrakeState ? now : null));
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
            if (pair.Value.Parts.Count>0 && now>=pair.Value.Due)
                Flush(pair.Key,pair.Value,now);
    }

    private void Flush(int peer,Outgoing q,long now)
    {
        if (q.Parts.Count==0) return;
        try
        {
            if (disposed || !players.TryGetValue(peer,out var player)) return;
            // A long hitch must never replay a redundant brake pulse.
            // Keep every unrelated observation, in its original order.
            for (int i=q.Parts.Count-1;i>=0;i--)
                if (q.Parts[i].BrakeAt is long at && now-at is <0 or >=150)
                {
                    q.Size-=1+q.Parts[i].Bytes.Length-Prefix;
                    q.Parts.RemoveAt(i);
                }
            if (q.Parts.Count==0) return;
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
            q.Due=long.MaxValue;
            q.HasPose=false;
            q.Size=1+Prefix;
        }
    }

    private static void ReceivePresentation<TRunner,TPlayer>(TRunner runner,TPlayer sender,Envelope data)
        => current?.Unpack(runner,sender,data);

    private void Unpack(object? source,object? sender,Envelope? data)
    {
        if (!grouped || source==null || sender==null || !TryUnpack(data,out var parts,out var fromHost)) return;
        lock (gate)
        {
            if (disposed) return;
            foreach (var part in parts)
                Enqueue(new Incoming(source,sender,"",part.Bytes,fromHost),part.Pose);
        }
    }

    internal static bool TryUnpack(Envelope? data,out (byte[] Bytes,bool Pose)[] result)
        => TryUnpack(data,out result,out _);

    private static bool TryUnpack(Envelope? data,out (byte[] Bytes,bool Pose)[] result,out bool? fromHost)
    {
        fromHost=null;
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
            if (!Wire.TryDecode(record,out var packet) || packet.Sequence<=sequence) return false;
            if (!Observation(packet.Value))
            {
                bool relay=HostRelay(packet.Value);
                if (!relay && !ClientReport(packet.Value)) return false;
                if (fromHost is bool side && side!=relay) return false;
                fromHost=relay;
            }
            sequence=packet.Sequence;
            parts[i]=(record,packet.Value is Pose);
            offset+=length;
        }
        if (offset!=bytes.Length) return false;
        result=parts;
        return true;
    }
}
