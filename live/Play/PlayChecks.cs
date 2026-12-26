#nullable enable
using System;
using System.Diagnostics;
using System.Threading;

namespace HillCrew.Play;

// Exercise both real desktop pipes, without system-wide keys or changes to focus.
// Not a Steam field test. Nothing here can award a scripted Duo pass.
internal static class PlayChecks
{
    internal static void Run(PlayerPipe a, PlayerPipe b, Action<string> note, CancellationToken stop)
    {
        void Wait(string label, Func<Panel,Panel,bool> condition, int delay = 0, int limit = 9000,
            Button first = 0, Button second = 0)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < limit)
            {
                stop.ThrowIfCancellationRequested();
                if (a.Error != null) throw a.Error;
                if (b.Error != null) throw b.Error;
                if (a.Latest is Panel left && b.Latest is Panel right)
                {
                    a.Send(new Pad(first, 0));
                    b.Send(new Pad(second, 0));
                    if (clock.ElapsedMilliseconds >= delay && condition(left, right))
                    {
                        note($"PASS {label} at {left.Tick}/{right.Tick}");
                        return;
                    }
                }
                Thread.Sleep(42);
            }
            throw new TimeoutException($"No {label} after {limit} ms. {string.Join(" | ", a.Latest?.Hints ?? Array.Empty<string>())} / " +
                string.Join(" | ", b.Latest?.Hints ?? Array.Empty<string>()));
        }
        void Tap(int player, Button which)
        {
            var pipe = player == 1 ? a : b;
            pipe.Send(new Pad(Button.Ctrl | which, 0));
            pipe.Send(default);
        }
        static int Rider(Panel p) => p.View.People[1].Mode;
        static bool Home(Panel p) => Rider(p) == 0 && p.View.People[0].Mode == 0 &&
            p.View.Trucks[0].Z == 0 && p.View.Trucks[0].Anchor == 0 && p.Sent > 0 && p.Received > 0;
        Wait("both drivers ready", (l,r) => Home(l) && Home(r), limit:220000);
        Tap(2, Button.E);
        Wait("exit", (l,r) => Rider(l) == 1 && Rider(r) == 1);
        Tap(2, Button.J);
        Wait("ride request", (l,r) => l.Prompt == "Board");
        Tap(1, Button.Y);
        Wait("ride approval", (l,r) => Rider(l) == 2 && Rider(r) == 2 && r.View.People[1].Truck == 1);
        Wait("moving rider", (l,r) => l.View.Trucks[0].Z > 1 && r.View.People[1].Position.Z > 1,
            first:Button.W | Button.A);
        a.Send(new Pad(Button.Clear, 0));
        Wait("steering released", (l,r) => l.View.Trucks[0].Speed == 0 && r.View.Trucks[0].Speed == 0);
        Tap(1, Button.Reset);
        Wait("shared reset", (l,r) => l.Round == 2 && r.Round == 2 && Home(l) && Home(r));
        Tap(2, Button.E);
        Wait("pickup in reach", (l,r) => r.Pickup == 1);
        Tap(2, Button.G);
        Wait("carrying hook", (l,r) => l.View.Trucks[0].Carrier == 2 && r.View.Trucks[0].Carrier == 2);
        Wait("approach tree", (l,r) => r.Clip && r.View.People[1].Position.Z >= 2.3f, second:Button.W);
        b.Send(new Pad(Button.Clear, 0));
        Tap(2, Button.C);
        Wait("attachment request", (l,r) => l.Prompt == "Clip" || l.View.Trucks[0].Anchor == 1);
        if (a.Latest!.Prompt == "Clip") Tap(1, Button.Y);
        Wait("hooked tree", (l,r) => l.View.Trucks[0].Anchor == 1 && r.View.Trucks[0].Anchor == 1);
        Tap(2, Button.R);
        Wait("requested control", (l,r) => l.Prompt == "RequestControl");
        Tap(1, Button.Y);
        Wait("remote control", (l,r) => l.Operators[0] == 2 && r.Operators[0] == 2);
        float before = a.Latest!.View.Trucks[0].Length;
        Wait("reel", (l,r) => l.View.Trucks[0].Length < before - .25f && r.Motors[0] == 1, second:Button.In);
        b.Send(new Pad(Button.Clear, 0));
        Wait("motor released", (l,r) => l.Motors[0] == 0 && r.Motors[0] == 0);
        Wait("pay out", (l,r) => l.View.Trucks[0].Length > before && r.Motors[0] == 2, second:Button.Out);
        b.Send(default);
        Tap(2, Button.X);
        Wait("detach", (l,r) => l.View.Trucks[0].Anchor == 0 && r.View.Trucks[0].Anchor == 0);
        Tap(2, Button.Reset);
        Wait("guest reset", (l,r) => l.Round == 3 && r.Round == 3 && Home(l) && Home(r));
    }
}
