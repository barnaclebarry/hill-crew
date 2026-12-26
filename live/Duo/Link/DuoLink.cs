#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HillCrew.Net;

namespace HillCrew.Lab;

// One pair per isolated network namespace. Only the game thread touches the queues.
internal sealed class DuoLink : INetworkTransport, IDisposable
{
    private readonly int port;
    private const int MaxPacket = 256, MaxCount = 128;
    // Sender, step, body length. Each data record is channel, length, opaque Wire bytes.
    private const int Header = 7, Capacity = Header + MaxCount * (3 + MaxPacket);
    private readonly byte[] outgoing = new byte[Capacity], incoming = new byte[Capacity];
    private readonly Queue<byte[]> commands = new(), poses = new();
    private readonly IncrementalHash sentHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly IncrementalHash receivedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly int me;
    private readonly string prefix;
    private readonly long deadline = Environment.TickCount64 + 180_000;
    private TcpListener? listener;
    private TcpClient? client;
    private Task? connecting;
    private Task<int>? hello;
    private long retry;
    private int step, lastCab, size = Header, pending, pendingPoses;
    private bool disposed;

    public int HostId => 1;
    public IReadOnlyCollection<int> Peers { get; } = Array.AsReadOnly(new[] {1,2});
    public string LocalId { get; } = Guid.NewGuid().ToString("N");
    public string PeerId { get; private set; } = "";
    public bool Ready { get; private set; }
    public bool Mute { get; set; }
    public bool DropPoses { get; set; }
    public int Sent { get; private set; }
    public int Received { get; private set; }
    public int Dropped { get; private set; }
    public int SentPoses { get; private set; }
    public int ReceivedPoses { get; private set; }
    public string SentDigest => Convert.ToHexString(sentHash.GetCurrentHash());
    public string ReceivedDigest => Convert.ToHexString(receivedHash.GetCurrentHash());

    public DuoLink(int me,string run,int port = 34819)
    {
        if (me is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(me));
        if (!ValidId(run)) throw new ArgumentException("Expected 32 lowercase hex digits",nameof(run));
        this.me = me;
        this.port = port;
        prefix = "HCD1" + run;
    }

    private static bool ValidId(string value) =>
        Guid.TryParseExact(value,"N",out var id) && id.ToString("N") == value;

    private bool Connect()
    {
        if (me == HostId)
        {
            if (listener == null)
            {
                listener = new TcpListener(IPAddress.Loopback,port);
                listener.Server.Blocking = false;
                listener.Start(1);
            }
            try { client = listener.AcceptTcpClient(); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { return false; }
            client.Client.Blocking = true; // NetworkStream requires this on accepted sockets.
            listener.Stop();
            listener = null;
            return true;
        }

        if (Environment.TickCount64 < retry) return false;
        client ??= new TcpClient(AddressFamily.InterNetwork);
        connecting ??= client.ConnectAsync(IPAddress.Loopback,port);
        if (!connecting.IsCompleted) return false;
        try { connecting.GetAwaiter().GetResult(); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused)
        {
            client.Dispose();
            client = null;
            connecting = null;
            retry = Environment.TickCount64 + 100;
            return false;
        }
        return true;
    }

    public void Poll()
    {
        if (Ready) return;
        if (disposed) throw new ObjectDisposedException(nameof(DuoLink));
        try
        {
            if (Environment.TickCount64 >= deadline) throw new TimeoutException("Duo link startup");
            if (hello == null)
            {
                if (!Connect()) return;
                if (client!.Client.RemoteEndPoint is not IPEndPoint remote ||
                    !remote.Address.Equals(IPAddress.Loopback)) throw new InvalidDataException("Non-loopback peer");
                client.NoDelay = true;
                int length = Encoding.ASCII.GetBytes(prefix + LocalId,outgoing.AsSpan(Header));
                hello = Transfer(0,Header + length);
            }
            if (!hello.IsCompleted) return;
            int end = hello.GetAwaiter().GetResult();
            string body = Encoding.ASCII.GetString(incoming,Header,end - Header);
            if (!body.StartsWith(prefix,StringComparison.Ordinal)) throw new InvalidDataException("Wrong duo run");
            var id = body[prefix.Length..];
            if (!ValidId(id) || id == LocalId) throw new InvalidDataException("Wrong duo instance");
            PeerId = id;
            Ready = true;
        }
        catch { Dispose(); throw; }
    }

    public void Send(int peer,byte[] packet,bool pose)
    {
        if (!Ready || peer != 3 - me) throw new InvalidOperationException("Unexpected duo destination");
        if (packet.Length is < 1 or > MaxPacket) throw new InvalidDataException("Bad packet size");
        if (Mute || (pose && DropPoses)) { Dropped++; return; }
        if (pending >= MaxCount) throw new InvalidOperationException("Duo outbox full");
        outgoing[size++] = pose ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(outgoing.AsSpan(size),(ushort)packet.Length);
        size += 2;
        packet.CopyTo(outgoing,size);
        size += packet.Length;
        pending++;
        if (pose) pendingPoses++;
    }

    public bool TryReceive(out int peer,out byte[] packet,out bool pose)
    {
        peer = 3 - me;
        pose = !commands.TryDequeue(out packet!);
        if (!pose || poses.TryDequeue(out packet!)) return true;
        peer = int.MinValue;
        pose = false;
        packet = Array.Empty<byte>();
        return false;
    }

    public void Exchange(int step)
    {
        if (!Ready || step <= 0 || step != this.step + 1)
            throw new InvalidOperationException("Unexpected duo step");
        try
        {
            int end = Transfer(step,size).GetAwaiter().GetResult();
            int count = 0, poseCount = 0;
            for (int pos = Header; pos < end;)
            {
                if (end - pos < 3 || incoming[pos] > 1 || ++count > MaxCount ||
                    commands.Count + poses.Count >= MaxCount)
                    throw new InvalidDataException("Invalid or excessive duo records");
                bool pose = incoming[pos++] == 1;
                int length = BinaryPrimitives.ReadUInt16LittleEndian(incoming.AsSpan(pos));
                pos += 2;
                if (length is < 1 or > MaxPacket || length > end - pos)
                    throw new InvalidDataException("Bad duo record length");
                (pose ? poses : commands).Enqueue(incoming[pos..(pos + length)]);
                if (pose) poseCount++;
                pos += length;
            }
            // Hash the actual frames, excluding handshake and empty barriers.
            if (pending > 0) sentHash.AppendData(outgoing,0,size);
            if (count > 0) receivedHash.AppendData(incoming,0,end);
            Received += count;
            ReceivedPoses += poseCount;
            Sent += pending;
            SentPoses += pendingPoses;
            pending = pendingPoses = 0;
            size = Header;
            this.step = step;
        }
        catch { Dispose(); throw; }
    }

    // Substitute just the cab displacement normally supplied by vehicle replication.
    // Negative barrier numbers keep this fixture data out of Hill Crew traffic.
    public float Cab(int driver, float? metres)
    {
        if (!Ready || step <= lastCab || size != Header || driver is not (1 or 2) ||
            metres.HasValue != (me == driver)) throw new InvalidOperationException("Unexpected cab source");
        try
        {
            if (metres is float value) BinaryPrimitives.WriteSingleLittleEndian(outgoing.AsSpan(Header),value);
            int end = Transfer(-step,Header + (me == driver ? 4 : 0)).GetAwaiter().GetResult();
            if (end != Header + (me == driver ? 0 : 4)) throw new InvalidDataException("Wrong cab payload");
            float result = metres ?? BinaryPrimitives.ReadSingleLittleEndian(incoming.AsSpan(Header));
            if (!float.IsFinite(result) || result < 0 || result > 6) throw new InvalidDataException("Cab out of range");
            lastCab = step;
            return result;
        }
        catch { Dispose(); throw; }
    }

    // A separate barrier is used only by manual play. Replicate the owned cab and
    // observed spool here. Grants, seat requests and human motion still use the mod.
    internal CabUpdate Cars(CabUpdate local, int targets)
    {
        if (!Ready || step <= lastCab || size != Header || !local.Valid(targets))
            throw new InvalidOperationException("Unexpected manual cab state");
        try
        {
            const int bytes = 32;
            var span = outgoing.AsSpan(Header, bytes);
            BinaryPrimitives.WriteSingleLittleEndian(span, local.Cab.X);
            BinaryPrimitives.WriteSingleLittleEndian(span[4..], local.Cab.Z);
            BinaryPrimitives.WriteSingleLittleEndian(span[8..], local.Cab.Yaw);
            BinaryPrimitives.WriteSingleLittleEndian(span[12..], local.Cab.Speed);
            BinaryPrimitives.WriteInt32LittleEndian(span[16..], local.Anchor);
            BinaryPrimitives.WriteSingleLittleEndian(span[20..], local.Length);
            BinaryPrimitives.WriteInt32LittleEndian(span[24..], local.Motor);
            BinaryPrimitives.WriteInt32LittleEndian(span[28..], local.Reset ? 1 : 0);
            int end = Transfer(-step, Header + bytes).GetAwaiter().GetResult();
            if (end != Header + bytes) throw new InvalidDataException("Truncated manual cab update");
            span = incoming.AsSpan(Header, bytes);
            int reset = BinaryPrimitives.ReadInt32LittleEndian(span[28..]);
            var cab = new CabPose(BinaryPrimitives.ReadSingleLittleEndian(span),
                BinaryPrimitives.ReadSingleLittleEndian(span[4..]), BinaryPrimitives.ReadSingleLittleEndian(span[8..]),
                BinaryPrimitives.ReadSingleLittleEndian(span[12..]));
            var result = new CabUpdate(cab, BinaryPrimitives.ReadInt32LittleEndian(span[16..]),
                BinaryPrimitives.ReadSingleLittleEndian(span[20..]), BinaryPrimitives.ReadInt32LittleEndian(span[24..]),
                reset == 1);
            if (reset is not (0 or 1) || !result.Valid(targets)) throw new InvalidDataException("Invalid manual cab update");
            lastCab = step;
            return result;
        }
        catch { Dispose(); throw; }
    }

    // Opposite ordering prevents full buffers on both sides. One deadline covers the
    // entire frame, including fragmented reads. Never resume on Unity's main thread.
    private async Task<int> Transfer(int tick,int length)
    {
        using var timeout = new CancellationTokenSource(10_000);
        var stream = client!.GetStream();
        outgoing[0] = (byte)me;
        BinaryPrimitives.WriteInt32LittleEndian(outgoing.AsSpan(1),tick);
        BinaryPrimitives.WriteUInt16LittleEndian(outgoing.AsSpan(5),(ushort)(length - Header));
        var frame = outgoing.AsMemory(0,length);
        if (me == HostId) await stream.WriteAsync(frame,timeout.Token).ConfigureAwait(false);
        await Read(0,Header).ConfigureAwait(false);
        int end = Header + BinaryPrimitives.ReadUInt16LittleEndian(incoming.AsSpan(5));
        if (incoming[0] != 3 - me || BinaryPrimitives.ReadInt32LittleEndian(incoming.AsSpan(1)) != tick ||
            end > Capacity) throw new InvalidDataException("Wrong duo sender, step or frame size");
        await Read(Header,end).ConfigureAwait(false);
        if (me != HostId) await stream.WriteAsync(frame,timeout.Token).ConfigureAwait(false);
        return end;

        async Task Read(int pos,int limit)
        {
            while (pos < limit)
            {
                int n = await stream.ReadAsync(incoming.AsMemory(pos,limit - pos),timeout.Token).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException("Duo peer disconnected");
                pos += n;
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Ready = false;
        listener?.Stop();
        client?.Dispose();
        sentHash.Dispose();
        receivedHash.Dispose();
        commands.Clear();
        poses.Clear();
    }
}

internal readonly record struct CabUpdate(CabPose Cab, int Anchor, float Length, int Motor, bool Reset)
{
    internal bool Valid(int targets) => Cab.Valid && Anchor >= 0 && Anchor <= targets && Motor is >= 0 and <= 2 &&
        (Anchor == 0 ? Length == 0 && Motor == 0 : Length is >= .09f and <= 30);
}
