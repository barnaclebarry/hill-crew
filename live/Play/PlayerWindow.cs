#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ControlButton = System.Windows.Controls.Button;

namespace HillCrew.Play;

public partial class PlayerWindow : Window
{
    private readonly Course course = new();
    private readonly int player;
    private readonly Action<int> activate;
    private readonly Action<Pad> send;
    private readonly SolidColorBrush accent;
    private readonly Dictionary<Button, ControlButton> buttons = new();
    private bool guide, live, finished;
    private Button held, mouse;
    private Panel? seen;
    private string actions = "";
    private int other => 3 - player;
    private static SolidColorBrush BrushFor(string code) => (SolidColorBrush)new BrushConverter().ConvertFromString(code)!;

    internal PlayerWindow(int player, Action<int> activate, Action<Pad> send)
    {
        this.player = player;
        this.activate = activate;
        this.send = send;
        InitializeComponent();
        Viewport.Child = course;
        accent = BrushFor(player == 1 ? "#66DFCC" : "#FFC060");
        Mark.Background = Summit.Fill = Bar.Foreground = accent;
        Title = $"Hill Crew   ·   Player {player}   /   Simulated yard";
        No.Text = "0" + player;
        Role.Text = "Player " + player;
        Icon = new DrawingImage(new GeometryDrawing(accent, null, Summit.Data));
        Keys.Text =
            "Tab            Switch players     F1 / F2    Pick player\n" +
            "W A S D        Drive or walk      Shift      Jog on foot\n" +
            "E              Get out            J          Board nearby\n" +
            "Y / N          Accept / decline   Home       Return home\n" +
            "G              Pick up hook       B          Cancel carry\n" +
            "C              Clip nearby        R          Ask to operate\n" +
            "[ / ]          Reel / pay out     \\          Stop motor\n" +
            "X              Detach cable       V          Revoke control\n" +
            "Drag / wheel   Orbit / zoom       F8         Center view\n" +
            "F5             Reset both         F9 / Esc   Close help\n\n" +
            "Letter actions also work with Ctrl, as in the mod.";
        Footer.Text = "Test yard   /   Simulated trucks and cable";
        SetFocus();
        Activated += (_, _) => SetFocus();
        Deactivated += (_, _) => { Clear(); SetFocus(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.System) return;
            if (!e.IsRepeat) e.Handled = Handle(e.Key, true);
            else if (e.Key == Key.Tab || Map(e.Key) != 0) e.Handled = true;
        };
        PreviewKeyUp += (_, e) => { if (e.Key != Key.System) e.Handled = Handle(e.Key, false); };
        Switch.Click += (_, _) => activate(other);
        Reset.Click += (_, _) => Restart();
        Guide.Click += (_, _) => ToggleGuide();
        Reset.IsEnabled = false;
        Reset.Opacity = .58;

        var area = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Floor((area.Width - 14) / 2));
        Height = Math.Min(area.Height - 24, Math.Max(570, Width * .585 + 248));
        Left = area.Left + (player == 1 ? 5 : area.Width - Width - 5);
        Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        SizeChanged += (_, _) =>
        {
            bool small = ActualWidth < 720;
            Guide.Content = small ? "Help  F9" : "Controls   F9";
            Switch.Content = small ? "Tab" : "Switch   Tab";
            Reset.Content = small ? "F5" : "Reset   F5";
            MessageBox.MaxWidth = Math.Max(120, ActualWidth - 300);
            Session.Visibility = ActualWidth < 655 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    private void SetFocus()
    {
        Status.Text = IsActive ? "Keyboard active" : "Click to control";
        Status.Foreground = IsActive ? accent : (Brush)FindResource("Dim");
        Header.BorderBrush = IsActive ? accent : Header.Background;
    }

    private void ToggleGuide()
    {
        Clear();
        SetGuide(!guide);
        if (live) Tap(Button.Help);
    }

    private void SetGuide(bool visible)
    {
        guide = visible;
        Actions.IsEnabled = !guide;
        Actions.Opacity = guide ? .5 : 1;
        Help.Visibility = guide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Restart()
    {
        if (!live) return;
        Clear();
        Tap(Button.Reset);
    }

    private static Button Map(Key key) => key switch
    {
        Key.W or Key.Up => Button.W, Key.A or Key.Left => Button.A,
        Key.S or Key.Down => Button.S, Key.D or Key.Right => Button.D,
        Key.LeftShift or Key.RightShift => Button.Shift,
        Key.E => Button.E, Key.J => Button.J, Key.G => Button.G, Key.C => Button.C, Key.B => Button.B,
        Key.R => Button.R, Key.Y => Button.Y, Key.N => Button.N, Key.X => Button.X, Key.V => Button.V,
        Key.Home => Button.Home, Key.OemOpenBrackets => Button.In,
        Key.OemCloseBrackets => Button.Out, Key.Oem5 or Key.Oem102 => Button.Stop, _ => 0
    };

    internal bool Handle(Key key, bool down)
    {
        if (finished) return false;
        if (key is Key.Tab or Key.F1 or Key.F2)
        {
            if (down) { Clear(); activate(key == Key.Tab ? other : key == Key.F1 ? 1 : 2); }
            return true;
        }
        if (key is Key.F9 or Key.Escape or Key.F8 or Key.F5)
        {
            if (!down) return true;
            if (key == Key.F9 || key == Key.Escape && guide) ToggleGuide();
            if (key == Key.F8) course.ResetCamera();
            if (key == Key.F5) Restart();
            return true;
        }
        var button = Map(key);
        if (button == 0 || !live || guide) return false;
        if (down) held |= button; else held &= ~button;
        Heartbeat();
        return true;
    }

    private const Button Chords = Button.E | Button.J | Button.G | Button.C | Button.B | Button.R |
        Button.Y | Button.N | Button.X | Button.V | Button.Home;

    private void Supply(Button buttons)
    {
        if ((buttons & Chords) != 0) buttons |= Button.Ctrl;
        send(new Pad(buttons, course.CameraYaw % 360));
    }

    private void Tap(Button key)
    {
        Supply(held | key);
        Supply(held);
    }

    internal void Clear()
    {
        held = mouse = 0;
        if (live) Supply(Button.Clear);
        if (IsMouseCaptureWithin) Mouse.Capture(null);
    }

    internal void Heartbeat()
    {
        if (live && !finished) Supply(IsActive && !guide ? held | mouse : 0);
    }

    internal void Loading(string stage, double elapsed)
    {
        Stage.Text = stage;
        Time.Text = $"Custom test yard   /   {Math.Floor(elapsed)} s elapsed";
        Bar.Value = Math.Min(96, 100 * (1 - Math.Exp(-elapsed / 33)));
        Headline.Text = player == 2 ? "Try riding together" : "Take the wheel";
        Hint.Text = player == 2
            ? "Press E to get out, then J to request a ride. Switch to Player 1 with Tab to accept."
            : "Wait for a request, then press Y to accept. Use WASD to drive with your passenger.";
        Readout.Text = stage;
    }

    internal void Ending()
    {
        Clear();
        finished = true;
        Help.Visibility = Visibility.Collapsed;
        Splash.Visibility = Visibility.Visible;
        Stage.Text = "Closing both players";
        Time.Text = "Cleaning up the private game copies";
        Bar.Value = 100;
        Actions.Children.Clear();
        IsHitTestVisible = false;
        Headline.Text = "Practice finished";
        Hint.Text = "Your Steam saves and installed mods are separate from this session.";
    }

    internal void Display(Panel now, Panel peer)
    {
        if (!live)
        {
            live = true;
            Splash.Visibility = Visibility.Collapsed;
            Telemetry.Visibility = Visibility.Visible;
            Reset.IsEnabled = true;
            Reset.Opacity = 1;
            Footer.Text = "WASD   Move        Drag   Orbit        Wheel   Zoom        F8   Center";
            Session.Text = "TEST YARD   /   SIMULATED TRUCKS";
        }
        if (seen?.Round != now.Round)
        {
            // A new round is already neutral. Do not flush controls from a
            // render callback, which may run after the next real keypress.
            held = mouse = 0;
            SetGuide(false);
            course.ResetCamera();
        }
        if (seen?.Tick != now.Tick) course.Update(now.View);
        seen = now;
        var person = now.View.People[player - 1];
        var cab = now.View.Trucks[person.Truck - 1];
        Role.Text = $"Player {player}    /    " + (person.Mode switch
            { 0 => "Driver", 1 => "On foot", _ => "Passenger" });
        Meters.Text = person.Mode == 1 ? "Linked    /    On foot" :
            $"Truck {person.Truck}    /    {Math.Abs(cab.Speed) * 3.6:0} km/h";
        Readout.Text = string.Join("\n", now.Hints) +
            $"\nLocal link    {now.Sent} sent    {now.Received} received    Round {now.Round}";
        Advice(now, peer, person);
    }

    private static string Verb(Button k) => k switch
    {
        Button.E => "E    Get out", Button.J => "J    Board", Button.Y => "Y    Accept", Button.N => "N    Decline",
        Button.Home => "Home    Recover", Button.G => "G    Take hook", Button.C => "C    Clip",
        Button.B => "B    Cancel", Button.R => "R    Request control", Button.X => "X    Detach",
        Button.V => "V    Revoke", Button.In => "[    Reel in", Button.Out => "]    Pay out",
        Button.Stop => "\\    Stop", _ => throw new ArgumentOutOfRangeException(nameof(k))
    };

    private ControlButton MakeAction(Button key)
    {
        var b = new ControlButton { Content = Verb(key), Margin = new Thickness(0, 9, 7, 0), FontSize = 13 };
        if (key is Button.In or Button.Out)
        {
            b.ToolTip = "Hold to run the motor. Release to stop.";
            b.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (!guide && b.CaptureMouse()) { mouse = key; Heartbeat(); }
                e.Handled = true;
            };
            b.PreviewMouseLeftButtonUp += (_, e) => { b.ReleaseMouseCapture(); e.Handled = true; };
            b.LostMouseCapture += (_, _) => { mouse = 0; Heartbeat(); };
        }
        else b.Click += (_, _) => { if (!guide) Tap(key); };
        return b;
    }

    private void ShowActions(params Button[] keys)
    {
        string signature = string.Join(",", keys);
        if (signature == actions) return;
        actions = signature;
        Actions.Children.Clear();
        foreach (var key in keys)
        {
            if (!buttons.TryGetValue(key, out var b)) buttons[key] = b = MakeAction(key);
            if (key == keys[0]) { b.Background = accent; b.Foreground = BrushFor("#10272D"); }
            else { b.ClearValue(BackgroundProperty); b.ClearValue(ForegroundProperty); }
            Actions.Children.Add(b);
        }
    }
}
