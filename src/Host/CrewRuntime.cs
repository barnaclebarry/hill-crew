#if HILLCREW_MELON
using System;
using System.Reflection;
using HarmonyLib;
using HillCrew.Net;

namespace HillCrew.Host;

public sealed partial class CrewMod
{
    private static CrewMod installed;
    private GameSession session;
    private HillNetTransport bridge;
    private UnityOverlay overlay;
    private InputCapture capture;
    private Type hill;
    private bool patched, observed, attemptedPatch;
    private bool switchPending;
    private int candidate;
    private long sampleDeadline;
    private long retryAfter;
    private int gameThread;
    private CrewSettings settings;

    partial void Initialize()
    {
        gameThread = Environment.CurrentManagedThreadId;
        var env = Live.TypeOf("MelonLoader.Utils.MelonEnvironment") ?? Live.TypeOf("MelonLoader.MelonEnvironment");
        settings = CrewSettings.Read(Live.Get(env, "UserDataDirectory") as string);
        if (!settings.Enabled) { LoggerInstance.Msg("Disabled in UserData/HillCrew.json."); return; }
        var keys = new UnityKeys();
        session = new GameSession(settings, new GameWorld(), keys.Active, keys.Pressed, s => LoggerInstance.Msg(s));
        session.InputMap = () => keys.ModeName;
        if (settings.Multiplayer)
        {
            // Ask MelonLoader's normal assembly resolver if the optional user library is lazy-loaded.
            try { Assembly.Load(new AssemblyName("JoofOTHFramework")); }
            catch (Exception e) when (e is System.IO.FileNotFoundException or System.IO.FileLoadException or BadImageFormatException) { }
            hill = Live.TypeOf("JoofOTHFramework.HillNet") ?? Live.TypeOf("JoofOTHFramework.Networking.HillNet");
            bridge = HillNetTransport.TryCreate(() => session?.Runner, s => LoggerInstance.Warning(s));
            session.Network = bridge;
            if (bridge != null) LoggerInstance.Msg("Optional HillNet channels registered.");
        }
        StartCamera();
        overlay = new UnityOverlay();
        if (!overlay.Available) LoggerInstance.Warning("HUD unavailable. See the included key guide.");
        session.InputDescription = "Checking game input";
    }

    private void InstallInput()
    {
        attemptedPatch = true;
        var player = Live.TypeOf("Il2Cpp.FusionPlayer");
        var input = Live.TypeOf("Il2Cpp.NetworkInputData");
        var vehicle = Live.TypeOf("Il2Cpp.VehicleInput");
        var runner = Live.TypeOf("Il2CppFusion.NetworkRunner");
        var packet = Live.TypeOf("Il2CppFusion.NetworkInput");
        // One active sampler, shared by keyboard/controller and wheel. GetFrameInput
        // is a consumption point, so it is only a last resort for a solo runner.
        while (candidate < 4)
        {
            try
            {
                capture = candidate++ switch
                {
                    0 => InputCapture.Outgoing(vehicle, input, runner, packet),
                    1 => InputCapture.ByReference(vehicle, input, "InjectCameraInfo"),
                    2 => InputCapture.ByReference(vehicle, input, "UpdateHandbrakeInput"),
                    _ => session.Solo ? InputCapture.Resolve(player, input) : null
                };
                if (capture == null) continue;
                var handler = typeof(CrewMod).GetMethod("Post" + capture.Path, BindingFlags.NonPublic | BindingFlags.Static);
                if (handler?.IsGenericMethodDefinition == true) handler = handler.MakeGenericMethod(capture.PacketType ?? input);
                if (handler == null) throw new MissingMethodException("Input callback");
                HarmonyInstance.Patch(capture.Target, postfix: new HarmonyMethod(handler));
                installed = this;
                patched = true;
                sampleDeadline = Now + 5000;
                session.InputDescription = "Awaiting local sample";
                LoggerInstance.Msg($"Attached a single local input callback to {capture.Target} ({capture.Path}).");
                return;
            }
            catch (Exception e)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Warning("Input callback unavailable: " + e.GetBaseException().Message);
            }
        }
        session.InputDescription = "Stock input only";
        LoggerInstance.Warning("No verified local sample path. Delegated winch input disabled.");
    }

    private bool Filter(object player, object sample)
    {
        if (!running || Environment.CurrentManagedThreadId != gameThread || session == null ||
            !session.Filter(player, sample, Now)) return false;
        if (!observed)
        {
            observed = session.MotorBound = true;
            session.InputDescription = capture.Target.Name == "Fusion_INetworkRunnerCallbacks_OnInput" ?
                "Fusion outgoing" : capture.Target.Name;
            LoggerInstance.Msg("First non-resimulated local input sample observed.");
        }
        return true;
    }

    private static void FailedCapture(Exception error)
    {
        var mod = installed;
        if (mod == null) return;
        installed = null;
        mod.switchPending = true;
        mod.session.MotorBound = false;
        mod.session.InputDescription = "Stock input only";
        mod.LoggerInstance.Warning("Stopped filtering input: " + error.GetBaseException().Message);
    }

    private static void PostOutgoing<T>(object __instance, T __1) where T : struct
    {
        var mod = installed;
        if (mod == null || Environment.CurrentManagedThreadId != mod.gameThread) return;
        try
        {
            if (Live.Get(Live.Get(__instance, "Object"), "HasInputAuthority") is true)
                mod.capture.ApplyOutgoing(__instance, __1, mod.Filter);
        }
        catch (Exception e) { FailedCapture(e); }
    }

    private static void Copy<T>(object player, ref T value) where T : struct
    {
        var mod = installed;
        if (mod == null) return;
        try
        {
            object copy = value;
            if (mod.Filter(player, copy)) value = (T)copy;
        }
        catch (Exception e) { FailedCapture(e); }
    }

    private static void PostReturn<T>(object __instance, ref T __result) where T : struct =>
        Copy(__instance, ref __result);
    private static void PostOutput<T>(object __instance, ref T __0) where T : struct =>
        Copy(__instance, ref __0);
    private static void PostConditionalOutput<T>(object __instance, ref T __0, bool __result) where T : struct
    {
        if (__result) Copy(__instance, ref __0);
    }
    private static void PostConditionalStored(object __instance, bool __result)
    {
        if (__result) PostStored(__instance);
    }
    private static void PostStored(object __instance)
    {
        var mod = installed;
        if (mod == null || Environment.CurrentManagedThreadId != mod.gameThread) return;
        try { mod.capture.ApplyStored(__instance, mod.Filter); }
        catch (Exception e) { FailedCapture(e); }
    }

    partial void UpdateSession(long now)
    {
        if (session == null) return;
        if (bridge != null)
        {
            try { Live.Invoke(hill, "Tick", out _); }
            catch (Exception e)
            {
                LoggerInstance.Warning("HillNet unavailable: " + e.GetBaseException().Message);
                session.End();
                session.Network = null;
                bridge.Dispose();
                bridge = null;
            }
        }
        if (now < retryAfter) return;
        var previous = session.Host;
        try { session.Tick(now); }
        catch (Exception error) when (error is TargetInvocationException or ObjectDisposedException)
        {
            // A wrapper can become invalid in the gap between a validity check and the read.
            // Retire every grant and owned control before trying to find the next world.
            retryAfter = now + 1000;
            session.Interrupted(error.GetBaseException().GetType().Name);
            capture?.Reset();
            observed = session.MotorBound = false;
            sampleDeadline = retryAfter + 5000;
            return;
        }
        if (!ReferenceEquals(previous, session.Host))
        {
            capture?.Reset();
            observed = session.MotorBound = false;
            sampleDeadline = now + 5000;
            if (session.Host != null && patched && candidate == 4 && !session.Solo)
            {
                candidate = 0;
                switchPending = true;
            }
            if (session.Host != null && !attemptedPatch) InstallInput();
            if (patched) session.InputDescription = "Awaiting local sample";
        }
        if (session.Host == null || session.Paused) sampleDeadline = now + 5000;
        if (session.Host != null && (switchPending || (patched && !observed && now >= sampleDeadline)))
        {
            installed = null;
            if (patched) HarmonyInstance.UnpatchSelf();
            observed = switchPending = patched = false;
            session.LoseMotorBinding();
            LoggerInstance.Warning("Local input not confirmed. Trying the next compatible callback.");
            InstallInput();
        }
    }

    partial void Display()
    {
        if (overlay == null || session == null) return;
        try { overlay.Draw(session.Lines(),session); }
        catch (Exception e)
        {
            overlay?.Dispose();
            overlay = null;
            LoggerInstance.Warning("HUD disabled: " + e.GetBaseException().Message);
        }
    }

    partial void Release()
    {
        if (installed == this) installed = null;
        try { session?.Dispose(); }
        finally
        {
            bridge?.Dispose();
            bridge = null;
            session = null;
            overlay?.Dispose();
            overlay = null;
            StopCamera();
            if (patched) HarmonyInstance.UnpatchSelf();
            patched = false;
        }
    }
}
#endif
