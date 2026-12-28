using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Loader;

internal static partial class Program
{
    private static int count;
    private sealed class Instance : IDisposable
    {
        private readonly AssemblyLoadContext scope;
        public readonly Action<int> Step;
        public readonly Action<string, bool> Key;
        public readonly Func<string, string> Read;
        public readonly Action<int,string,string> Receive;
        private readonly Action end;
        public Instance(int user, int driver, Action<int,string,string> send)
        {
            scope = new AssemblyLoadContext("Player" + user, isCollectible: true);
            var code = scope.LoadFromAssemblyPath(typeof(Program).Assembly.Location);
            var endpoint = code.GetType("Client");
            T Entry<T>(string name) where T : Delegate => endpoint.GetMethod(name).CreateDelegate<T>();
            Step = Entry<Action<int>>("Step");
            Key = Entry<Action<string, bool>>("Key");
            Read = Entry<Func<string, string>>("Read");
            end = Entry<Action>("End");
            Receive = code.GetType("JoofOTHFramework.HillNet").GetMethod("Receive").CreateDelegate<Action<int,string,string>>();
            Entry<Action<int,int,Action<int,string,string>>>("Init")(user, driver, send);
        }
        public void Quit() => end();
        public void Dispose() { end(); scope.Unload(); }
    }

    public static int Main(string[] args)
    {
        try
        {
            int trips = 3, seed = 1063;
            if (args.Length != 0 && (args.Length != 3 || args[0] != "--stress" ||
                !int.TryParse(args[1], out trips) || trips is < 3 or > 10000 ||
                !int.TryParse(args[2], out seed)))
                throw new ArgumentException("Use --stress <trips per driver from 3 to 10000> <seed>");
            CheckSeatTransitions(1);
            CheckSeatTransitions(2);
            Scenario(1);
            Scenario(2);
            RunStress(1,seed,trips);
            RunStress(2,unchecked(seed+1426),trips);
            if (args.Length == 0)
                foreach (int driver in new[] { 1, 2 })
                {
                    WalkingControls(driver, true);
                    WalkingControls(driver, false);
                    WalkingControls(driver, true, lateScenery: true);
                }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        Console.WriteLine($"PASS {count} linked plugin checks (two isolated assembly contexts, simulated framework)");
        return 0;
    }

    private static void Scenario(int driver)
    {
        int tick = 0;
        bool blackout = false;
        bool losePoses = false;
        int posesDropped = 0;
        var queue = new Queue<(int id,int sender,string channel,string payload)>();
        using var one = new Instance(1, driver, (id, channel, data) => queue.Enqueue((id,1,channel,data)));
        using var two = new Instance(2, driver, (id, channel, data) => queue.Enqueue((id,2,channel,data)));
        var d = driver == 1 ? one : two;
        var p = driver == 1 ? two : one;
        void Advance(int frames = 5)
        {
            for (int f = 0; f < frames; f++)
            {
                if (blackout) queue.Clear();
                while (queue.TryDequeue(out var item))
                {
                    if (item.id == item.sender || item.id is < 1 or > 2) throw new Exception("Wrong channel destination");
                    if (losePoses && SplitPresentation(item.channel,item.payload,(channel,data)=>
                    {
                        if (channel.Contains("pose")) posesDropped++;
                        else (item.id==1 ? one : two).Receive(item.sender,channel,data);
                    })) continue;
                    if (losePoses && item.channel.Contains("pose"))
                    {
                        posesDropped++;
                        continue;
                    }
                    (item.id == 1 ? one : two).Receive(item.sender, item.channel, item.payload);
                }
                ++tick;
                one.Step(tick);
                two.Step(tick);
            }
        }
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception($"{name}, tick {tick}. P1: {one.Read("hud")} P2: {two.Read("hud")}\n" +
                one.Read("log") + "\n" + two.Read("log"));
            Console.WriteLine($"PASS P{driver} driving | {name}");
            count++;
        }
        void Tap(Instance endpoint, string key)
        {
            endpoint.Key("leftCtrlKey", true);
            endpoint.Key(key + "Key", true);
            Advance(1);
            endpoint.Key(key + "Key", false);
            endpoint.Key("leftCtrlKey", false);
            Advance();
        }

        Advance(12);
        Check(d.Read("channels") == "3" && p.Read("channels") == "3" &&
            d.Read("rider") == "seat" && p.Read("rider") == "seat", "co-op negotiation and initial snapshots");
        Tap(p, "e");
        Check(p.Read("rider") == "walk" && d.Read("rider") == "walk" && p.Read("parked") == "ExternallyEngaged",
            "both projected players see the walking passenger");
        Tap(p, "f");
        Check(p.Read("rider")=="walk" && d.Read("rider")=="walk",
            "stock Feedback chord never boards");
        Tap(p, "j");
        Check(p.Read("rider") == "seat" && d.Read("rider") == "seat" && d.Read("axes") == "stock" &&
            p.Read("axes") == "parked", "direct boarding preserves only the driver's throttle and steering");
        Tap(p, "e");
        // Keep the ordered decisions, lose only the movement packets for pickup.
        losePoses = true;
        Tap(p, "g"); Advance(13);
        Check(posesDropped > 0 && p.Read("rider") == "hook" && d.Read("rider") == "hook",
            "both players see the carried hook during a pose outage");
        Tap(p, "b");
        Check(p.Read("rider") == "walk" && d.Read("rider") == "walk",
            "cancellation is visible without a fresh pose");
        losePoses = false;
        Tap(p, "g"); Advance(8);
        Check(p.Read("rider") == "hook" && d.Read("rider") == "hook" && p.Read("preview") == "no", "carry pose is shared");
        p.Key("wKey", true); Advance(52); p.Key("wKey", false); Advance(8);
        string marker = driver == 1 ? "clip anchor" : "clip ground anchor";
        Check(p.Read("preview") == "clip" && p.Read("hud").Contains(marker), "mapped walking input reaches " + marker);
        if (driver == 2)
        {
            // Simulate networked stock replacement reaching the driver first.
            d.Key("replaceAnchor", true);
            Tap(p, "c"); Advance(6);
            Check(d.Read("clip") == "0" && p.Read("rider") == "hook" && d.Read("rider") == "hook",
                "same-position portable replacement rejects stale operator target without dropping the hook");
            p.Key("replaceAnchor", true); Advance(168);
            Check(d.Read("clip") == "0" && p.Read("preview") == "clip", "no automatic clip on a replacement");
        }
        Tap(p, "c"); Advance(6);
        Check(d.Read("clip") == "1" && p.Read("clip") == "0" && p.Read("hud").Contains($"P{driver} cable"), "only input owner commits clip and reports cable");
        p.Key("companion", true); Advance(2);
        Check(p.Read("hud").Contains("paused"), "native foreground vetoes stale Unity focus at startup");
        p.Key("focus", false); Advance(2);
        p.Key("leftBracketKey", true); Advance(20);
        p.Key("focus", true); p.Key("companion", false); Advance(20);
        Check(p.Read("starts") == "0" && d.Read("starts") == "0" && d.Read("bits") == "2",
            "a key pressed while inactive stays inhibited when focus returns");
        p.Key("leftBracketKey", false); Advance();
        // A previously focused local game puts GameHasNoFocus above Driving.
        d.Key("blur", true); d.Key("companion", true); d.Key("focus", false); Advance(2);
        p.Key("leftBracketKey", true); Advance(25);
        Check(d.Read("bits") == "10" && d.Read("hud").Contains("paused") &&
            d.Read("stroke") == p.Read("stroke") && d.Read("starts") == "1",
            "one press in the active window starts one stroke through the paired driver");
        d.Key("blur", false); d.Key("focus", true); d.Key("companion", false); Advance(2);
        Check(d.Read("bits") == "10" && d.Read("axes") == "stock" && p.Read("bits") == "2" && p.Read("axes") == "parked",
            "remote pull persists across refreshes with stock driver axes");
        blackout = true;
        Advance(16);
        Check(d.Read("bits") == "2" && d.Read("release") == "0", "blackout stops the motor within 400 ms without detaching");
        Advance(32);
        queue.Clear();
        blackout = false;
        Advance(32);
        Check(d.Read("bits") == "2" && p.Read("stroke") == "0" && d.Read("stroke") == "0" &&
            d.Read("starts") == "1", "reconnection reconciles a missed stop without restarting a held key");
        p.Key("leftBracketKey", false); Advance();
        p.Key("leftBracketKey", true); Advance(10);
        Check(d.Read("bits") == "10" && d.Read("starts") == "2", "a fresh press starts a second stroke");
        d.Key("backslashKey", true); Advance(); d.Key("backslashKey", false); Advance(18);
        Check(d.Read("bits") == "2" && p.Read("stroke") == "0" && d.Read("starts") == "2",
            "driver stop retires the remote stroke with the operator's button held");
        p.Key("leftBracketKey", false); Advance();
        p.Key("leftBracketKey", true); Advance();
        Check(d.Read("bits") == "10" && d.Read("starts") == "3", "new press after explicit stop");
        p.Key("leftBracketKey", false); Advance();
        Check(d.Read("bits") == "2" && d.Read("release") == "0" && d.Read("stroke") == "0",
            "release retires the stroke and preserves the stock cable");
        p.Key("rightBracketKey", true); Advance();
        Check(d.Read("bits") == "34", "operator extends from outside");
        p.Key("rightBracketKey", false); Advance();

        // Keep the operator's key down throughout. The driver must cut the
        // relay independently, even before an operator key-up can arrive.
        foreach (bool loading in new[] { false, true })
        {
            string cause = loading ? "loading beneath window blur" : "unrelated foreground application";
            d.Key("blur", true); d.Key("companion", true); d.Key("focus", false); Advance(2);
            p.Key("leftBracketKey", true); Advance(10);
            string starts = d.Read("starts"), stroke = d.Read("stroke");
            Check(d.Read("bits") == "10" && stroke != "0" && stroke == p.Read("stroke"),
                $"paired pull is active before {cause}");
            if (loading) d.Key("blurLoading", true);
            else d.Key("companion", false);

            void CheckNeutral(string phase)
            {
                bool neutral = true;
                for (int i = 0; i < 20; i++)
                {
                    Advance(1);
                    neutral &= d.Read("bits") == "2" && d.Read("axes") == "stock" &&
                        p.Read("bits") == "2" && p.Read("axes") == "parked";
                }
                Check(neutral && d.Read("starts") == starts && d.Read("stroke") == "0" &&
                    p.Read("stroke") == "0" && d.Read("release") == "0", $"{cause} | {phase}");
            }
            CheckNeutral("neutral from first sample with cable attached and driver axes intact");
            d.Key("blur", true); d.Key("companion", true);
            CheckNeutral("restoring the paired relay cannot restart a held input");
            d.Key("blur", false); d.Key("focus", true); d.Key("companion", false);
            CheckNeutral("refocusing the driver cannot restart a held input");
            p.Key("leftBracketKey", false); Advance();
            d.Key("blur", true); d.Key("companion", true); d.Key("focus", false); Advance(2);
            p.Key("leftBracketKey", true); Advance(10);
            Check(d.Read("bits") == "10" && int.Parse(d.Read("starts")) == int.Parse(starts) + 1 &&
                d.Read("stroke") != "0" && d.Read("stroke") != stroke && d.Read("stroke") == p.Read("stroke"),
                $"{cause} | a fresh press starts exactly one new paired pull");
            p.Key("leftBracketKey", false); Advance();
            Check(d.Read("bits") == "2" && d.Read("release") == "0" &&
                d.Read("stroke") == "0" && p.Read("stroke") == "0", $"{cause} | key-up stops without detaching");
            d.Key("blur", false); d.Key("focus", true); d.Key("companion", false); Advance(2);
        }
        d.Key("companion", true); d.Key("focus", false); Advance(2);
        Tap(p, "x");
        Check(d.Read("release") == "1" && p.Read("release") == "0" && d.Read("bits") == "2",
            "one manual detach reaches the background driver after the operator lets go");
        d.Key("focus", true); d.Key("companion", false); Advance(2);
        Tap(p, "home");
        Check(p.Read("mode") == "drive" && p.Read("parked") == "AutoHandbrake", "return-home restores map and parking state");
        Tap(p, "e"); Tap(p, "j");
        Check(p.Read("rider") == "seat" && p.Read("steering") == "no", "passenger boards before connection loss");
        one.Key("channel", false);
        two.Key("channel", false);
        Advance(25);
        Check(p.Read("parked") == "AutoHandbrake" && p.Read("steering") == "yes",
            "loss of the shared channel restores the passenger controls");
        Check(one.Read("rider") == (driver == 1 ? "missing" : "seat"),
            "withdrawn mod participant leaves no orphaned passenger visual");
        one.Key("channel", true);
        two.Key("channel", true);
        Advance(55);
        Check(p.Read("mode") == "drive" && p.Read("rider") == "seat" && d.Read("rider") == "seat",
            "same roster can rejoin in a fresh state");
        Tap(p, "e"); Tap(p, "j");
        Advance(260);
        Check(p.Read("rider") == "seat" && p.Read("steering") == "no" && d.Read("steering") == "yes",
            "a quiet ride stays connected on a healthy link");
        blackout = true;
        Advance(260);
        Check(p.Read("parked") == "AutoHandbrake" && p.Read("steering") == "yes" && p.Read("mode") == "drive",
            "a silent peer with a visible lobby entry cannot strand the passenger");
        queue.Clear();
        blackout = false;
        Advance(115);
        Check(p.Read("mode") == "drive" && d.Read("rider") == "seat", "a recovered connection starts at home");
        Tap(p, "e"); Tap(p, "j");
        Check(p.Read("rider") == "seat" && p.Read("steering") == "no", "direct boarding works after a silent link timeout");
        one.Quit(); two.Quit();
        Check(one.Read("iterators") == "ok" && two.Read("iterators") == "ok", "split IL2CPP player iterators advance and dispose on both sides");
        Check(one.Read("clean") == "yes" && two.Read("clean") == "yes", "both instances release controls, hooks and rendered objects");
        Check(one.Read("restart") == "ok" && two.Read("restart") == "ok", "framework without unregister reuses handlers with no stale messages");
    }
}
