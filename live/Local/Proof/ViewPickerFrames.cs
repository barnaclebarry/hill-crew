using System;
using System.Collections.Generic;
using System.IO;

namespace HillCrew.Local;

// Private visual review only. Each field process may request one game frame per
// known phase, even if a capture fails or the operator cycles and reopens Q.
public sealed class ViewPickerFrames
{
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private bool opened, settled, highlighted;
    private long start, last;
    private int frames;
    public bool Complete => seen.Count == 3;
    public bool WheelComplete => settled && highlighted;

    public void CloseWheel() => opened=false;

    // An opening canvas can show the wheel backing before its icons.
    // Preserve it, then sample a held centre and an observed selection.
    // Never wait, hold Q or request two captures on one callback.
    public void Wheel(string request,long now,bool neutral,bool observed,Action<string> capture)
    {
        if (WheelComplete) return;
        if (!opened || now<last)
        {
            opened=true;
            start=last=now;
            frames=1;
            Observe(request,"Radial",capture);
            return;
        }
        if (now==last) return;
        last=now;
        if (++frames<3 || now-start<120 || !observed) return;
        if (neutral)
        {
            if (settled) return;
            settled=true;
            Save(request,"picker.Settled",capture);
        }
        else
        {
            if (highlighted) return;
            highlighted=true;
            Save(request,"picker.Selected",capture);
        }
    }

    public void Observe(string request, string page, Action<string> capture)
    {
        if (page is not ("Radial" or "Sockets" or "Points") || !seen.Add(page)) return;
        Save(request, "picker." + page, capture);
    }

    internal void ObserveRings(string request, string frame, Action<string> capture)
    {
        if (frame is not ("Approach" or "TakeHook" or "Carrying" or "Clip") || !seen.Add(frame)) return;
        Save(request, "rings." + frame, capture);
    }

    private static void Save(string request, string suffix, Action<string> capture)
    {
        try
        {
            if (Path.GetFileName(request) is not ("Host.view" or "Guest.view")) return;
            var run = Path.GetDirectoryName(request);
            var watch = Path.Combine(run, "watch");
            if (!File.Exists(Path.Combine(run, "live")) || File.Exists(Path.Combine(run, "stop")) ||
                File.Exists(Path.ChangeExtension(request,".stop")) ||
                !File.Exists(watch) || (DateTime.UtcNow - File.GetLastWriteTimeUtc(watch)).TotalSeconds is < 0 or > 60 ||
                File.ReadAllText(Path.Combine(run, "mode.txt")).Trim() != "Controls") return;
            var file = Path.ChangeExtension(request, "." + suffix + ".png");
            if (!File.Exists(file)) capture(file);
        }
        catch (Exception) { /* Optional images never interrupt a supervised control sequence. */ }
    }
}
