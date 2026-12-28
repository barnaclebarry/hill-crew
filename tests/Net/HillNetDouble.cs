#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Net;

namespace Il2Cpp
{
    internal readonly record struct Player(int PlayerId);
    internal readonly record struct Encoded(int PlayerId,int RawEncoded);
    internal static class OverlandSessionPlayers
    {
        public static Player HostPlayerRef { get; set; } = new(0);
    }
    internal sealed class Runner
    {
        public IntPtr Pointer { get; set; }
        public bool IsServer { get; set; }
        public string GameMode { get; set; } = "Client";
        public Player LocalPlayer { get; set; } = new(1);
        public object[] ActivePlayers { get; } = { new Player(0), new Player(1), new Encoded(2,28) };
    }
}

namespace JoofOTHFramework
{
    using Il2Cpp;

    // Models the managed callbacks only. No game libraries or network traffic.
    internal static class HillNet
    {
        internal static Dictionary<string,Delegate> Handlers = new();
        internal static List<(int peer,string channel,object message)> Sent = new();
        public static void Register<T>(string channel,Action<Runner,Player,T> handler) where T:class
            => Handlers.Add(channel,handler);
        public static void Unregister(string channel) => Handlers.Remove(channel);
        internal static int Hidden = -1;
        internal static bool CompatibleHost = true;
        internal static bool Grouping = true;
        private static bool Has(string channel) => Handlers.ContainsKey(channel) && (Grouping || channel!="HillCrew.view.v1");
        public static bool PlayerHas(int id,string channel) => id != Hidden && Has(channel);
        public static bool HostHas(string channel) => CompatibleHost && Has(channel);
        public static void SendToHost(string channel,object payload)
            => Sent.Add((OverlandSessionPlayers.HostPlayerRef.PlayerId,channel,payload));
        public static void SendTo(Player peer,string channel,object payload)
            => Sent.Add((peer.PlayerId,channel,payload));
    }
}

namespace NetworkTests
{
    using Il2Cpp;
    using JoofOTHFramework;
    internal static partial class Program
    {
        static void BridgeTests()
        {
            var runner = new Runner {Pointer=new IntPtr(775)};
            var log = new List<string>();
            var bridge = HillNetTransport.TryCreate(() => runner,log.Add)!;
            Check(bridge != null && HillNet.Handlers.Count == 3,"optional adapter binds pose, command and frame channels");
            Check(bridge!.HostId == 1 && bridge.Peers.SequenceEqual(new[] {1,2,28}),"use RawEncoded or positive fallback");
            HillNet.CompatibleHost = false;
            bridge.Send(1,new byte[] {1},false);
            Check(!bridge.Peers.Contains(1) && HillNet.Sent.Count == 0,"skip host without command channel");
            HillNet.CompatibleHost = true;
            Check(bridge.Peers.Contains(1),"discovery can restore compatibility");
            bridge.Send(1,new byte[] {1,2,3},false);
            bridge.Send(1,new byte[] {4,5},true);
            var cmd = HillNet.Sent[0];
            var pos = HillNet.Sent[1];
            Check(cmd.peer == 0 && pos.peer == 0 && cmd.channel != pos.channel,"host send and pose split");
            Check(bridge.MessagesSent==2 && bridge.PayloadBytesSent==5 && bridge.FramesSent==0,
                "only accepted payloads contribute to post-batch traffic");
            HillNet.Handlers[cmd.channel].DynamicInvoke(new Runner(),new Player(0),cmd.message);
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(5),cmd.message);
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(0),new HillNetTransport.Envelope {Data="bad"});
            Check(!bridge.TryReceive(out _,out _,out _),"other session, non-member and malformed payload ignored");
            HillNet.Handlers[pos.channel].DynamicInvoke(new Runner {Pointer=runner.Pointer},new Player(0),pos.message);
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(0),cmd.message);
            Check(bridge.TryReceive(out int sender,out byte[] data,out bool pose) && sender == 1 &&
                !pose && data.SequenceEqual(new byte[] {1,2,3}),"actual sender and control priority");
            Check(bridge.TryReceive(out sender,out data,out pose) && sender == 1 && pose &&
                data.SequenceEqual(new byte[] {4,5}),"separate pose");
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(1),cmd.message);
            HillNet.Handlers[pos.channel].DynamicInvoke(runner,new Player(1),pos.message);
            Check(bridge.TryReceive(out sender,out data,out pose) && sender == 1 && !pose &&
                data.SequenceEqual(new byte[] {1,2,3}),"Fusion sends reliable host response with recipient slot");
            Check(bridge.TryReceive(out sender,out data,out pose) && sender == 1 && pose &&
                data.SequenceEqual(new byte[] {4,5}),"recipient slot also maps pose channel");
            HillNet.CompatibleHost = false;
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(1),cmd.message);
            Check(!bridge.TryReceive(out _,out _,out _),"no local echo without host channel");
            HillNet.CompatibleHost = true;
            runner.GameMode = "Shared";
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(1),cmd.message);
            Check(!bridge.TryReceive(out _,out _,out _),"no local echo for shared authority");
            runner.GameMode = "Host";
            runner.IsServer = true;
            runner.LocalPlayer = new(0);
            Check(bridge.HostId == 1,"host local player");
            HillNet.Handlers[cmd.channel].DynamicInvoke(runner,new Player(0),cmd.message);
            Check(!bridge.TryReceive(out _,out _,out _),"server local echo never maps to a client");
            HillNet.Hidden = 1;
            bridge.Send(2,new byte[] {1,2},false);
            Check(!bridge.Peers.Contains(2) && HillNet.Sent.Count == 2,"PlayerHas uses PlayerId and filters sends");
            HillNet.Hidden = -1;
            Check(bridge.Peers.Contains(2),"peer discovery can restore compatibility");
            bridge.Send(2,new byte[] {1,2},false);
            Check(HillNet.Sent.Last().peer == 1,"send to peer");
            bridge.Dispose();
            Check(HillNet.Handlers.Count == 0 && !log.Any(),"callbacks unregistered");
            PresentationTests();
            Console.WriteLine("Late-bound HillNet signature double: positive crew IDs, roster, sender, pose priority, unload PASS");
        }
    }
}
