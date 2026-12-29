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
    private const string Group="HillCrew.view.v1", Single="HillCrew.v1", Body="HillCrew.pose.v1";

    private static void PresentationTests()
    {
        foreach (var server in new[]{false,true})
        {
            var runner=new Runner {Pointer=new IntPtr(551),IsServer=server,LocalPlayer=new(server?0:1),
                GameMode=server?"Host":"Client"};
            var errors=new List<string>();
            using var bridge=HillNetTransport.TryCreate(()=>runner,errors.Add)!;
            int remote=server ? 2 : 1;
            Check(bridge.HostId==1 && bridge.Peers.Contains(remote),"resolve presentation recipient");
            HillNet.Sent.Clear();
            void Feed(string channel,object message) =>
                HillNet.Handlers[channel].DynamicInvoke(runner,new Player(1),message);
            void Drain(List<Wire.Packet> expected)
            {
                foreach (var (_,channel,message) in HillNet.Sent)
                {
                    Check(((Envelope)message).Data.Length<=344,"bounded envelope");
                    Feed(channel,message);
                }
                foreach (var item in expected.OrderBy(p=>p.Value is Pose))
                    Check(bridge.TryReceive(out int peer,out byte[] bytes,out bool pose) && peer==remote &&
                        pose==(item.Value is Pose) && bytes.SequenceEqual(Wire.Encode(item)),
                        "one exact payload, actual sender and independent ordered channels");
                Check(!bridge.TryReceive(out _,out _,out _),"nothing added to a display frame");
                HillNet.Sent.Clear();
            }
            var foot=new Footstep(GroundKind.Grass,new(1,2,3),.7f,false,false);
            var light=new LampAim(true,new(0,0,1));
            var pose=new Pose(1,default,15,5.4f,false);
            var engine=new EngineReading(A,1,false,true);
            var stop=new DriveWinch(A,1,42,Direction.Neutral,0);
            uint sequence=0;
            Wire.Packet Send(object value,int at,long session=81)
            {
                var packet=new Wire.Packet(7,session,++sequence,value);
                bridge.SendPacket(remote,packet,at);
                return packet;
            }
            var step=Send(foot,0);
            var reading=Send(engine,30);
            var bulb=Send(light,45);
            Check(HillNet.Sent.Count==0,"observations can share one send");
            var move=Send(pose,75);
            Check(HillNet.Sent.Count==1 && HillNet.Sent[0].channel==Group,"first pose flushes pending observations");
            var blob=Convert.FromBase64String(((Envelope)HillNet.Sent[0].message).Data);
            Check(bridge.MessagesSent==1 && bridge.PayloadBytesSent==blob.Length && bridge.FramesSent==1,
                "four parts logged once at the actual packed size");
            Drain(new(){step,reading,bulb,move});

            // Truncation, duplicates, injected actions and malformed tails
            // must never dispatch a valid prefix of an invalid display frame.
            void Reject(byte[] bytes)
            {
                Feed(Group,new Envelope {Data=Convert.ToBase64String(bytes)});
                Check(!bridge.TryReceive(out _,out _,out _),"reject malformed entire presentation frame");
            }
            for (int n=0;n<blob.Length;n++) Reject(blob[..n]);
            Reject(blob.Concat(new byte[]{0}).ToArray());
            Reject(new byte[Wire.MaxBytes+1]);
            var stale=blob.ToArray();
            stale[1]++;
            Reject(stale);
            var duplicate=blob.ToArray();
            Array.Copy(blob,15,duplicate,16+blob[14],4);
            Reject(duplicate);
            var altered=blob.ToArray();
            altered[0]=2;
            // Replace the second part with a complete otherwise valid motor.
            var body=Wire.Encode(reading with {Value=stop})[13..];
            Reject(altered[..(15+blob[14])].Concat(new[]{(byte)body.Length}).Concat(body).ToArray());
            Feed(Group,new Envelope {Data="broken!"});
            HillNet.Handlers[Group].DynamicInvoke(new Runner(),new Player(1),new Envelope {Data=Convert.ToBase64String(blob)});
            Check(!bridge.TryReceive(out _,out _,out _),"ignore other runner and malformed encoding");

            var pending=Send(foot,90);
            bridge.FlushDue(189);
            Check(HillNet.Sent.Count==0,"bounded hold before a lone observation");
            bridge.FlushDue(190);
            Check(HillNet.Sent.Single().channel==Single,"no pose required to deliver sounds");
            Drain(new(){pending});
            var steps=Send(foot,210);
            var active=Send(engine,210);
            var urgent=Send(stop,210);
            Check(HillNet.Sent.Count==2 && HillNet.Sent[0].channel==Group &&
                HillNet.Sent[1].channel==Single,"older observations sent before immediate neutral");
            Drain(new(){steps,active,urgent});
            var off=Send(light with {On=false},225);
            Check(HillNet.Sent.Single().channel==Single,"lamp off is immediate");
            Drain(new(){off});

            Send(foot,230);
            var fresh=Send(stop,255,99);
            Drain(new(){fresh});
            Send(foot,260);
            bridge.ForgetPeer(remote);
            bridge.FlushDue(410);
            Send(foot,420);
            bridge.ClearInbox();
            bridge.FlushDue(540);
            Check(HillNet.Sent.Count==0,"session, peer removal and reset discard pending observations");
            var old=Send(foot,545);
            var oldLight=Send(light,545);
            HillNet.Grouping=false;
            var solo=Send(pose,560);
            Check(HillNet.Sent.Select(x=>x.channel).SequenceEqual(new[]{Single,Single,Body}),
                "fallback replays every pending packet using the original channels");
            Feed(Group,new Envelope {Data=Convert.ToBase64String(blob)});
            Drain(new(){old,oldLight,solo});
            HillNet.Grouping=true;
            Check(errors.Count==0,"no adapter failures during presentation checks");
            if (server) { RateTest(bridge,runner,remote); WeatherPressure(bridge,runner); CabinPressure(bridge,runner); }
        }
    }

    // The .6 host walk generated 47 distinct contacts in under ten seconds.
    // Repeat that gait with 10 Hz poses, five steps/s and two engine reports
    // per vehicle per second. Stagger the other two walkers by 20 ms each.
    private static void RateTest(HillNetTransport bridge,Runner runner,int peer)
    {
        foreach (int walkers in new[]{1,3})
        {
            bridge.ClearInbox();
            uint seq=0;
            int delivered=0,frames=0;
            long max=0;
            var issued=new Dictionary<uint,(Wire.Packet packet,long at)>();
            for (int t=0;t<=10100;t+=20)
            {
                void Emit(object value)
                {
                    var p=new Wire.Packet(19,822,++seq,value);
                    issued.Add(seq,(p,t));
                    bridge.SendPacket(peer,p,t);
                }
                bridge.FlushDue(t);
                if (t<10000)
                {
                    for (int i=0;i<=walkers;i++)
                        if (t%500==i*40) Emit(new EngineReading(new((uint)(100+i),1),seq+1,false,false));
                    for (int i=0;i<walkers;i++)
                    {
                        int rider=i==0 ? 1 : i+2;
                        if (t%200==60+i*20) Emit(new StepHeard(rider,
                            new Footstep(GroundKind.Grass,new(1,0,t*.0054f),.8f,false,false),seq+1));
                        if (t%100==20*i) Emit(new Pose(rider,new(1,0,t*.0054f),0,5.4f,false));
                    }
                }
                foreach (var (_,channel,message) in HillNet.Sent)
                {
                    ++frames;
                    Check(((Envelope)message).Data.Length<=344,"presentation payload stays within the original cap");
                    HillNet.Handlers[channel].DynamicInvoke(runner,new Player(1),message);
                }
                HillNet.Sent.Clear();
                while (bridge.TryReceive(out int id,out var bytes,out bool pose))
                {
                    if (!Wire.TryDecode(bytes,out var packet) || !issued.Remove(packet.Sequence,out var expected))
                        throw new Exception("Unexpected decoded observation");
                    Check(expected.packet==packet && id==peer && pose==(packet.Value is Pose),
                        "concurrent walkers delivered exactly");
                    max=Math.Max(max,t-expected.at);
                    ++delivered;
                }
            }
            Console.WriteLine($"Display transport, {walkers} walkers: {delivered} packets in {frames} sends over 10s, max hold {max}ms");
            Check(seq==delivered && issued.Count==0 && max<=100 && frames<=140,
                "bounded reliable frame load, no dropped or duplicate observations");
        }
    }
}
