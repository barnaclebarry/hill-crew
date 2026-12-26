#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace HillCrew.Play;

// The PowerShell owner checks this process and a Windows event. It owns the
// verified lab container IDs and removes them even if the desktop app crashes.
internal sealed class Practice : IDisposable
{
    private readonly string lease = Guid.NewGuid().ToString("N");
    private readonly EventWaitHandle done;
    private readonly Process owner = new();
    private readonly string path;
    private bool started, disposed;
    private volatile bool active;
    private volatile Exception? error;
    private volatile string stage = "Preparing the test course";
    private readonly object writer = new();
    internal string Stage => stage;
    internal string Run { get; private set; } = "";
    internal PlayerPipe[] Players { get; } = new PlayerPipe[2];
    internal string Files { get; }

    internal Practice(string root, string shell)
    {
        Files = Path.Combine(root, "artifacts", "play");
        path = Path.Combine(Files, "viewer.log");
        Directory.CreateDirectory(Files);
        File.WriteAllText(path, "");
        done = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\HillCrew-Play-" + lease);
        owner.StartInfo = new ProcessStartInfo(shell)
        {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string s in new[] { "-NoProfile", "-NonInteractive", "-File",
            Path.Combine(root, "live", "Lab", "Run.ps1"), "-Suite", "Play", "-PlayOwner",
            Environment.ProcessId.ToString(), "-PlayLease", lease })
            owner.StartInfo.ArgumentList.Add(s);
        owner.OutputDataReceived += (_, e) => { if (e.Data != null) Receive(e.Data); };
        owner.ErrorDataReceived += (_, e) => { if (e.Data != null) Note(e.Data); };
    }

    internal void Note(string text)
    {
        lock (writer) File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");
    }

    internal void Start()
    {
        if (!owner.Start()) throw new InvalidOperationException("Cannot start the local lab");
        started = true;
        owner.BeginOutputReadLine();
        owner.BeginErrorReadLine();
    }

    private void Receive(string line)
    {
        try
        {
            if (line.StartsWith("STAGE|", StringComparison.Ordinal))
            {
                stage = line[6..];
                Note(stage);
                return;
            }
            if (!line.StartsWith("PLAY|", StringComparison.Ordinal)) { Note(line); return; }
            string[] fields = line.Split('|');
            if (fields.Length != 5 || fields[3] == fields[4] || Run.Length != 0)
                throw new InvalidDataException("Expected two distinct local players");
            Run = fields[1];
            Note("Starting private practice " + Run);
            stage = "Loading both games and linking the trucks";
            for (int i = 0; i < 2; i++)
                Players[i] = new PlayerPipe(i + 1, Run, fields[2], fields[3 + i]);
            active = true;
        }
        catch (Exception failure) { error = failure; }
    }

    internal bool Ready()
    {
        if (error != null) throw error;
        if (owner.HasExited) throw new InvalidOperationException("The lab stopped. Check Docker Desktop and the private game copy.");
        if (!active) return false;
        foreach (var pipe in Players)
        {
            if (pipe.Error != null) throw pipe.Error;
            if (pipe.Latest != null && pipe.Age > 12000) throw new TimeoutException("A game stopped sending updates");
        }
        return Players[0].Latest != null && Players[1].Latest != null;
    }

    internal void DisposePair()
    {
        if (disposed) return;
        disposed = true;
        done.Set();
        // Wait off the dispatcher, so the user can see cleanup progress.
        try
        {
            if (!started) return;
            if (!owner.WaitForExit(35000))
                throw new TimeoutException("The lab is still closing. Check Docker Desktop for this session.");
            owner.WaitForExit();
            if (owner.ExitCode != 0)
                throw new InvalidOperationException($"Lab exited with code {owner.ExitCode}. Check the local run and cleanup.");
        }
        finally
        {
            foreach (var pipe in Players) pipe?.Dispose();
            owner.Dispose();
            done.Dispose();
            Note("Both views closed");
        }
    }

    public void Dispose() => DisposePair();
}
