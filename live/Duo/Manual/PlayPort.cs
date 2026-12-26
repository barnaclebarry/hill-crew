#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using HillCrew.Play;

namespace HillCrew.Lab;

// One stream per local player. The only client is the fixed relay inside the
// network-isolated container. There is no listener on the Windows host.
internal sealed class PlayPort : IDisposable
{
    private readonly Guid run;
    private readonly int me;
    private readonly TcpListener server;
    private readonly byte[] buffer = new byte[Pad.PacketSize];
    private readonly Queue<Pad> changes = new();
    private int used;
    private TcpClient? client;
    private Task? write;
    private long last, blocked;
    private Pad latest, held;

    internal PlayPort(string id, int me)
    {
        this.me = me;
        run = Guid.ParseExact(id, "N");
        server = new TcpListener(IPAddress.Loopback, 34819 + me);
        server.Start(1);
    }

    internal Pad Poll()
    {
        if (client == null)
        {
            if (!server.Pending()) return default;
            client = server.AcceptTcpClient();
            client.NoDelay = true;
            server.Stop();
        }
        long now = Environment.TickCount64;
        for (int i = 0; i < 32 && client.Available > 0; i++)
        {
            int count = client.GetStream().Read(buffer, used, buffer.Length - used);
            if (count == 0) throw new EndOfStreamException("View closed");
            used += count;
            if (used != buffer.Length) continue;
            used = 0;
            var next = Pad.Read(buffer, run, me);
            last = now;
            if (next.Has(Button.Clear) || changes.Count >= 8)
            {
                // Drop all stale edges immediately on loss of focus or overload.
                changes.Clear();
                held = latest = default;
                continue;
            }
            if (next.Keys != latest.Keys) changes.Enqueue(next);
            latest = next;
        }
        if (now - last > 320)
        {
            changes.Clear();
            held = latest = default;
        }
        // Retain short chords even if both key edges arrive in the same Unity frame.
        held = changes.Count > 0 ? changes.Dequeue() : latest;
        return held;
    }

    internal void Publish(Panel frame)
    {
        if (client == null || last == 0) return;
        if (write != null)
        {
            if (!write.IsCompleted)
            {
                if (Environment.TickCount64 - blocked > 5000) throw new TimeoutException("View stopped reading");
                return;
            }
            write.GetAwaiter().GetResult();
        }
        var data = JsonSerializer.SerializeToUtf8Bytes(frame);
        if (data.Length > Pad.MaxFrame) throw new InvalidDataException("Oversized view");
        var packet = new byte[4 + data.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, data.Length);
        data.CopyTo(packet, 4);
        blocked = Environment.TickCount64;
        write = client.GetStream().WriteAsync(packet, 0, packet.Length);
    }

    public void Dispose()
    {
        server.Stop();
        client?.Dispose();
    }
}
