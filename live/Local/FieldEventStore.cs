using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2CppGameAnalyticsSDK.Wrapper;

namespace HillCrew.Local;

// Only used inside a supervised copy. The Windows Unity SDK normally puts
// all instances of the same application in a single writable directory.
// Leave the game's consent check, SDK startup and remote settings alone.
internal static class FieldEventStore
{
    private static string location;
    private static Action<string> log;

    internal static void Install(HarmonyLib.Harmony harmony, string root, string role, Action<string> note)
    {
        if (role is not ("Host" or "Guest" or "Third" or "Fourth") || location!=null)
            throw new InvalidOperationException("Unexpected field copy.");
        var member=typeof(GA_Wrapper).GetMethod(nameof(GA_Wrapper.configureLegacyWritablePath),
            BindingFlags.Static|BindingFlags.Public|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);
        if (member==null || member.ReturnType!=typeof(void))
            throw new MissingMethodException("Missing SDK directory configuration.");
        location=Path.Combine(root,"Events-"+role);
        if ((Directory.CreateDirectory(location).Attributes&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Unexpected event directory.");
        log=note;
        harmony.Patch(member,prefix:new HarmonyMethod(typeof(FieldEventStore),nameof(Configure)));
        log("Installed the supervised events directory guard.");
    }

    private static bool Configure()
    {
        GA_Wrapper.gameAnalytics_configureWritablePath(location);
        GA_Wrapper.SetEnabledEventSubmission(false);
        log("Configured a separate events directory with submissions disabled.");
        return false;
    }
}
