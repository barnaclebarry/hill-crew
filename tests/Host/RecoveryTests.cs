using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests;

internal static partial class Program
{
    static partial void MoreScenarios()
    {
        InputTests();
        Recovery(1);
        Recovery(2);
        LongWalk(1);
        LongWalk(2);
        GameTests();
    }

    static partial void GameTests();

    // Exercise the actual message codec and both independent clocks. A flat
    // course tests the walking policy. Streaming still needs the live route.
    private static void LongWalk(int driver)
    {
        using var trip=new Convoy(driver);
        var p=trip.Rider;
        var d=trip.Driver;
        d.Cable=77;
        p.Tap(ActionKind.Exit);
        trip.Advance(8);
        var parked=p.Feet;
        trip.Position=new Vec(0,0,1000);
        trip.Advance(36);
        trip.Assert(p.Body && p.Feet==parked && p.Self.Mode==Mode.Walking && p.LookingAtWalker,
            "stationary walker stays put when the other truck leaves");
        trip.Position=default;
        trip.Advance(8);
        foreach (int distance in new[] { 50,59,61,250,1000 })
        {
            p.Axes=new(0,1,0,true);
            int frames=(int)Math.Ceiling((distance-p.Feet.Z)/(.025*5.4));
            trip.Advance(frames+1);
            p.Axes=default;
            trip.Advance(14);
            trip.Assert(p.Body && p.Parked && p.Feet.Z>=distance-.08f && p.Feet.Z<distance+.4f &&
                p.Self.Mode==Mode.Walking && d.People[p.Me].Mode==Mode.Walking && !d.Humans[p.Me].Seated &&
                Math.Abs(d.Humans[p.Me].Pieces[0].Center.Z-p.Feet.Z)<.15f &&
                !p.Decisions.Any(x=>x.Request.Intent.Kind==ActionKind.ReturnHome),
                $"walker, peer and parked controls agree at {distance} m");
            if (distance is 59 or 61)
            {
                p.Key(ActionKind.ReelIn,true);
                trip.Advance(8);
                trip.Assert(d.Buttons(d.Bus.Current.NowMs).AttachAndPullWinch==(distance==59) &&
                    p.Self.Mode==Mode.Walking,$"only motor eligibility changes at {distance} m");
                p.Key(ActionKind.ReelIn,false);
                trip.Advance(20);
            }
        }
        p.Tap(ActionKind.ReturnHome);
        trip.Advance(8);
        trip.Assert(p.Self.Mode==Mode.Driving && p.Self.Current==p.Home && !p.Body &&
            p.Decisions.Count(x=>x.Request.Intent.Kind==ActionKind.ReturnHome && x.Accepted)==1,
            "manual return still works after a kilometre");
    }

    private static void InputTests()
    {
        var packaged = CrewSettings.Read(AppContext.BaseDirectory);
        var builtIn = new CrewSettings();
        Check(File.Exists(Path.Combine(AppContext.BaseDirectory, "HillCrew.json")) &&
              packaged.Keys.OrderBy(x => x.Key).SequenceEqual(builtIn.Keys.OrderBy(x => x.Key)) &&
              packaged.Help == builtIn.Help && packaged.Multiplayer && packaged.Enabled &&
              packaged.ShowHints && !packaged.Diagnostics, "packaged controls and defaults match");
        var keys = new HashSet<string>();
        var events = new List<Input>();
        int help = 0;
        var config = CrewSettings.Parse("{\"Keys\":{\"Exit\":\"Ctrl+J\"}}");
        Check(config.Keys["Exit"] == "Ctrl+J" && config.Keys["Board"] == "Ctrl+K",
            "legacy partial maps keep a custom J key");
        var old = new CrewSettings { Diagnostics = true };
        old.Keys["Board"] = "Ctrl+F";
        old.Keys["Approve"] = "Ctrl+E"; // may duplicate active keys after migration
        old.Keys["Deny"] = "Ctrl+N";
        old.Keys["RequestControl"] = "Ctrl+R";
        old.Keys["Revoke"] = "Ctrl+V";
        var upgraded = CrewSettings.Parse(System.Text.Json.JsonSerializer.Serialize(old));
        Check(upgraded.Diagnostics && upgraded.Keys["Board"] == "Ctrl+J",
            "legacy default no longer opens stock feedback");
        Check(CrewSettings.Parse("{\"Keys\":{\"Board\":\"Ctrl+U\"}}").Keys["Board"] == "Ctrl+U",
            "explicit boarding key retained");
        Check(CrewSettings.Parse("{\"Help\":\"Ctrl+j\"}").Keys["Board"] == "Ctrl+K",
            "custom help wins over inherited shortcut");
        Check(upgraded.Keys.Count == 11 && !upgraded.Keys.Keys.Any(x =>
            x is "Approve" or "Deny" or "RequestControl" or "Revoke"),
            "existing control files drop retired bindings without rewriting them");
        var legacy = new ControlRouter(upgraded, events.Add, () => help++);
        legacy.Sample(true, _ => false);
        legacy.Sample(true, key => key is "leftCtrlKey" or "rKey" or "yKey" or "nKey" or "vKey");
        legacy.Sample(true, _ => false);
        Check(events.Count == 0, "previous sharing keys never send an action");
        var router = new ControlRouter(config, events.Add, () => help++);
        void Poll() => router.Sample(true, keys.Contains);
        Poll();
        keys.Add("jKey");
        Poll();
        keys.Add("leftCtrlKey");
        Poll();
        Check(events.Count == 0, "an already held movement key cannot trigger a modifier action");
        keys.Remove("jKey");
        Poll();
        keys.Add("jKey");
        Poll(); Poll(); Poll();
        keys.Clear();
        Poll();
        Check(events.SequenceEqual(new[] { new Input(ActionKind.Exit, true), new Input(ActionKind.Exit, false) }),
            "rebound one-shot actions fire on edges only");
        keys.Add("leftBracketKey");
        Poll();
        router.Sample(false, keys.Contains);
        Poll();
        Check(events.Count == 4 && events[^1] == new Input(ActionKind.ReelIn, false), "focus loss releases motor and requires fresh input");
        keys.Clear(); Poll();
        keys.Add("leftBracketKey"); Poll();
        Check(events.Count == 5 && events[^1].Held, "fresh pull after focus return");
        keys.Add("f9Key"); Poll(); Poll();
        Check(help == 1, "one help toggle per press");
        config.Keys["Clip"] = "Ctrl+J";
        Expect<InvalidDataException>(() => new ControlRouter(config, events.Add, () => {}));
        Expect<InvalidDataException>(() => CrewSettings.Parse("{\"Keys\":{\"Wrong\":\"L\"}}"));
        Check(true, "invalid or conflicting actions fail before gameplay");
    }

    private static void Recovery(int driver)
    {
        using var trip = new Convoy(driver);
        var p = trip.Rider;
        var d = trip.Driver;
        d.Cable = 77;
        p.Tap(ActionKind.Exit);
        trip.Advance(8);
        trip.Board();
        p.Key(ActionKind.ReelIn, true);
        trip.Advance(6);
        var first = d.Drives.Last(x => x.Direction == Direction.In);
        p.Mute = true;
        p.Key(ActionKind.ReelIn, false);
        trip.Assert(d.Buttons(first.ExpiresLocalMs - 1).AttachAndPullWinch &&
            d.Buttons(first.ExpiresLocalMs) == default && d.Buttons(first.ExpiresLocalMs + 1) == default && d.Cable == 77, "lost Stop expires at exactly 400 ms and leaves cable attached");
        d.Bus.Emit(first with { ExpiresLocalMs = first.ExpiresLocalMs + 400 });
        trip.Assert(d.Buttons(first.ExpiresLocalMs + 1) == default, "late pulse cannot revive the expired grant");
        p.Mute = false;
        trip.Advance(24);
        p.Key(ActionKind.PayOut, true);
        trip.Advance();
        d.Winch.Suspend();
        trip.Advance();
        trip.Assert(d.Buttons(d.Bus.Current.NowMs) == default && d.Cable == 77, "driver menu disables remote motion");
        p.Key(ActionKind.PayOut, false);
        d.Winch.Resume();
        trip.Advance();
        p.Key(ActionKind.ReelIn, true);
        trip.Advance();
        var stock = new WinchButtons(false, false, true);
        trip.Assert(d.Buttons(d.Bus.Current.NowMs, stock) == stock, "stock driver release always wins");
        p.Key(ActionKind.ReelIn, false);
        trip.Advance();
        p.Key(ActionKind.PayOut, true);
        trip.Advance();
        p.Linked = d.Linked = false;
        trip.Advance(24);
        trip.Assert(d.Buttons(d.Bus.Current.NowMs) == default && d.Cable == 77, "operator loss stops the driver-side motor");
        p.Bus.Restart(p.Bus.Current with { Epoch = 2 }, "map replacement");
        d.Bus.Restart(d.Bus.Current with { Epoch = 2 }, "map replacement");
        trip.Assert(p.MapsPushed == p.MapsPopped && !p.Parked && !p.Body && !p.Seats.SuppressDriving &&
            p.Humans.Count == 0 && d.Humans.Count == 0 && p.Lines.Count == 0, "scene reset releases control leases and human objects");
    }
}
