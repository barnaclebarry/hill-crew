using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace HillCrew.Lab;

internal sealed class Milestones : IDisposable
{
    private const int Limit = 128;
    private readonly string run, folder, output;
    private readonly NativePermit native;
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private readonly Dictionary<string, bool> results = new(StringComparer.Ordinal);
    private long nextValidation;
    private bool closed;
    internal long Now => uptime.ElapsedMilliseconds;

    private Milestones(string id, string directory, NativePermit native)
    {
        this.native = native;
        run = id;
        folder = directory;
        output = Path.Combine(folder, "events.jsonl");
    }

    private bool Armed()
    {
        if (native != null) return native.Valid();
        var dir = new DirectoryInfo(folder);
        if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        var sentinel = new FileInfo(Path.Combine(folder, "armed.txt"));
        if (!sentinel.Exists || sentinel.Length != 32 || (sentinel.Attributes & FileAttributes.ReparsePoint) != 0)
            return false;
        using var armed = sentinel.OpenRead();
        Span<byte> token = stackalloc byte[32];
        return armed.Read(token) == token.Length && armed.ReadByte() == -1 &&
            token.SequenceEqual(Encoding.ASCII.GetBytes(run));
    }

    internal static Milestones ForLaunch(string id, string directory, string local, Func<DateTime> utc = null)
    {
        // Empty or partial environment settings are invalid, never fallback requests.
        if (id != null || directory != null) return Open(id, directory);
        try
        {
            var permit = NativePermit.Find(local, utc);
            return permit == null ? null : Open(permit.Id, permit.Folder, permit);
        }
        catch (Exception) { return null; }
    }

    internal static Milestones Open(string id, string directory, NativePermit native = null)
    {
        if (id?.Length != 32 || string.IsNullOrWhiteSpace(directory)) return null;
        foreach (var ch in id)
            if (ch is not (>= 'a' and <= 'f' or >= '0' and <= '9')) return null;
        try
        {
            if (!Path.IsPathFullyQualified(directory) ||
                (OperatingSystem.IsWindows() && directory.Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal)))
                return null;
            var log = new Milestones(id, Path.GetFullPath(directory), native);
            if (!log.Armed()) return null;
            // Never append to earlier launches or stale evidence.
            using var output = new FileStream(log.output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return log;
        }
        catch (Exception) { return null; }
    }

    private bool Validate()
    {
        if (closed) return false;
        try
        {
            nextValidation = Now + 1000;
            var file = new FileInfo(output);
            if (!Armed() || !file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) closed = true;
            if (native != null && !closed)
            {
                using var read = file.OpenRead();
                if (!NativePermit.SingleFile(read)) closed = true;
            }
        }
        catch (Exception) { closed = true; }
        return !closed;
    }

    internal bool Active => !closed && (Now < nextValidation || Validate());

    private static bool Valid(string name, string detail)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 48 || name[0] is < 'a' or > 'z' ||
            name[^1] == '-' || name.Contains("--") || detail == null || detail.Length > 160)
            return false;
        foreach (char ch in name)
            if (ch is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
        if (detail.Contains(":/") || detail.Contains("//")) return false;
        foreach (char ch in detail)
            if (char.IsControl(ch) || ch == '\\') return false;
        return true;
    }

    internal void Report(string check, bool pass, string detail)
    {
        if (closed) return;
        if (!Valid(check, detail))
        {
            check = "probe-error";
            pass = false;
            detail = "invalid-report";
        }
        // A pass can regress once. A failure is final, including across session resets.
        if (results.TryGetValue(check, out bool previous))
        {
            if (!previous || pass) return;
        }
        else if (results.Count >= Limit - 1 && check != "probe-error")
        {
            Report("probe-error", false, "check-limit");
            return;
        }
        if (!Validate()) return;
        try
        {
            var row = JsonSerializer.SerializeToUtf8Bytes(new { run, ms = Now, check, pass, detail });
            // Release the Windows writer after each complete line so ordinary readers
            // can consume evidence before the game quits.
            using var stream = new FileStream(output, FileMode.Open, FileAccess.Write, FileShare.Read);
            if (native != null && !NativePermit.SingleFile(stream)) { Dispose(); return; }
            stream.Seek(0, SeekOrigin.End);
            stream.Write(row);
            stream.WriteByte((byte)'\n');
            results[check] = pass;
        }
        catch (Exception) { Dispose(); }
    }

    public void Dispose() => closed = true;
}
