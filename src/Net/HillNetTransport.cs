#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HillCrew.Host;

namespace HillCrew.Net;

/// <summary>
/// Optional JoofOTHFramework bridge. Resolves already loaded managed types only.
/// Never calls HillNet.Tick or owns a Fusion runner. The host creates one adapter per local peer.
/// </summary>
public sealed partial class HillNetTransport : INetworkTransport, IDisposable
{
    private const string Commands = "HillCrew.v1", Poses = "HillCrew.pose.v1";
    private const int Missing = int.MinValue;

    // Public parameterless JSON envelope for HillNet.Register<T>.
    public sealed class Envelope
    {
        public string Data { get; set; } = "";
    }

    private readonly record struct Incoming(object Runner, object Sender, string Body, byte[]? Part = null, bool? FromHost = null);
    private readonly Queue<Incoming> commands = new(), poses = new();
    private readonly Dictionary<int,object> players = new();
    private readonly Func<object> runner;
    private readonly Action<string> log;
    private readonly Type api;
    private readonly Type? session;
    private readonly object gate = new();
    private bool disposed, reported;
    private object? activeRunner;
    private int leader = Missing, local = Missing;
    // Local diagnostics for live tests. Store no data from the payload or user identity.
    internal int Received { get; private set; }
    internal int Accepted { get; private set; }
    internal int FramesSent { get; private set; }
    // Post-batching payloads accepted by the bridge. Excludes Base64, JSON
    // and Fusion overhead. A successful invocation does not establish delivery.
    internal long MessagesSent { get; private set; }
    internal long PayloadBytesSent { get; private set; }
    internal int GroupedReceived { get; private set; }
    internal int LastSource { get; private set; } = Missing;
    internal bool LastSameRunner { get; private set; }

    private HillNetTransport(Type api, Func<object> runner, Action<string> log)
    {
        this.api = api;
        this.runner = runner;
        this.log = log;
        session = Live.TypeOf("Il2Cpp.OverlandSessionPlayers") ?? Live.TypeOf("OverlandSessionPlayers");
    }

    // Some versions have no Unregister. Static callbacks retain no disposed runner or bus.
    private static volatile HillNetTransport? current;
    private static readonly HashSet<(Type,string)> registered = new();

    public static HillNetTransport? TryCreate(Func<object> runner,Action<string> log)
    {
        try
        {
            Type? api = Live.TypeOf("JoofOTHFramework.HillNet") ??
                Live.TypeOf("JoofOTHFramework.Networking.HillNet");
            if (api == null)
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "JoofOTHFramework");
                api = assembly?.GetExportedTypes().SingleOrDefault(t => t.Name == "HillNet");
            }
            if (api == null) { log("HillNet absent. Multiplayer crew actions disabled."); return null; }
            if (current != null) throw new InvalidOperationException("HillNet already bound");
            var bridge = new HillNetTransport(api,runner,log);
            bridge.Bind(Commands,nameof(ReceiveCommand));
            bridge.Bind(Poses,nameof(ReceivePose));
            try
            {
                bridge.Bind(Presentation,nameof(ReceivePresentation));
                bridge.grouped = true;
            }
            catch (Exception)
            {
                log("HillNet presentation channel unavailable. Sending individual observations.");
            }
            current = bridge;
            return bridge;
        }
        catch (Exception e)
        {
            log("HillNet unavailable. " + e.GetBaseException().Message);
            return null;
        }
    }

    private void Bind(string channel,string method)
    {
        if (registered.Contains((api,channel))) return;
        var register = api.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "Register" && m.IsGenericMethodDefinition &&
                m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(Envelope));
        var signature = register.GetParameters()[1].ParameterType;
        var args = signature.GetGenericArguments();
        if (args.Length != 3 || args[2] != typeof(Envelope))
            throw new NotSupportedException("Unsupported HillNet callback");
        var callback = typeof(HillNetTransport).GetMethod(method,BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(args[0],args[1]).CreateDelegate(signature);
        if (register.Invoke(null,new object[] {channel,callback}) is false)
            throw new InvalidOperationException("HillNet channel unavailable");
        registered.Add((api,channel));
    }

    private static void ReceiveCommand<TRunner,TPlayer>(TRunner runner,TPlayer sender,Envelope data)
        => current?.Queue(runner,sender,data,false);
    private static void ReceivePose<TRunner,TPlayer>(TRunner runner,TPlayer sender,Envelope data)
        => current?.Queue(runner,sender,data,true);

    private void Queue(object? source,object? sender,Envelope? data,bool pose)
    {
        if (source == null || sender == null || data?.Data is not {Length: > 0 and <= 344}) return;
        lock (gate)
        {
            if (disposed) return;
            Enqueue(new Incoming(source,sender,data.Data),pose);
        }
    }

    private void Enqueue(Incoming message,bool pose)
    {
        var queue = pose ? poses : commands;
        if (queue.Count >= (pose ? 64 : 256)) queue.Dequeue();
        queue.Enqueue(message);
    }

    // Match A's session roster. Zero is reserved for an unassigned operator.
    private static int Id(object? player)
    {
        if (Live.Get(player,"RawEncoded") is int raw) return raw > 0 ? raw : Missing;
        return Live.Get(player,"PlayerId") is int id && id >= 0 ? checked(id+1) : Missing;
    }

    private static bool SameRunner(object? left,object? right)
    {
        if (ReferenceEquals(left,right)) return true;
        if (left == null || right == null) return false;
        // IL2CPP can materialize another managed wrapper for the same native runner.
        return Live.Get(left,"Pointer") is IntPtr p && p != IntPtr.Zero &&
               Live.Get(right,"Pointer") is IntPtr other && other == p;
    }

    private bool Supports(int peer,object player,string channel)
    {
        // HillNet.SendTo does not enforce remote channel ownership. Check Joof's
        // discovery table using PlayerId, never the positive crew ID.
        object? result;
        if (peer == leader && local != leader)
            return Live.Invoke(api,"HostHas",out result,channel) && result is true;
        return Live.Get(player,"PlayerId") is int id &&
            Live.Invoke(api,"PlayerHas",out result,id,channel) && result is true;
    }

    public int HostId
    {
        get
        {
            if (disposed) return Missing;
            try
            {
                var next = runner();
                if (!SameRunner(next,activeRunner))
                {
                    if (activeRunner != null) ClearInbox();
                    activeRunner = next;
                    players.Clear();
                }
                local = Id(Live.Get(next,"LocalPlayer"));
                var host = Live.Get(session,"HostPlayerRef") ??
                    Live.Get(Live.Get(session,"Instance"),"HostPlayerRef");
                leader = Live.Get(next,"IsServer") is true ? local : Id(host);
            }
            catch (Exception e) { Report(e); leader = Missing; }
            return leader;
        }
    }

    public IReadOnlyCollection<int> Peers
    {
        get
        {
            players.Clear();
            if (activeRunner == null || disposed || leader == Missing) return players.Keys;
            try
            {
                var active = Live.Get(activeRunner,"ActivePlayers");
                foreach (var player in Live.Elements(active,64)) Remember(player);
            }
            catch (Exception e) { players.Clear(); Report(e); }
            return players.Keys;
        }
    }

    private void Remember(object? player)
    {
        int id = Id(player);
        if (id != Missing && (id == local || Supports(id,player!,Commands))) players[id] = player!;
    }

    public void Send(int peer,byte[] packet,bool pose)
    {
        if (disposed || !players.TryGetValue(peer,out var player) || packet.Length > Wire.MaxBytes) return;
        try
        {
            string channel = pose ? Poses : Commands;
            if (!Supports(peer,player,channel)) return;
            Transmit(peer,player,channel,packet);
        }
        catch (Exception e) { Report(e); }
    }

    private void Transmit(int peer,object player,string channel,byte[] packet)
    {
        var payload = new Envelope { Data = Convert.ToBase64String(packet) };
        bool sent = peer == leader && local != leader
            ? Live.Invoke(api,"SendToHost",out _,channel,payload)
            : Live.Invoke(api,"SendTo",out _,player,channel,payload);
        if (!sent) Report(new MissingMethodException("Unsupported HillNet send signature"));
        else
        {
            MessagesSent++;
            PayloadBytesSent+=packet.Length;
            if (channel==Presentation) FramesSent++;
        }
    }

    public bool TryReceive(out int peer,out byte[] packet,out bool pose)
    {
        for (int n = 0; n < 128; n++)
        {
            Incoming message;
            lock (gate)
            {
                pose = !commands.TryDequeue(out message);
                if (pose && !poses.TryDequeue(out message)) break;
            }
            try
            {
                if (disposed) continue;
                Received++;
                LastSameRunner = SameRunner(message.Runner, activeRunner);
                LastSource = Live.Get(message.Sender, "RawEncoded") is int id ? id : Missing;
                if (!LastSameRunner) continue;
                peer = Id(message.Sender);
                // Fusion 2.1 on Windows reports the destination on messages delivered
                // to this client by SendReliableDataToPlayer. The two-player test
                // confirms this for both slot assignments. Never reinterpret a remote
                // player's ID, a server callback or a message from a different runner.
                if (peer == local)
                {
                    if (local <= 0 || local == leader || Live.Get(activeRunner,"IsServer") is not false ||
                        Live.Get(activeRunner,"GameMode")?.ToString() != "Client" ||
                        !players.TryGetValue(leader,out var hostPlayer) ||
                        !Supports(leader,hostPlayer,pose ? Poses : Commands)) continue;
                    peer = leader;
                }
                if (!players.TryGetValue(peer,out var player)) continue;
                if (message.FromHost is bool downstream &&
                    (downstream ? peer!=leader || local==leader : peer==leader || local!=leader)) continue;
                if (message.Part!=null && !CanGroup(peer,player)) continue;
                if (message.Part!=null) GroupedReceived++;
                packet = message.Part ?? Convert.FromBase64String(message.Body);
                Accepted++;
                return true;
            }
            catch (FormatException) { }
            catch (Exception e) { Report(e); }
        }
        peer = Missing;
        packet = Array.Empty<byte>();
        pose = false;
        return false;
    }

    private void Report(Exception error)
    {
        if (reported) return;
        reported = true;
        log("HillNet adapter could not complete an operation. " + error.GetBaseException().Message);
    }

    internal void ClearInbox()
    {
        outgoing.Clear();
        lock (gate) { commands.Clear(); poses.Clear(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ReferenceEquals(current,this)) current = null;
        ClearInbox();
        players.Clear();
        activeRunner = null;
        foreach (string channel in new[] {Commands,Poses,Presentation})
        {
            try
            {
                if (registered.Contains((api,channel)) && Live.Invoke(api,"Unregister",out var result,channel) && result is not false)
                    registered.Remove((api,channel));
            }
            catch (Exception e) { Report(e); }
        }
    }
}
