#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;
using HillCrew.V1;
using Il2Cpp;
using JoofOTHFramework;
using Envelope=HillCrew.Net.HillNetTransport.Envelope;

namespace NetworkTests;
internal static partial class Program
{
    // One actual SendTo recipient under simultaneous load, with real codec,
    // queue and timers. This models producer pressure, not the network RTT.
    private sealed class Pressure
    {
        readonly HillNetTransport bridge;
        readonly Dictionary<uint,(Wire.Packet Packet,int Time,int Limit)> pending = new();
        readonly int[] buckets=new int[102];
        uint sequence,delivered;
        int now,peak,oldest;
        public int Frames {get; private set;}
        public int MaxBrakeGap {get; private set;}
        readonly Dictionary<int,int> lastBrake = new();

        public Pressure(HillNetTransport sender)
        {
            bridge=sender;
            bridge.ClearInbox();
            HillNet.Sent.Clear();
        }

        public void Send(object value,int limit=100)
        {
            var packet=new Wire.Packet(19,822,++sequence,value);
            pending.Add(sequence,(packet,now,limit));
            bridge.SendPacket(2,packet,now);
        }

        public void Engines(int player,int t)
        {
            if(t%1000==0) Send(new EngineReading(new((uint)(100+player),1),sequence+1,false,false));
        }

        public void Run(string label,Action<int,int> tick,int budget,int frameMs=10)
        {
            for(now=0;now<10150;now+=frameMs)
            {
                if(now<10000)
                    for(int i=0;i<4;i++)
                    {
                        int local=now-20*i;
                        if(local>=0) tick(i+1,local);
                    }
                bridge.FlushDue(now);
                foreach(var (peer,channel,record) in HillNet.Sent)
                {
                    var frame=(Envelope)record;
                    Check(peer==1 && frame.Data.Length<=344,"bounded pressure recipient");
                    ++Frames;
                    ++buckets[now/100];
                    if(channel==Group)
                    {
                        if(!HillNetTransport.TryUnpack(frame,out var parts)) throw new Exception("bad frame");
                        foreach(var part in parts) Read(part.Bytes);
                    }
                    else Read(Convert.FromBase64String(frame.Data));
                }
                HillNet.Sent.Clear();
            }
            for(int i=0;i+10<=buckets.Length;i++) peak=Math.Max(peak,buckets.Skip(i).Take(10).Sum());
            Console.WriteLine($"Pressure {label}: {sequence} records, {Frames} envelopes/10s, peak {peak}/s, max hold {oldest}ms, brake gap {MaxBrakeGap}ms");
            Check(sequence>0 && sequence==delivered && pending.Count==0 && Frames<=budget,"complete under "+label+" budget");

            void Read(byte[] bytes)
            {
                if(bytes.Length>256 || !Wire.TryDecode(bytes,out var packet) ||
                    !pending.Remove(packet.Sequence,out var issued)) throw new Exception("bad record");
                int wait=now-issued.Time;
                Check(packet.Sequence==++delivered && packet==issued.Packet && wait<=issued.Limit,
                    "ordered intact records, bounded grouping, immediate edges");
                oldest=Math.Max(oldest,wait);
                if(packet.Value is BrakeState b)
                {
                    if(lastBrake.TryGetValue(b.Player,out int last)) MaxBrakeGap=Math.Max(MaxBrakeGap,now-last);
                    lastBrake[b.Player]=now;
                }
            }
        }
    }

    private static BrakeState Lever(int player,uint sequence,bool held=true) =>
        new(player,new BrakeHold(A,player==1 ? 1 : player-1,sequence,held));

    private static void CabinPressure(HillNetTransport host,Runner runner)
    {
        var test=new Pressure(host);
        test.Run("three moving grips",(player,t)=>{
            test.Engines(player,t);
            if(player==2 || t%100!=0) return;
            test.Send(new Pose(player,new(1,2,t*.004f),0,0,false) {
                Support=new RideContact(A,new(0,1,0),new(0,1,0)),
                Grip=new GripContact(A,GripPart.RoofRack,new(.3f,2,0),new(1,0,0))
            });
        },160);
        test=new Pressure(host);
        test.Run("three cabin brake holds",(player,t)=>{
            test.Engines(player,t);
            if(player!=2 && t%100==0)
                test.Send(Lever(player,(uint)t+1,t<9900),t is 0 or 9900 ? 0 : 50);
        },210);
        Check(test.MaxBrakeGap is >=100 and <=150,"more than half the 350ms lease remains");

        host.ClearInbox();
        uint seq=0;
        void Send(object value,int at,long generation=13) =>
            host.SendPacket(2,new Wire.Packet(19,generation,++seq,value),at);
        void Singles(int count)
        {
            Check(HillNet.Sent.Count==count && HillNet.Sent.All(x=>x.channel==Single),
                "first, isolated, changed, stale and released brake are immediate");
            HillNet.Sent.Clear();
        }

        Send(Lever(1,1),0);
        Send(Lever(1,2),100);
        Send(Lever(3,3),110);
        Singles(3);
        Send(Lever(1,4),200);
        Send(Lever(3,5),210);
        Singles(0);
        Send(Lever(1,6,false),220);
        Send(Lever(3,7,false),220);
        Check(HillNet.Sent.Select(x=>x.channel).SequenceEqual(new[]{Group,Single,Single}),
            "both releases immediately follow older renewals");
        var renew=HillNet.Sent[0].message;
        HillNet.Handlers[Group].DynamicInvoke(runner,new Player(1),renew);
        Check(!host.TryReceive(out _,out _,out _),"host rejects grouped downstream state from clients");
        HillNet.Sent.Clear();
        Send(Lever(1,8),300);
        Send(Lever(3,9),300);
        Singles(2);
        Send(Lever(1,10),400);
        Send(new LampState(1,new(true,new(0,0,1)),false),405);
        Send(Lever(3,11),410);
        host.FlushDue(800);
        Check(HillNet.Sent.Count==1 && Wire.TryDecode(Convert.FromBase64String(
            ((Envelope)HillNet.Sent[0].message).Data),out var after) && after.Value is LampState,
            "hitch retires only stale brake pulses");
        Singles(1);
        Send(Lever(1,12),810);
        Send(Lever(3,13),810);
        Singles(2);
        Send(Lever(1,14),910);
        Send(Lever(3,15),920,14);
        Singles(1);
        Send(Lever(1,16),930,14);
        host.ForgetPeer(2);
        Send(Lever(1,17),1020,14);
        Singles(2);

        Send(Lever(3,18),1030,14);
        var changed=Lever(1,19);
        Send(changed with {Value=changed.Value with {Truck=new(A.NetworkId,A.Generation+1)}},1120,14);
        Singles(2);
        Send(Lever(1,20),1220,14);
        Send(Lever(3,21),1230,14);
        Singles(2);
        HillNet.Grouping=false;
        Send(Lever(1,22),1320,14);
        HillNet.Grouping=true;
        Send(Lever(3,23),1330,14);
        Singles(2);
        host.ClearInbox();
        runner.IsServer=false;
        runner.GameMode="Client";
        runner.LocalPlayer=new(1);
        var client=host;
        Check(client.HostId==1 && client.Peers.Contains(1),"client pressure recipient");
        for(int i=1;i<=2;i++) client.SendPacket(1,new Wire.Packet(19,13,(uint)i,Lever(3,(uint)i).Value),100*i);
        Singles(2);
        HillNet.Handlers[Group].DynamicInvoke(runner,new Player(0),renew);
        foreach(int who in new[]{1,3})
            Check(client.TryReceive(out int id,out byte[] bytes,out bool pose) && !pose && id==1 &&
                  Wire.TryDecode(bytes,out var p) && p.Value is BrakeState b && b.Player==who,
                  "client accepts both exact host renewals");
    }
}
