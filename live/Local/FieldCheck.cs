using System;
using System.IO;
using HillCrew.Lab;
using HillCrew.Host;
using Il2Cpp;
using UnityEngine.EventSystems;

namespace HillCrew.Local;

// Supervised checks only. Exercise a fixed set of controls on this copy's Unity
// keyboard. Never send a Windows keystroke or accept arbitrary keys from a file.
internal sealed class FieldCheck : IDisposable
{
    private readonly string command;
    private readonly bool exercise, rescue, controls;
    private readonly Action<string> log;
    private long next, until;
    private UnityKey modifier, key;
    private string action;
    private bool held, releasing;

    private readonly GroundTrial ground;

    public FieldCheck(string file, Action<string> log, bool exercise, bool rescue, GroundTrial ground, bool controls = false)
    {
        this.controls = controls;
        this.exercise = exercise;
        this.rescue = rescue;
        this.ground = ground;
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
            if (ground?.Active == true)
            {
                if (!allowed) throw new InvalidOperationException();
                if (ground.Tick()) log("check probe-ground released");
                return;
            }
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
                    if (modifier != null && !modifier.Down) { Finish("modifier not ready"); return; }
                    key.Press();
                    held = true;
                    until = now + (action switch
                    {
                        "drive" => 1550, "reverse" => 2000, "reel" => 1350, "payout" or "pay" => 850,
                        "jump" => 1350, "sprint" => 465, "stride" => 395,
                        _ when action.StartsWith("walk-") => 700,
                        _ when action.StartsWith("step-") => 190,
                        _ => 140
                    });
                }
                else if (held && now >= until)
                {
                    if (modifier == null || !key.Down) Finish(key.Down ? "released" : "missed");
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
            if (ground != null && request == "probe-ground")
            {
                action = request;
                ground.Begin();
                return;
            }
            if (request == "choose-anchor" && rescue && StockExercise.Top<StateSelectTool>() != null)
            {
                var obj = OverlandNetworkRunner.Instance?.LocalPlayerNetworkObject;
                var player = obj == null || !obj.IsValid || !obj.HasInputAuthority ? null :
                    Live.Component(obj, typeof(FusionPlayer)) as FusionPlayer;
                var button = player == null ? null : StockExercise.ToolButton(player, obj.InputAuthority.RawEncoded);
                if (button == null) { log("check rejected: stock item unavailable"); return; }
                button.OnSubmit(new BaseEventData(EventSystem.current));
                log("check choose-anchor released");
                return;
            }
            string field = request switch
            {
                "drive" or "walk-forward" or "step-forward" => "wKey",
                "reverse" when rescue && StockExercise.Top<StateGame>() != null =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_Driving_Brake),
                "walk-back" or "step-back" => "sKey",
                "walk-left" or "step-left" => "aKey",
                "walk-right" or "step-right" => "dKey",
                "use" when controls => "eKey",
                "menu" when controls => "qKey",
                "tools" when controls => "dKey",
                "view" when controls => "bKey",
                "sprint" or "stride" when controls => "wKey",
                "jump" when controls => "spaceKey",
                "next" when controls => "tabKey",
                "drop" when controls => "xKey",
                "pay" when controls => "tKey",
                "reel" when controls => "rKey",
                "exit" => "eKey",
                "return" => "homeKey",
                "board" => "jKey",
                "pickup" => "gKey",
                "cancel" => "bKey",
                "clip" => "cKey",
                "plant" => "pKey",
                "confirm-anchor" when rescue && ground == null && StockExercise.Top<StatePortableWinchAnchorPositioning>() != null =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_UI_Submit),
                "cancel-tools" when rescue && (StockExercise.Top<StatePortableWinchAnchorPositioning>() != null ||
                    StockExercise.Top<StateSelectTool>() != null) => StockExercise.Binding(GameInput.PlayerInputActions.m_UI_Cancel),
                "reel" => "leftBracketKey",
                "payout" => "rightBracketKey",
                "stop" => "backslashKey",
                "detach" => "xKey",
                _ => null
            };
            if (field == null) { log("check rejected: game binding unavailable"); return; }
            action = request;
            var keyboard = UnityKey.Keyboard;
            key = new UnityKey(keyboard, field);
            string chord = action switch
            {
                "tools" => "qKey",
                "sprint" => "leftShiftKey",
                // Verify is the foreground switch check. Exercise plain E there with
                // the real focus guard. Cabin and rescue still cover legacy Ctrl+E.
                "exit" when !exercise => null,
                "exit" or "return" or "board" or "pickup" or "cancel" or "clip" or "plant" or "detach" => "leftCtrlKey",
                _ => null
            };
            if (chord != null)
            {
                modifier = new UnityKey(keyboard, chord);
                modifier.Press();
            }
            until = now + 100;
            log("check start " + action);
            if (!exercise) log("focus binding " + action + " " + (chord ?? "plain") + " " + field);
        }
        catch (Exception e)
        {
            ground?.Dispose();
            Finish("cancelled " + e.GetBaseException().GetType().Name);
        }
    }

    private void Finish(string reason)
    {
        try { key?.Release(); }
        finally { modifier?.Release(); }
        key = modifier = null;
        held = releasing = false;
        log("check " + action + " " + reason);
        next = Environment.TickCount64 + 400;
    }

    public void Dispose() { if (key != null) Finish("closed"); }
}
