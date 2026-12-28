using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HillCrew.Local;

internal sealed class PaneWindow
{
    private const uint GetWorkArea = 0x0030, NoActivate = 0x0010, NoZOrder = 0x0004, NoOwnerZOrder = 0x0200;
    private readonly bool host;
    private static string role;
    private static int position, count=2;

    private static bool convoy;

    internal static void Configure(string name,int slot,int total,bool compactDrive=false)
    {
        role=name;
        position=slot;
        count=total;
        convoy=compactDrive && total==4;
    }
    private IntPtr handle;

    public PaneWindow(bool host) => this.host = host;
    public int Generation { get; private set; }
    public bool Foreground => handle != IntPtr.Zero && GetForegroundWindow() == handle && Own(handle);
    public static bool IsForeground(int other)
    {
        var focus = GetForegroundWindow();
        return focus != IntPtr.Zero && GetWindowThreadProcessId(focus, out uint pid) != 0 && pid == (uint)other;
    }

    private static bool Own(IntPtr h) =>
        GetWindowThreadProcessId(h, out uint pid) != 0 && pid == (uint)Environment.ProcessId;

    private bool Inspect(IntPtr h, IntPtr unused)
    {
        if (!Own(h) || !IsWindowVisible(h)) return true;
        var name = new StringBuilder(64);
        if (GetClassNameW(h, name, name.Capacity) == 0 || name.ToString() != "UnityWndClass") return true;
        handle = h;
        return false;
    }

    public bool Attach()
    {
        if (handle != IntPtr.Zero && Own(handle)) return true;
        handle = IntPtr.Zero;
        using var game = Process.GetCurrentProcess();
        // A MelonLoader console can be MainWindowHandle. Only accept Unity's own game window.
        if (Inspect(game.MainWindowHandle, IntPtr.Zero))
        {
            foreach (ProcessThread thread in game.Threads)
            {
                EnumThreadWindows((uint)thread.Id, Inspect, IntPtr.Zero);
                if (handle != IntPtr.Zero) break;
            }
        }
        if (handle == IntPtr.Zero || !Own(handle)) return false;
        Generation++;
        SetWindowTextW(handle, "over the hill | Hill Crew | " + (role ?? (host ? "Host" : "Guest")));
        return true;
    }

    public bool Arrange()
    {
        if (handle == IntPtr.Zero || !Own(handle) || IsIconic(handle) || IsZoomed(handle) ||
            !SystemParametersInfoW(GetWorkArea, 0, out Rect work, 0) ||
            !GetWindowRect(handle, out Rect outer) || !GetClientRect(handle, out Rect inner)) return false;
        var bounds = new PaneBounds(work.Left, work.Top, work.Width, work.Height)
            .Tile(count, position, host, outer.Width - inner.Width, outer.Height - inner.Height,convoy);
        return bounds.Width > 0 && Own(handle) &&
            SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                NoActivate | NoZOrder | NoOwnerZOrder);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    private delegate bool InspectWindow(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint id, InspectWindow callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(IntPtr h, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool SetWindowTextW(IntPtr h, string title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect rect);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SystemParametersInfoW(uint action, uint value, out Rect rect, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int left, int top,
        int width, int height, uint flags);
}
