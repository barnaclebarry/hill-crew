#if HILLCREW_MELON
using System;
using System.Diagnostics;
using System.Reflection;
using MelonLoader;

[assembly: MelonInfo(typeof(HillCrew.Host.CrewMod), "Hill Crew", HillCrew.Host.CrewMod.ReleaseVersion, "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace HillCrew.Host;

/// <summary>Only loader entry point. The game and any co-op framework are optional runtime projections.</summary>
public sealed partial class CrewMod : MelonMod
{
    internal const string ReleaseVersion = "0.6.0";
    private static readonly string[] Projections =
    {
        "Assembly-CSharp", "Fusion.Runtime", "Il2CppFusion.Runtime", "UnityEngine.CoreModule",
        "UnityEngine.PhysicsModule", "UnityEngine.IMGUIModule", "Unity.InputSystem", "Il2CppUnity.InputSystem"
    };
    private readonly Stopwatch clock = new();
    internal Func<long> TimeSource { get; set; }
    private long Now => TimeSource?.Invoke() ?? clock.ElapsedMilliseconds;
    private bool running;

    public override void OnInitializeMelon()
    {
        if (running) return;
        if (CrewHost.Discover().Count != CrewHost.ModuleCount)
        {
            LoggerInstance.Error("Incomplete Hill Crew build. Controls disabled.");
            return;
        }
        foreach (string name in Projections)
        {
            try { Assembly.Load(new AssemblyName(name)); }
            catch (Exception e) when (e is System.IO.FileNotFoundException or System.IO.FileLoadException or BadImageFormatException) { }
        }
        clock.Start();
        running = true;
        LoggerInstance.Msg($"Hill Crew {ReleaseVersion} | {CrewHost.ModuleCount} modules loaded | waiting for a local vehicle.");
        try { Initialize(); }
        catch (Exception e) { Failed(e); }
    }

    private void Failed(Exception e)
    {
        LoggerInstance.Error($"Hill Crew disabled after {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}");
        Shutdown();
    }

    public override void OnUpdate()
    {
        if (!running) return;
        try { UpdateSession(Now); }
        catch (Exception e) { Failed(e); }
    }

    public override void OnFixedUpdate()
    {
        if (!running) return;
        try { session?.Simulate(); }
        catch (Exception e) { Failed(e); }
    }

    public override void OnGUI()
    {
        if (!running) return;
        try { Display(); }
        catch (Exception e) { Failed(e); }
    }

    private void Shutdown()
    {
        if (!running) return;
        running = false;
        try { Release(); }
        catch (Exception e) { LoggerInstance.Warning("Shutdown: " + e.GetBaseException().Message); }
        finally { clock.Stop(); }
    }

    public override void OnApplicationQuit() => Shutdown();
    public override void OnDeinitializeMelon() => Shutdown();

    partial void Initialize();
    partial void UpdateSession(long now);
    partial void Display();
    partial void Release();
}
#endif
