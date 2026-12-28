using System;
using System.IO;
using HillCrew.Host;
using MelonLoader;

[assembly: MelonInfo(typeof(HillCrew.Lab.EngineMod), "Hill Crew Engine Tests", "1.0.0", "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace HillCrew.Lab;

public interface IEngineCase : IDisposable
{
    bool Step(int frame, Action<string, bool, string> report);
}

// Only the network-isolated Wine launcher supplies this assembly, directory and separate permit.
// Never use a native Steam run as the target of these synthetic scene objects.
public sealed class EngineMod : MelonMod
{
    private Milestones log;
    private IEngineCase people, rigging, winch, keyboard, views;
#if HILLCREW_CABIN_LAB
    private IEngineCase cabin;
    private const string Completed=CabinEngine.Passed;
#else
    private const string Completed="cases-finished";
#endif
    // The software-rendered variant advances the same 157-frame course slowly.
    // Keep the step ceiling and motion clocks identical in both environments.
    private long wallLimitMs;
    private int frame;
    private bool ready, failed;

    public override void OnInitializeMelon()
    {
        if (Environment.GetEnvironmentVariable("HILLCREW_LAB_ENGINE") != "1" ||
            Environment.GetEnvironmentVariable("HILLCREW_LAB_DIR") != @"Z:\lab\runs" ||
            !string.Equals(Path.GetFullPath(Environment.CurrentDirectory), @"Z:\lab\game", StringComparison.OrdinalIgnoreCase)) return;
        wallLimitMs = Environment.GetEnvironmentVariable("HILLCREW_LAB_RENDER") == "1" ? 360_000 : 120_000;
        log = Milestones.Open(Environment.GetEnvironmentVariable("HILLCREW_LAB_RUN"), @"Z:\lab\runs\engine");
        log?.Report("engine-loaded", true, "isolated-engine");
    }

    private void Report(string id, bool pass, string detail)
    {
        failed |= !pass;
        log.Report(id, pass, detail);
    }

    private void Tick(ref IEngineCase fixture)
    {
        if (fixture == null || !fixture.Step(frame, Report)) return;
        fixture.Dispose();
        fixture = null;
    }

    public override void OnUpdate()
    {
        if (log == null) return;
        try
        {
            if (!log.Active) { Stop(); return; }
            if (frame > 180 || log.Now > wallLimitMs) { Report("engine-error", false, "timeout"); Stop(); return; }
            if (!ready)
            {
                var plugin = Melon<CrewMod>.Instance;
                if (plugin == null || !plugin.Registered || Live.Get(plugin, "running") is not true) return;
                // A logged-in world or even an incipient player session invalidates this fixture.
                if (Live.Get(plugin, "session") is not GameSession game || game.Host != null || game.Runner != null)
                { Report("engine-error", false, "unexpected-session"); Stop(); return; }
                people = new PeopleEngine();
                rigging = new RiggingEngine();
                winch = new WinchEngine();
                keyboard = new KeyboardEngine();
                views = new ViewEngine();
#if HILLCREW_CABIN_LAB
                if (Environment.GetEnvironmentVariable("HILLCREW_LAB_PEER")!="0" ||
                    Environment.GetEnvironmentVariable("HILLCREW_LAB_PLAY")!="0")
                { Report("engine-error",false,"unexpected-cabin-mode"); Stop(); return; }
                cabin=new CabinEngine();
#endif
                Report("engine-ready", true, "unity-update");
                ready = true;
            }
            Tick(ref rigging);
            Tick(ref winch);
            Tick(ref people);
            Tick(ref keyboard);
            Tick(ref views);
            frame++;
#if HILLCREW_CABIN_LAB
            Tick(ref cabin);
            if (cabin!=null) return;
#endif
            if (people == null && rigging == null && winch == null && keyboard == null && views == null)
            {
                Report("engine-complete", !failed, Completed);
                Stop();
            }
        }
        catch (Exception)
        {
            log?.Report("engine-error", false, "fixture-fault");
            Stop();
        }
    }

    private void Stop()
    {
#if HILLCREW_CABIN_LAB
        try { cabin?.Dispose(); }
        catch (Exception) { log?.Report("engine-error",false,"cabin-dispose"); }
        cabin=null;
#endif
        try { people?.Dispose(); }
        catch (Exception) { log?.Report("engine-error", false, "people-dispose"); }
        try { rigging?.Dispose(); }
        catch (Exception) { log?.Report("engine-error", false, "rig-dispose"); }
        try { winch?.Dispose(); }
        catch (Exception) { log?.Report("engine-error", false, "winch-dispose"); }
        try { keyboard?.Dispose(); }
        catch (Exception) { log?.Report("engine-error", false, "keyboard-dispose"); }
        try { views?.Dispose(); }
        catch (Exception) { log?.Report("engine-error", false, "view-dispose"); }
        people = rigging = winch = keyboard = views = null;
        log?.Dispose();
        log = null;
    }

    public override void OnApplicationQuit() => Stop();
    public override void OnDeinitializeMelon() => Stop();
}
