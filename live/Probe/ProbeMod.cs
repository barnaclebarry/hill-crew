using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HillCrew.Host;
using MelonLoader;

[assembly: MelonInfo(typeof(HillCrew.Lab.ProbeMod), "Hill Crew Live Probe", "1.0.0", "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]
[assembly: InternalsVisibleTo("HillCrew.LiveProbe.Tests")]

namespace HillCrew.Lab;

public sealed class ProbeMod : MelonMod
{
    private Milestones log;
    private Observer observer;
    private bool frameSeen;
    private object registeredPlugin;
    private bool versionMatches;

    public override void OnInitializeMelon()
    {
        if (log != null) return;
        try
        {
            frameSeen = false;
            string id = Environment.GetEnvironmentVariable("HILLCREW_LAB_RUN");
            string directory = Environment.GetEnvironmentVariable("HILLCREW_LAB_DIR");
            log = Milestones.ForLaunch(id, directory,
                id == null && directory == null ? Environment.GetEnvironmentVariable("LOCALAPPDATA") : null);
            log?.Report("probe-loaded", true, "melon-init");
        }
        catch (Exception) { Stop(); }
    }

    public override void OnUpdate()
    {
        if (log == null) return;
        try
        {
            if (!log.Active) { Stop(); return; }
            if (!frameSeen)
            {
                if (!Registered || !ReferenceEquals(Melon<ProbeMod>.Instance, this)) return;
                // MelonLoader dispatches OnUpdate from its Unity update component.
                log.Report("unity-frame", true, "melon-onupdate");
                frameSeen = true;
            }
            Observe();
        }
        catch (Exception)
        {
            log.Report("probe-error", false, "update");
            Stop();
        }
    }

    // Keep production resolution out of bootstrap, especially when disarmed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Observe()
    {
        observer ??= new Observer(log.Report, PluginReader.ExpectedVersion);
        var mod = Melon<CrewMod>.Instance;
        if (mod == null || !mod.Registered || !PluginReader.Running(mod))
        {
            registeredPlugin = null;
            observer.Reset();
            return;
        }
        // Resolve the instance each tick. Its assembly identity is immutable.
        if (!ReferenceEquals(mod, registeredPlugin))
        {
            versionMatches = observer.Matches(mod.GetType().Assembly.GetName().Version, mod.Info?.Version);
            registeredPlugin = mod;
        }
        if (!versionMatches) return;
        var session = PluginReader.Session(mod);
        var host = session?.Host;
        observer.Update(session, host?.Complete == true ? host.Bus : null,
            session?.Samples ?? 0, session?.MotorBound == true, log.Now);
    }

    private void Stop()
    {
        try { observer?.Dispose(); }
        catch (Exception) { log?.Report("probe-error", false, "shutdown"); }
        observer = null;
        registeredPlugin = null;
        log?.Dispose();
        log = null;
    }

    public override void OnApplicationQuit() => Stop();
    public override void OnDeinitializeMelon() => Stop();
}

internal static class PluginReader
{
    internal static readonly Version ExpectedVersion = Version.Parse(typeof(ProbeMod).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(p => p.Key == "ExpectedHillCrewVersion").Value);
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    private static readonly FieldInfo running = typeof(CrewMod).GetField("running", Private);
    private static readonly FieldInfo session = typeof(CrewMod).GetField("session", Private);
    internal static bool Running(CrewMod mod) => running.GetValue(mod) is true;
    internal static GameSession Session(CrewMod mod) => (GameSession)session.GetValue(mod);
}
