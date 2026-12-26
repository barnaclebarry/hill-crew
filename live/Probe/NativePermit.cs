using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HillCrew.Lab;

// A launcher that cannot pass environment variables must arm two local files.
// Expiry is fixed at admission. Touching either marker cannot extend an open run.
internal sealed class NativePermit
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
    private readonly Func<DateTime> utc;
    private readonly Stopwatch age = Stopwatch.StartNew();
    private readonly string active;
    private readonly TimeSpan remaining;
    private readonly DateTime expires;
    internal string Id { get; }
    internal string Folder { get; }

    private NativePermit(string root, Func<DateTime> utc)
    {
        this.utc = utc;
        active = Path.Combine(root, "active.txt");
        Id = Read(active, out var issued);
        if (Id == null) return;
        Folder = Path.Combine(root, Id);
        if (!PlainDirectory(new DirectoryInfo(Folder)) ||
            Read(Path.Combine(Folder, "armed.txt"), out var armed) != Id) return;
        expires = (issued < armed ? issued : armed) + Lifetime;
        remaining = expires - utc();
    }

    internal static NativePermit Find(string local, Func<DateTime> utc)
    {
        if (string.IsNullOrWhiteSpace(local) || !Path.IsPathFullyQualified(local) ||
            local.Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal)) return null;
        var root = Path.GetFullPath(Path.Combine(local, "HillCrew", "Lab", "native"));
        if (!PlainDirectory(new DirectoryInfo(root))) return null;
        var permit = new NativePermit(root, utc ?? (() => DateTime.UtcNow));
        return permit.Folder != null && permit.Valid() ? permit : null;
    }

    private static bool PlainDirectory(DirectoryInfo dir) =>
        (dir.Parent == null || PlainDirectory(dir.Parent)) &&
        dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) == 0;

    internal bool Valid()
    {
        if (age.Elapsed >= remaining || !PlainDirectory(new DirectoryInfo(Folder))) return false;
        if (Read(active, out var start) != Id || Read(Path.Combine(Folder, "armed.txt"), out var armed) != Id)
            return false;
        var now = utc();
        return now < expires && start <= now && armed <= now &&
            now - start < Lifetime && now - armed < Lifetime;
    }

    private static string Read(string path, out DateTime issued)
    {
        var file = new FileInfo(path);
        issued = file.LastWriteTimeUtc;
        if (!file.Exists || file.Length != 32 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            return null;
        using var handle = file.OpenRead();
        Span<byte> bytes = stackalloc byte[32];
        if (!SingleFile(handle) || handle.Read(bytes) != bytes.Length || handle.ReadByte() != -1) return null;
        foreach (byte b in bytes)
            if (b is not (>= 48 and <= 57 or >= 97 and <= 102)) return null;
        return Encoding.ASCII.GetString(bytes);
    }

    // Reparse-point checks alone do not detect hard links on Windows.
    internal static bool SingleFile(FileStream file) => !OperatingSystem.IsWindows() ||
        (GetFileInformationByHandle(file.SafeFileHandle, out var info) && info.Links == 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Flags, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);
}
