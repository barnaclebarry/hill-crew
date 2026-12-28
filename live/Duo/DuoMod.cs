using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.Net;
using MelonLoader;

[assembly: MelonInfo(typeof(HillCrew.Lab.DuoMod), "Hill Crew Duo Tests", "1.0.0", "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace HillCrew.Lab;

// Test assembly supplied only in the network-isolated Linux fixture. No controller
// enters a signed-in world or modifies the plugin's ordinary session or transport.
public sealed class DuoMod : MelonMod
{
    private const string Root = @"Z:\lab\runs";
    private string run;
    private int me;
    private Milestones log;
    private DuoLink link;
    private DuoTrip trip;
    private IEnumerator<int> route;
    private DuoKeyboard keyboard;
    private string phase = "init";
    private PlayPort port;
    private PlaySession manual;
    private long nextPlay;

    public override void OnInitializeMelon()
    {
        me = Environment.GetEnvironmentVariable("HILLCREW_LAB_PEER") switch { "1" => 1, "2" => 2, _ => 0 };
        if (me == 0 || Environment.GetEnvironmentVariable("HILLCREW_LAB_ENGINE") != "1" ||
            Environment.GetEnvironmentVariable("HILLCREW_LAB_DIR") != Root ||
            !string.Equals(Path.GetFullPath(Environment.CurrentDirectory), @"Z:\lab\game", StringComparison.OrdinalIgnoreCase))
            return;
        run = Environment.GetEnvironmentVariable("HILLCREW_LAB_RUN");
        log = Milestones.Open(run, Path.Combine(Root, "duo"));
        log?.Report("duo-loaded", true, $"player={me}");
    }

    private bool EngineDone()
    {
        // Wait until the standalone engine checks have released all their objects
        // and virtual devices. The host scores that evidence independently.
        string path = Path.Combine(Root, "engine", "events.jsonl");
        if (!File.Exists(path)) return false;
        string row = File.ReadLines(path).LastOrDefault();
        if (row == null) return false;
        using var doc = JsonDocument.Parse(row);
        var record = doc.RootElement;
        if (record.GetProperty("run").GetString() != run || !record.GetProperty("pass").GetBoolean())
            throw new InvalidDataException();
        return record.GetProperty("check").GetString() == "engine-complete";
    }

    public override void OnUpdate()
    {
        if (log == null) return;
        try
        {
            if (!log.Active) { Stop(); return; }
            var plugin = Melon<CrewMod>.Instance;
            if (plugin == null || !plugin.Registered || Live.Get(plugin,"running") is not true)
            {
                if (link != null) throw new InvalidOperationException("Plugin stopped");
                return;
            }
            if (Live.Get(plugin,"session") is not GameSession game || game.Host != null || game.Runner != null)
                throw new InvalidOperationException("Unexpected game session");
            if (link == null)
            {
                phase = "engine";
                if (!EngineDone()) return;
                if (game.Network is not HillNetTransport)
                    throw new InvalidOperationException("Framework registration unavailable");
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(@"Mods\HillCrew.dll")));
                log.Report("duo-plugin", true, sha);
                phase = "loopback";
                link = new DuoLink(me, run);
            }
            if (!link.Ready)
            {
                link.Poll();
                if (!link.Ready) return;
                log.Report("duo-linked", true, $"{link.LocalId} {link.PeerId}");
                if (Environment.GetEnvironmentVariable("HILLCREW_LAB_PLAY") == "1")
                {
                    phase = "practice";
                    manual = new PlaySession(run, me, link);
                    port = new PlayPort(run, me);
                    log.Report("play-listening", true, $"player={me}");
                    return;
                }
                phase = "keyboard";
                keyboard = new DuoKeyboard();
                trip = new DuoTrip(me, link, keyboard.Set, keyboard.Pressed, log.Report,
                    Environment.GetEnvironmentVariable("HILLCREW_LAB_BLOCKED_EXIT")=="1");
                route = trip.Run().GetEnumerator();
                phase = "trip";
                return;
            }
            if (manual != null)
            {
                long now = Environment.TickCount64;
                if (now < nextPlay) return;
                nextPlay = Math.Max(nextPlay + 50, now);
                var frame = manual.Step(port.Poll());
                if (frame != null)
                {
                    port.Publish(frame);
                    log.Report("play-ready", true, $"player={me}");
                }
                return;
            }
            if (route.MoveNext()) return;
            phase = "finish";
            int tick = trip.Tick;
            // Both actors must reach this final barrier after releasing local state.
            link.Exchange(tick + 1);
            string traffic = $"{tick} {link.Sent} {link.Received} {link.SentPoses} {link.ReceivedPoses} {link.Dropped}";
            string digests = $"{link.SentDigest} {link.ReceivedDigest}";
            Release();
            log.Report("duo-traffic", true, traffic);
            log.Report("duo-transcript", true, digests);
            log.Report("duo-complete", true, "both-drivers");
            Stop();
        }
        catch (Exception ex)
        {
            var cause = ex.GetBaseException();
            string at = $"{phase} {trip?.Phase} tick={trip?.Tick} {cause.GetType().Name}";
            log?.Report("duo-error", false, at);
            // Only this private, disposable container receives diagnostic traces.
            LoggerInstance.Error($"Duo failed at {at}\n{cause}");
            Stop();
        }
    }

    private void Release()
    {
        try
        {
            try { route?.Dispose(); }
            finally
            {
                try { port?.Dispose(); }
                finally { manual?.Dispose(); port = null; manual = null; }
            }
        }
        finally
        {
            route = null;
            try { keyboard?.Dispose(); }
            finally
            {
                keyboard = null;
                link?.Dispose();
                link = null;
            }
        }
    }

    private void Stop()
    {
        try { Release(); }
        catch { log?.Report("duo-error", false, "teardown"); }
        log?.Dispose();
        log = null;
    }

    public override void OnApplicationQuit() => Stop();
    public override void OnDeinitializeMelon() => Stop();
}

internal sealed class DuoKeyboard : IDisposable
{
    private readonly Type input = Live.TypeOf("UnityEngine.InputSystem.InputSystem");
    private readonly object device;
    private readonly Dictionary<string, UnityKey> buttons = new();

    public DuoKeyboard()
    {
        device = Live.Call(input, "AddDevice", "Keyboard", "HillCrewDuoKeyboard", null);
        try
        {
            if (device == null || Live.Get(device, "deviceId") is not int id ||
                Live.Get(UnityKey.Keyboard, "deviceId") is not int active || id != active)
                throw new InvalidOperationException("Keyboard registration");
            foreach (string key in new[] { "leftCtrlKey", "eKey", "jKey", "yKey", "nKey", "gKey",
                "bKey", "cKey", "rKey", "xKey", "homeKey", "leftBracketKey", "rightBracketKey" })
                buttons.Add(key, new UnityKey(UnityKey.Keyboard, key));
        }
        catch { Dispose(); throw; }
    }

    public void Set(string name, bool down)
    {
        if (down) buttons[name].Press();
        else buttons[name].Release();
    }

    public bool Pressed(string name) => buttons.TryGetValue(name, out var control) && control.Down;

    public void Dispose()
    {
        if (device == null || Live.Get(device,"added") is false) return;
        try { foreach (var item in buttons.Values) item.Release(); }
        finally
        {
            Live.Invoke(input,"RemoveDevice", out _, device);
            if (Live.Get(device,"added") is not false) throw new InvalidOperationException("Keyboard cleanup");
        }
    }
}
