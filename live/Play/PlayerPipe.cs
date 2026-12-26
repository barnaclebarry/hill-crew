#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HillCrew.Play;

// Two small, independent local viewers. There is no open port on the development PC.
internal sealed class PlayerPipe : IDisposable
{
    private readonly Process process;
    private readonly int player;
    private readonly string run;
    private readonly Guid id;
    private readonly CancellationTokenSource stop = new();
    private readonly object sync = new();
    private volatile Panel? latest;
    private long received;
    private volatile Exception? error;
    internal Exception? Error => error;
    internal long Age => Environment.TickCount64 - Interlocked.Read(ref received);
    internal Panel? Latest => latest;

    internal PlayerPipe(int player, string run, string endpoint, string container)
    {
        if (player is not (1 or 2) || !Guid.TryParseExact(run, "N", out id) ||
            endpoint is not ("npipe:////./pipe/dockerDesktopLinuxEngine" or "npipe:////./pipe/docker_engine")
            || !Regex.IsMatch(container, @"\A[0-9a-f]{64}\z"))
            throw new ArgumentException("Expected a private local player");
        this.player = player;
        this.run = run;
        var start = new ProcessStartInfo("docker.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string s in new[] { "--host", endpoint, "exec", "-i", container, "bash", "/fixture/relay.sh" })
            start.ArgumentList.Add(s);
        process = Process.Start(start) ?? throw new InvalidOperationException("Could not open the local view");
        process.BeginErrorReadLine();
        Send(default);
        _ = Task.Run(Read);
    }

    internal void Send(Pad input)
    {
        // Only the UI thread supplies changes and heartbeats. A pipe can be
        // back-pressured during startup, so no polling traffic until the first view.
        lock (sync)
        {
            if (stop.IsCancellationRequested || error != null) return;
            try
            {
                process.StandardInput.BaseStream.Write(input.Encode(id, player));
                process.StandardInput.BaseStream.Flush();
            }
            catch (Exception failure) { error = failure; }
        }
    }

    private async Task Read()
    {
        try
        {
            var stream = process.StandardOutput.BaseStream;
            var buffer = new byte[Pad.MaxFrame];
            async Task Fill(int size)
            {
                for (int at = 0; at < size;)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(at, size - at), stop.Token).ConfigureAwait(false);
                    if (n == 0) throw new EndOfStreamException($"Player {player} closed its view");
                    at += n;
                }
            }
            while (!stop.IsCancellationRequested)
            {
                await Fill(4);
                int size = BinaryPrimitives.ReadInt32LittleEndian(buffer);
                if (size < 2 || size > buffer.Length) throw new InvalidDataException("Invalid player frame length");
                await Fill(size);
                var value = JsonSerializer.Deserialize<Panel>(buffer.AsSpan(0, size));
                if (value == null || value.Run != run || value.View?.Player != player ||
                    value.Tick <= (latest?.Tick ?? 0) || value.View.Trucks.Length != 2 ||
                    value.View.People.Length != 2 || value.View.Targets.Length is < 1 or > 16 ||
                    value.Operators.Length != 2 || value.Motors.Length != 2 ||
                    value.View.People.Any(p => p.Parts.Length is < 1 or > 42 || p.Mode is < 0 or > 2 || p.Truck is < 1 or > 2)
                    || value.View.Trucks.Any(t => t.Carrier is < 0 or > 2 || t.Anchor < 0 || t.Anchor > value.View.Targets.Length))
                    throw new InvalidDataException("Inconsistent practice frame");
                Interlocked.Exchange(ref received, Environment.TickCount64);
                latest = value;
            }
        }
        catch (Exception failure) { if (!stop.IsCancellationRequested) error = failure; }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
            try { process.StandardInput.Close(); } catch (IOException) { }
            try { if (!process.WaitForExit(500)) process.Kill(); } catch (InvalidOperationException) { }
            process.Dispose();
        }
    }
}
