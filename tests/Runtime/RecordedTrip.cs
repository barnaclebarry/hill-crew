using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.Seats;
using Il2Cpp;
using UnityEngine.InputSystem;

internal static partial class Program
{
    // Exercise today's plugin and the same two passive observers used in Steam.
    // Use the recorded event gaps as a frame schedule, never as observer inputs.
    private static void ReplaySolo()
    {
        using var source = typeof(Program).Assembly.GetManifestResourceStream("HillCrew.RecordedSolo");
        using var data = JsonDocument.Parse(source);
        var recording = data.RootElement;
        var milestones = recording.GetProperty("atMs");
        long Time(string name) => milestones.GetProperty(name).GetInt64();
        var expected = milestones.EnumerateObject().Select(p => p.Name)
            .Where(n => n != "probe-loaded" && n != "unity-frame").ToArray();
        Assert(recording.GetProperty("kind").GetString() == "RECORDED" &&
            recording.GetProperty("suite").GetString() == "Solo" && expected.Length == 9,
            "use the recorded solo trip including pickup and cancel");
        var seen = new List<string>();
        var errors = new List<string>();
        void Report(string name, bool pass, string detail)
        {
            if (pass) seen.Add(name);
            else errors.Add(name + " " + detail);
        }
        var build = new Version(CrewMod.ReleaseVersion + ".0");
        using var probe = new Observer(Report, build);
        probe.Matches(build, CrewMod.ReleaseVersion);
        void Observe() => probe.Update(Session, Session.Host.Bus, Session.Samples, Session.MotorBound, now);
        void Tick()
        {
            Frame();
            Sample(Local);
            Observe();
        }
        void Chord(Button key)
        {
            K.leftCtrlKey.isPressed = key.isPressed = true;
            Tick();
            K.leftCtrlKey.isPressed = key.isPressed = false;
            Tick();
            Tick();
        }
        Observe();
        Tick();
        var mount = Local.vehicleBase.winch;
        var targets = mount.WorldAnchorPoints.ToArray();
        mount.WorldAnchorPoints.Clear(); // The cabin offered a free socket and no clip target.
        long start = now;
        void WaitFor(string name, int lead = 0)
        {
            long offset = Time(name) - Time("people-exit") - lead;
            if (offset > 26000) throw new Exception("Unexpected solo trip duration");
            while (now - start < offset) Tick();
        }
        Chord(K.eKey);
        Assert(Session.Host.Module<SeatModule>().SuppressDriving, "replay exits at the driver's door");
        WaitFor("rig-pickup");
        Chord(K.gKey);
        Assert(Session.Host.Module<HookModule>().Preview?.CanClip == false,
            "replay carries from a child mount without a nearby anchor");
        WaitFor("rig-cancel");
        Chord(K.bKey);
        Assert(Session.Host.Module<HookModule>().Preview == null && mount.Clips == 0,
            "replay cancels the free hook without attachment");
        // On the flat fixture, fifty 20 ms frames cover a little over two metres.
        WaitFor("people-walk", 1000);
        foreach (var key in new[] { K.aKey, K.dKey })
        {
            key.isPressed = true;
            for (int i = 0; i < 50; i++) Tick();
            key.isPressed = false;
            Tick();
        }
        WaitFor("people-return");
        Chord(K.jKey);
        for (int i = 0; i < 8; i++) Tick();
        mount.WorldAnchorPoints.AddRange(targets);
        Assert(errors.Count == 0, errors.Count == 0 ? "replay observers agree" : string.Join(", ", errors));
        Assert(seen.Count == expected.Length && expected.All(seen.Contains),
            "replay session and gameplay milestones match Steam, observed " + string.Join(", ", seen));
        // Hand and exit can land in either order when two callbacks share a frame.
        var actions = new[] { "people-exit", "rig-pickup", "rig-cancel", "people-walk", "people-return" };
        Assert(seen.Where(actions.Contains).SequenceEqual(actions) && expected.Where(actions.Contains).SequenceEqual(actions),
            "replay trips follow the live action order");
        Assert(!Session.Host.Module<SeatModule>().SuppressDriving && GameInput.CurrentMap == GameInput.Map.Driving &&
            Sample(Local).Steering == .73f, "replay returns steering to the driver");
    }
}
