#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HillCrew.Play;

internal sealed class Desktop
{
    private readonly Practice practice;
    private readonly bool smoke, verify;
    private readonly PlayerWindow[] windows = new PlayerWindow[2];
    private readonly CancellationTokenSource stop = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly EventWaitHandle show = new(false, EventResetMode.AutoReset, @"Local\HillCrew-Show-Practice");
    private bool linked, closing, finished;
    private long pulse;
    private int lastPlayer = 2;
    private readonly int[] displayed = new int[2];

    private Desktop(Practice practice, string[] args)
    {
        this.practice = practice;
        smoke = args.Contains("--smoke");
        verify = args.Contains("--verify-ui");
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 2) return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var practice = new Practice(args[0], args[1]);
        var desktop = new Desktop(practice, args);
        app.DispatcherUnhandledException += (_, e) => { e.Handled = true; desktop.End(e.Exception); };
        app.Startup += (_, _) => desktop.Open();
        return app.Run();
    }

    private void Open()
    {
        for (int n = 0; n < 2; n++)
        {
            int index = n;
            var view = new PlayerWindow(n + 1, Switch, pad =>
            {
                // The stream check owns input exclusively. A repaint or focus
                // event must never inject a second controller into a pipe.
                if (linked && !closing && !smoke) practice.Players[index].Send(pad);
            });
            windows[n] = view;
            view.Closing += (_, e) => { if (!finished) { e.Cancel = true; End(null); } };
            view.Activated += (_, _) => lastPlayer = index + 1;
            view.Loading(practice.Stage, 0);
            view.Show();
        }
        Switch(2);
        practice.Start();
        timer.Tick += (_, _) => Tick();
        timer.Start();
    }

    private void Switch(int number)
    {
        if (closing || windows[number - 1] == null) return;
        var view = windows[number - 1];
        if (view.WindowState == WindowState.Minimized) view.WindowState = WindowState.Normal;
        view.Activate();
        view.Focus();
    }

    private void Tick()
    {
        try
        {
            if (show.WaitOne(0))
            {
                int current = lastPlayer;
                Switch(3 - current);
                Switch(current);
            }
            var pair = practice.Players;
            if (!practice.Ready())
            {
                if (elapsed.Elapsed.TotalSeconds > 320) throw new TimeoutException("Timed out waiting for two connected players");
                foreach (var w in windows) w.Loading(practice.Stage, elapsed.Elapsed.TotalSeconds);
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                var frame = pair[i].Latest!;
                if (displayed[i] != frame.Tick)
                {
                    windows[i].Display(frame, pair[1 - i].Latest!);
                    displayed[i] = frame.Tick;
                }
            }
            if (!linked)
            {
                linked = true;
                practice.Note($"Linked both windows in {elapsed.Elapsed.TotalSeconds:0.0}s");
                if (smoke || verify) Check();
            }
            if (!smoke && elapsed.ElapsedMilliseconds >= pulse)
            {
                foreach (var window in windows) window.Heartbeat();
                pulse = elapsed.ElapsedMilliseconds + 85;
            }
        }
        catch (Exception error) { End(error); }
    }

    private async void End(Exception? problem)
    {
        if (closing) return;
        closing = true;
        timer.Stop();
        stop.Cancel();
        if (problem != null) practice.Note(problem.ToString());
        foreach (var window in windows) window?.Ending();
        try { await Task.Run(practice.DisposePair); }
        catch (Exception cleanup) { practice.Note(cleanup.ToString()); problem ??= cleanup; }
        if (problem != null && !smoke && !verify)
            MessageBox.Show($"{problem.Message}\n\nFor details, see {Path.Combine(practice.Files, "viewer.log")}",
                "Hill Crew practice", MessageBoxButton.OK, MessageBoxImage.Error);
        finished = true;
        show.Dispose();
        Application.Current.Shutdown(problem == null ? 0 : 1);
    }

    private async void Check()
    {
        try
        {
            if (verify) await InspectWindows();
            if (smoke) await Task.Run(() => PlayChecks.Run(practice.Players[0], practice.Players[1], practice.Note, stop.Token));
            practice.Note("PASS interactive desktop checks");
            End(null);
        }
        catch (Exception error) { End(error); }
    }

    private void Capture(int number, string name)
    {
        var view = windows[number - 1];
        view.UpdateLayout();
        var surface = (Visual)view.Content;
        var bounds = VisualTreeHelper.GetDescendantBounds(surface);
        int width = (int)((FrameworkElement)surface).ActualWidth;
        int height = (int)((FrameworkElement)surface).ActualHeight;
        if (bounds.IsEmpty || width < 450 || height < 340) throw new InvalidOperationException("Practice view is too small");
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(practice.Files, name + ".png"));
        png.Save(file);
    }

    private async Task InspectWindows()
    {
        async Task CheckState(string label, Func<Panel,Panel,bool> condition)
        {
            for (int n = 0; n < 65; n++)
            {
                await Task.Delay(90, stop.Token);
                var left = practice.Players[0].Latest!;
                var right = practice.Players[1].Latest!;
                if (condition(left, right))
                {
                    practice.Note("PASS " + label);
                    return;
                }
            }
            throw new InvalidOperationException("Window test failed at " + label);
        }
        var a = windows[0];
        var b = windows[1];
        void Tap(PlayerWindow w, Key key) { w.Handle(key, true); w.Handle(key, false); }
        Switch(2);
        await CheckState("two interactive windows", (l,r) => b.IsActive && !a.IsActive && l.Sent > 0 && r.Sent > 0);
        Capture(1, "driver");
        Capture(2, "guest");
        Tap(b, Key.E);
        await CheckState("window exit", (l,r) => r.View.People[1].Mode == 1 && l.View.People[1].Mode == 1);
        Capture(2, "walking");
        Tap(b, Key.J);
        await CheckState("window request", (l,r) => l.Prompt == "Board");
        Tap(b, Key.Tab);
        await CheckState("Tab switches to driver", (l,r) => a.IsActive && !b.IsActive);
        Capture(1, "approval");
        Tap(a, Key.Y);
        await CheckState("driver approved", (l,r) => r.View.People[1].Mode == 2);
        a.Handle(Key.W, true);
        await CheckState("driving", (l,r) => r.View.Trucks[0].Z > .5f);
        Tap(a, Key.Tab);
        await CheckState("switch released throttle", (l,r) => b.IsActive && l.View.Trucks[0].Speed == 0);
        Capture(2, "passenger");
        Tap(b, Key.F9);
        await Task.Delay(180, stop.Token);
        Capture(2, "controls");
        Tap(b, Key.Escape);
        Tap(b, Key.F5);
        await CheckState("window reset", (l,r) => l.Round == 2 && r.Round == 2 && r.View.People[1].Mode == 0);
        Tap(b, Key.E);
        await CheckState("hook nearby", (l,r) => r.Pickup == 1);
        Tap(b, Key.G);
        await CheckState("carrying", (l,r) => r.View.Trucks[0].Carrier == 2 && l.View.Trucks[0].Carrier == 2);
        b.Handle(Key.W, true);
        await CheckState("walk to tree", (l,r) => r.Clip && r.View.People[1].Position.Z >= 2.15f);
        b.Handle(Key.W, false);
        await Task.Delay(220, stop.Token);
        Capture(2, "hook");
        Tap(b, Key.C);
        await CheckState("clip", (l,r) => l.Prompt == "Clip" || r.View.Trucks[0].Anchor == 1);
        if (practice.Players[0].Latest!.Prompt == "Clip")
        {
            Tap(b, Key.Tab);
            Tap(a, Key.Y);
            await CheckState("clip approval", (l,r) => r.View.Trucks[0].Anchor == 1);
            Tap(a, Key.Tab);
        }
        Tap(b, Key.R);
        await CheckState("operator request", (l,r) => l.Prompt == "RequestControl");
        Tap(b, Key.F1);
        await CheckState("F1 driver", (l,r) => a.IsActive);
        Tap(a, Key.Y);
        await CheckState("operator grant", (l,r) => r.Operators[0] == 2);
        Tap(a, Key.F2);
        await CheckState("F2 guest", (l,r) => b.IsActive);
        b.Handle(Key.OemOpenBrackets, true);
        await CheckState("winch turning", (l,r) => r.Motors[0] == 1);
        Capture(2, "reel");
        Tap(b, Key.Tab);
        await CheckState("switch released winch", (l,r) => l.Motors[0] == 0 && r.Motors[0] == 0);
        Tap(a, Key.F5);
        await CheckState("both reset", (l,r) => l.Round == 3 && r.Round == 3 && l.View.Trucks[0].Anchor == 0);
    }
}
