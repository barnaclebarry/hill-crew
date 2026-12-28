using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using HillCrew.Net;

internal static partial class Program
{
    private readonly record struct Msg(int From, int To, string Channel, string Payload);
    // Fault injection works on individual logical poses, even when the
    // adapter sends them in one frame with ordered sounds or lamp commands.
    private static bool SplitPresentation(string channel,string body,Action<string,string> route)
    {
        if (channel!="HillCrew.view.v1") return false;
        var frame=JsonSerializer.Deserialize<HillNetTransport.Envelope>(body);
        if (!HillNetTransport.TryUnpack(frame,out var parts)) throw new Exception("Malformed display frame");
        foreach (var part in parts)
        {
            var packet=new HillNetTransport.Envelope{Data=Convert.ToBase64String(part.Bytes)};
            route(part.Pose ? "HillCrew.pose.v1" : "HillCrew.v1",JsonSerializer.Serialize(packet));
        }
        return true;
    }

    private static void RunStress(int driver, int seed, int cycles)
    {
        var watch = Stopwatch.StartNew();
        var rng = new Random(seed);
        var deadlines = new int[3];
        var packets = new PriorityQueue<Msg, (int, int)>();
        int frame = 0, serial = 0, repeated = 0, lost = 0, poses = 0, interrupted = 0, worstCut = 0, checks = 0;
        bool offline = false;
        // Commands keep their order over a 25–100 ms one-way delay, with 5% duplicate
        // deliveries. Poses may arrive out of order and have a 20% drop probability.
        void Route(int from, int to, string ch, string body)
        {
            if (from == to || to < 1 || to > 2) throw new Exception("Wrong peer");
            if (offline) { interrupted++; return; }
            if (SplitPresentation(ch,body,(c,b)=>Route(from,to,c,b))) return;
            bool pose = ch.Contains("pose");
            if (pose) { poses++; if (rng.NextDouble() < .20) { lost++; return; } }
            int tick = frame + rng.Next(1, 5);
            if (!pose) deadlines[to] = tick = Math.Max(tick, deadlines[to]);
            var m = new Msg(from, to, ch, body);
            packets.Enqueue(m, (tick, ++serial));
            if (!pose && rng.Next(20) == 0) { repeated++; packets.Enqueue(m, (tick, ++serial)); }
        }
        using var one = new Instance(1, driver, (id, ch, body) => Route(1, id, ch, body));
        using var two = new Instance(2, driver, (id, ch, body) => Route(2, id, ch, body));
        var p = driver == 1 ? two : one;
        var d = driver == 1 ? one : two;
        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception($"P{driver} driving, seed {seed} at {frame * 25}ms. {message}\nDriver HUD {d.Read("hud")}\nRider HUD {p.Read("hud")}\nDriver log {d.Read("log")}\nRider log {p.Read("log")}");
            checks++;
        }
        void Next(int n = 1)
        {
            while (n-- > 0)
            {
                frame++;
                while (packets.TryPeek(out _, out var priority) && priority.Item1 <= frame)
                {
                    var m = packets.Dequeue();
                    (m.To == 1 ? one : two).Receive(m.From, m.Channel, m.Payload);
                }
                if ((frame & 1) == 0) { one.Step(frame); two.Step(frame); }
                else { two.Step(frame); one.Step(frame); }
                Check(d.Read("steering") == "yes" && p.Read("bits") == "2", "control isolation");
            }
        }
        void Tap(Instance peer, string letter)
        {
            peer.Key("leftCtrlKey", true); peer.Key(letter + "Key", true); Next();
            peer.Key(letter + "Key", false); peer.Key("leftCtrlKey", false); Next(18);
        }
        Next(80);
        for (int cycle = 1; cycle <= cycles; cycle++)
        {
            Tap(p, "e");
            Check(p.Read("rider") == "walk" && d.Read("rider") == "walk", "did not exit");
            Tap(p, "j"); Next(120);
            Check(p.Read("rider") == "seat" && p.Read("steering") == "no" && d.Read("rider") == "seat", "seat state");
            Tap(p, "e");
            Tap(p, "g");
            Check(p.Read("rider") == "hook" && d.Read("rider") == "hook", "pickup");
            p.Key("wKey", true); Next(52); p.Key("wKey", false); Next(14);
            Check(p.Read("preview") == "clip", "reach");
            Tap(p, "c"); Next(17);
            Check(d.Read("clip") == cycle.ToString() && p.Read("clip") == "0" && p.Read("hud").Contains($"P{driver} cable"), "one owner clip");
            p.Key("leftBracketKey", true); Next(15);
            for (int t = 0; t < 240; t++) { Next(); Check(d.Read("bits") == "10", "unexpected loss of reel"); }
            if ((cycle % 3) == 0)
            {
                // Kill both directions during motion while the roster and channels stay
                // intact. A held key after recovery must not renew the retired stroke.
                offline = true;
                interrupted += packets.Count; packets.Clear();
                int gap = 0;
                while (d.Read("bits") == "10" && gap < 20) { Next(); gap++; }
                worstCut = Math.Max(worstCut, gap * 25);
                Check(gap <= 16 && d.Read("bits") == "2" && d.Read("release") == (cycle - 1).ToString(), "blackout cutoff");
                Next(40); offline = false;
                for (int k = 0; k < 50; k++) { Next(); Check(d.Read("bits") == "2", "stale stroke restarted while operator still holding"); }
                p.Key("leftBracketKey", false); Next(35);
            }
            else { p.Key("leftBracketKey", false); Next(18); }
            Check(d.Read("bits") == "2", "reel release");
            p.Key("rightBracketKey", true); Next(50);
            Check(d.Read("bits") == "34", "pay out");
            p.Key("rightBracketKey", false); Next(18); Tap(p, "x"); Next(12);
            Check(d.Read("release") == cycle.ToString() && p.Read("release") == "0", "one release");
            Tap(p, "home"); Next(30);
            Check(p.Read("parked") == "AutoHandbrake" && p.Read("steering") == "yes" && p.Read("mode") == "drive", "restore");
            if (cycles > 12 && cycle % 30 == 0) Console.WriteLine($"P{driver} seed {seed} / {cycle} trips / simulated {frame * .025:0.0}s / longest cutoff {worstCut} ms");
        }
        one.Quit(); two.Quit();
        Check(one.Read("clean") == "yes" && two.Read("clean") == "yes" && one.Read("iterators") == "ok" && two.Read("iterators") == "ok", "unload");
        count++;
        Console.WriteLine($"PASS P{driver} driving seed {seed}, {cycles} trips, {frame} frames per side, {frame * .025:0.0}s simulated, {checks} checks, {serial} envelopes incl {repeated} repeats, {lost}/{poses} walking poses dropped, {interrupted} messages interrupted by blackouts, worst cutoff {worstCut}ms. Real time {watch.Elapsed.TotalSeconds:0.0}s");
    }
}
