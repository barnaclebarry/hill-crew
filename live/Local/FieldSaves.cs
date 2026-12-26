using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppFunCore.Platform;

namespace HillCrew.Local;

// Both windows open an existing disposable slot, read-only. Only the in-memory
// selection changes. Normal Steam initialization and the selected save on disk stay intact.
internal static class FieldSaves
{
    public const string Slot = "Player5";
    public static int Skipped { get; private set; }
    public static bool Selected => OverlandSaver.CurrentProfileSave?.Header?.Name == Slot &&
                                   OverlandSaver.ProfileMetadata?.LastSelectedProfile == Slot;
    private static bool ReadOnlyGame() { Skipped++; return false; }

    private static void ChooseInMemory()
    {
        var metadata = OverlandSaver.ProfileMetadata;
        if (metadata != null) metadata.LastSelectedProfile = Slot;
    }

    public static void Install(HarmonyLib.Harmony harmony)
    {
        var suppress = new HarmonyMethod(typeof(FieldSaves), nameof(ReadOnlyGame));
        void Block(Type type, params string[] names)
        {
            foreach (var name in names)
            {
                bool found = false;
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != name || method.ReturnType != typeof(void)) continue;
                    harmony.Patch(method, prefix: suppress);
                    found = true;
                }
                if (!found) throw new MissingMethodException(type.Name, name);
            }
        }
        Block(typeof(OverlandSaver), "SaveGame", "SaveSettings", "SaveJson", "SaveProfileMetadata",
            "DeleteSaveGame", "DeleteSaveGames", "DeleteProfile", "DeleteProfileMetadata",
            "DeleteSaveGamesAndSettings", "DeleteSettings", "DeleteFogOfWarTextures", "DeleteAnimalTexture");
        Block(typeof(FogOfWarManager), "SaveFogOfWarTexture");
        Block(typeof(SaveManager), "SaveTextFile", "Save", "Remove");
        harmony.Patch(AccessTools.Method(typeof(OverlandSaver), "LoadProfileMetadata"),
            postfix: new HarmonyMethod(typeof(FieldSaves), nameof(ChooseInMemory)));
        harmony.Patch(AccessTools.Method(typeof(OverlandSaver), "LoadLastPlayedProfile"),
            prefix: new HarmonyMethod(typeof(FieldSaves), nameof(ChooseInMemory)));
        ChooseInMemory();
    }
}
