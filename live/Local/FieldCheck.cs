using System;
using System.IO;
using HillCrew.Lab;

namespace HillCrew.Local;

// Supervised checks only. Exercise a fixed set of controls on this copy's Unity
// keyboard. Never send a Windows keystroke or accept arbitrary keys from a file.
internal sealed class FieldCheck : IDisposable
{
    private readonly string command;
    private readonly bool exercise;
    private readonly Action<string> log;
    private long next, until;
    private UnityKey ctrl, key;
    private string action;
    private bool held, releasing;

    public FieldCheck(string file, Action<string> log, bool exercise)
    {
        this.exercise = exercise;
        this.log = log;
        command = file;
    }

    // Only installed for the explicit automated run. The real Unity keyboard,
    // gameplay map checks, hotkey router and game controls still receive each event.
    // This has no effect on OS focus, Steam or another process.
    internal static void UseLocalKeyboard(HarmonyLib.Harmony harmony)
    {
        var keys = typeof(HillCrew.Host.GameSession).Assembly.GetType("HillCrew.Host.UnityKeys", true);
        var target = HarmonyLib.AccessTools.Method(keys, "Active");
        harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(typeof(FieldCheck), nameof(LocalKeyboard)));
    }

    private static bool LocalKeyboard(object __instance, bool usingOrbit, ref bool __result)
    {
        __result = HillCrew.Host.Live.Call(__instance, "ReadControls", usingOrbit) is true;
        return false;
    }

    public void Tick(bool allowed)
    {
        var now = Environment.TickCount64;
        try
        {
            if (key != null)
            {
                if (!allowed) { Finish("focus or gameplay changed"); return; }
                if (releasing)
                {
                    // QueueValueChange copies a whole device state. Releasing two keys
                    // in one frame can put one of them back down on the next update.
                    if (now >= until) Finish(key.Up ? "released" : "release missed");
                    return;
                }
                if (!held && now >= until)
                {
                    if (ctrl != null && !ctrl.Down) { Finish("modifier not ready"); return; }
                    key.Press();
                    held = true;
                    until = now + (action switch
                    {
                        "drive" => 1550, "reel" => 1350, "payout" => 850,
                        _ when action.StartsWith("walk-") => 700,
                        _ when action.StartsWith("step-") => 190,
                        _ => 140
                    });
                }
                else if (held && now >= until)
                {
                    if (ctrl == null || !key.Down) Finish(key.Down ? "released" : "missed");
                    else { key.Release(); releasing = true; until = now + 80; }
                }
                return;
            }
            if (now < next) return;
            next = now + 150;
            if (!File.Exists(command)) return;
            var stamp = File.GetLastWriteTimeUtc(command);
            var request = File.ReadAllText(command).Trim();
            File.Delete(command);
            var age = DateTime.UtcNow - stamp;
            if (!allowed || age.TotalSeconds < 0 || age.TotalSeconds > 3) { log("check rejected: focus, age or gameplay"); return; }
            if (!exercise && request is not ("exit" or "return")) { log("check rejected: focus test"); return; }
            string field = request switch
            {
                "drive" or "walk-forward" or "step-forward" => "wKey",
                "walk-back" or "step-back" => "sKey",
                "walk-left" or "step-left" => "aKey",
                "walk-right" or "step-right" => "dKey",
                "exit" => "eKey",
                "return" => "homeKey",
                "board" => "jKey",
                "pickup" => "gKey",
                "cancel" => "bKey",
                "clip" => "cKey",
                "plant" => "pKey",
                "reel" => "leftBracketKey",
                "payout" => "rightBracketKey",
                "stop" => "backslashKey",
                "detach" => "xKey",
                _ => null
            };
            if (field == null) return;
            action = request;
            var keyboard = UnityKey.Keyboard;
            key = new UnityKey(keyboard, field);
            if (action is "exit" or "return" or "board" or "pickup" or "cancel" or "clip" or "plant" or "detach")
            {
                ctrl = new UnityKey(keyboard, "leftCtrlKey");
                ctrl.Press();
            }
            until = now + 100;
            log("check start " + action);
        }
        catch (Exception e) { Finish("cancelled " + e.GetBaseException().GetType().Name); }
    }

    private void Finish(string reason)
    {
        try { key?.Release(); }
        finally { ctrl?.Release(); }
        key = ctrl = null;
        held = releasing = false;
        log("check " + action + " " + reason);
        next = Environment.TickCount64 + 400;
    }

    public void Dispose() { if (key != null) Finish("closed"); }
}
