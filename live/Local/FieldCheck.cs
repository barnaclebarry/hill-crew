using System;
using System.IO;
using HillCrew.Lab;
using HillCrew.Host;
using Il2Cpp;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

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
    private RoofChord diagonal;
    private readonly bool motorRange;
    private object drumKeyboard;
    private UnityKey drumIn, drumOut;
    private string action;
    private bool held, releasing;
    internal bool MotorEdgeQueued { get; private set; }

    private readonly GroundTrial ground;
    private RearAim rear;
    private bool rearRequired, confirmingRear;

    public FieldCheck(string file, Action<string> log, bool exercise, bool rescue, GroundTrial ground, bool controls = false)
    {
        this.controls = controls;
        this.exercise = exercise;
        this.rescue = rescue;
        this.ground = ground;
        this.log = log;
        command = file;
        if (controls) RadioTrial.Arm(file);
        BankStopTrial.Configure(file,controls);
        ImpactApproach.Configure(file,controls);
        SprayTrial.Configure(file,controls);
        motorRange = controls && File.Exists(Path.Combine(Path.GetDirectoryName(file), "motor-range"));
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
        MotorEdgeQueued = false;
        var now = Environment.TickCount64;
        try
        {
            if (SprayLane.Current is { Busy:true } lane)
            {
                if (lane.Tick(now,allowed,log)) next=now+400;
                return;
            }
            if (RadioTrial.Current is { Busy: true } trial)
            {
                if (trial.Step(allowed, log)) next = now + 400;
                return;
            }
            if (rear != null && (!allowed || !rear.Open))
            {
                rear.Dispose();
                rear = null;
                if (!held && key != null && confirmingRear) { Finish("cancelled preview"); return; }
            }
            if (action is "aim-rear" or "aim-own")
            {
                if (rear == null) Finish("cancelled preview");
                else if (rear.Valid) Finish("released");
                else if (now >= until) Finish("cancelled " + rear.Status);
                else return;
                return;
            }
            if (ground?.Active == true)
            {
                if (!allowed) throw new InvalidOperationException();
                if (ground.Tick()) log("check probe-ground released");
                return;
            }
            if (key != null)
            {
                if (!allowed) { Finish("focus or gameplay changed"); return; }
                if (FleetHangTrial.Enabled && action=="grip" && !FleetHangTrial.Permit(command))
                { Finish("cancelled fleet grip"); return; }
                if (held && !releasing && action=="grip" && FleetHangTrial.Release) until=now;
                if (releasing)
                {
                    // QueueValueChange copies a whole device state. Releasing two keys
                    // in one frame can put one of them back down on the next update.
                    if (now >= until) Finish(key.Up && (diagonal==null || modifier.Up) ? "released" : "release missed");
                    return;
                }
                bool motorKey = motorRange && (key == drumIn || key == drumOut);
                bool bank=(BankStopTrial.Selected || BankLoadTrial.Enabled) && action=="reverse";
                bool approach=ImpactApproach.Selected && action is "drive" or "reverse";
                bool spray=SprayTrial.Selected && action is "drive" or "reverse";
                bool creep=action=="hang-creep";
                bool BankAllowed(bool press) => BankLoadTrial.Enabled
                    ? BankLoadTrial.Allowed(now,press) : BankStopTrial.Allowed(now,press);
                if (bank && held && !BankAllowed(false)) until=now;
                if (approach && held && !ImpactApproach.Allowed(now,false,action=="reverse")) until=now;
                if (spray && held && !SprayTrial.Allowed(now,false)) until=now;
                if (creep && held && !FleetCreep.Allowed(command,now,false)) until=now;
                // The roof guide certifies the current stance. Waiting 100 ms after
                // W can spend another 22 cm of that stance before Space. Press on
                // the first observed W-down, retaining the original failure deadline.
                if (!held && (now >= until ||
                    action == "vault" && RoofTrial.ModeName == "Roof" && modifier?.Down == true))
                {
                    if (confirmingRear && rear?.Valid != true)
                    { Finish("cancelled changed anchor"); return; }
                    if (action == "repair-use" && !RepairSetup.PermitE(true))
                    { Finish("cancelled changed repair"); return; }
                    if (action=="grip-space" && !GripLoadSurvey.Permit(command)) { Finish("cancelled grip stance"); return; }
                    if ((action=="grip-nudge" || action=="grip" && GripHangSurvey.Enabled) &&
                        !GripHangSurvey.Permit(command,action=="grip-nudge")) { Finish("changed high grip"); return; }
                    if (action=="roof-align" && !RoofTrial.CanAlign) { Finish("changed stance"); return; }
                    if (modifier != null && !modifier.Down) { Finish("modifier not ready"); return; }
                    if (action=="bank-park" && !BankStopTrial.Parking(now,true)) { Finish("cancelled bank park");return; }
                    if (action=="spray-park" && !SprayTrial.Parking(now,true)) { Finish("cancelled spray park");return; }
                    if (bank && !BankAllowed(true)) { Finish("bank stop blocked"); return; }
                    if (approach && !ImpactApproach.Allowed(now,true,action=="reverse")) { Finish("brake route blocked"); return; }
                    if (spray && (action!="drive" || !SprayTrial.Allowed(now,true))) { Finish("spray route blocked"); return; }
                    if (creep && !FleetCreep.Allowed(command,now,true)) { Finish("cancelled fleet creep"); return; }
                    key.Press();
                    MotorEdgeQueued = motorKey;
                    held = true;
                    until = now + (action switch
                    {
                        "drive" when approach => ImpactPulse.DriveLimitMs,
                        "drive" when spray => 1800,
                        "hang-creep" => 1450,
                        "drive" => 1550, "reverse" => 2000, "reel" => 1350, "payout" or "pay" => 850,
                        "jump" => 1350, "sprint" => 465, "stride" => 395,
                        "vault" => 360, "roof-align" => 45, "grip-space" => 25,
                        "grip" when FleetHangTrial.Walker => FleetHangTrial.HoldMs,
                        "grip-nudge" => 28, "grip" when GripHangSurvey.Enabled => 2650,
                        "brake" => 800,
                        "grip" when controls && GripTrial.Parked &&
                            File.Exists(Path.Combine(Path.GetDirectoryName(command), "grip-move")) => 2900,
                        "grip" => 1100,
                        "push" => 700,
                        "focus-wheel" => 480,
                        _ when action.StartsWith("walk-") => 700,
                        _ when action.StartsWith("step-") => 190,
                        _ => 140
                    });
                }
                else if (held && now >= until)
                {
                    MotorEdgeQueued = motorKey;
                    if (diagonal!=null)
                    {
                        if (!key.Down || !modifier.Down) { Finish("missed"); return; }
                        diagonal.Release();
                        releasing=true;
                        until=now+80;
                    }
                    else if (!key.Down) Finish("missed");
                    else if (modifier == null && !motorKey && !bank && !approach && !spray && !creep && action is not ("grip-space" or "grip-nudge" or "spray-park" or "bank-park") &&
                        !(action=="grip" && GripHangSurvey.Enabled)) Finish("released");
                    else { key.Release(); releasing = true; until = now + 80; }
                }
                return;
            }
            if (now < next) return;
            next = now + (ImpactApproach.AwaitingBrake(now) ? 20 : 150);
            if (!File.Exists(command)) return;
            DateTime stamp;
            string request;
            try
            {
                stamp = File.GetLastWriteTimeUtc(command);
                request = File.ReadAllText(command).Trim();
                if (FleetHangTrial.Loaded && request is "grip-nudge" or "grip")
                {
                    var gate=GripPulse.Read((DateTime.UtcNow-stamp).TotalMilliseconds,
                        controls && exercise && allowed && FleetHangTrial.Permit(command),
                        GripHangSurvey.Permit(command,request=="grip-nudge"));
                    if (gate==GripPulse.Decision.Wait) { next=now+15; return; }
                    if (gate==GripPulse.Decision.Reject)
                    {
                        File.Delete(command);
                        log("check rejected: expired loaded grip");
                        return;
                    }
                }
                File.Delete(command);
            }
            catch (IOException)
            {
                // A transient sharing violation on the just-renamed file must
                // never generate a blank key edge. Retry on the next update,
                // before pressing anything, with the original age guard.
                return;
            }
            var age = DateTime.UtcNow - stamp;
            if (!allowed || age.TotalSeconds < 0 || age.TotalSeconds > 3) { log("check rejected: focus, age or gameplay"); return; }
            if (!exercise && request is not ("exit" or "focus-wheel" or "return")) { log("check rejected: focus test"); return; }
            if (request=="spray-align")
            {
                if (controls && exercise && SprayLane.Current?.Begin(now)==true) log("check start spray-align");
                else log("check rejected: spray lane unavailable");
                return;
            }
            if (request == "wheel-screens")
            {
                if (controls && exercise && RadioTrial.Current?.BeginScreen() == true) log("check start " + request);
                else log("check rejected: wheel screens unavailable");
                return;
            }
            if (request is "radio-wheel" or "ignition-wheel")
            {
                if (controls && exercise && RadioTrial.Current?.Begin(request == "ignition-wheel") == true) log("check start " + request);
                else log("check rejected: cabin wheel unavailable");
                return;
            }
            if (request is "aim-rear" or "aim-own" && rescue && ground == null && rear == null &&
                (controls || (request == "aim-rear" &&
                    File.ReadAllText(Path.Combine(Path.GetDirectoryName(command), "mode.txt")).Trim() == "Rescue")))
            {
                action = request;
                rearRequired = true;
                rear = new RearAim(log, request == "aim-own");
                until = now + 2300;
                return;
            }
            if (ground != null && request == "probe-ground")
            {
                action = request;
                ground.Begin();
                return;
            }
            if (request == "choose-repair" && controls && exercise && rescue)
            {
                var button = RepairSetup.Select();
                if (button == null) { log("check rejected: repair item unavailable"); return; }
                button.OnSubmit(new BaseEventData(EventSystem.current));
                log("check choose-repair released");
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
                "hang-creep" when controls && exercise && FleetHangTrial.Driver(command) => "wKey",
                "drive" or "walk-forward" or "step-forward" => "wKey",
                "roof-align" when controls && exercise && RoofTrial.CanAlign => "wKey",
                "roof-vault" when controls && exercise && RoofTrial.CanVault => "spaceKey",
                "reverse" when rescue && StockExercise.Top<StateGame>() != null =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_Driving_Brake),
                "walk-back" or "step-back" => "sKey",
                "walk-left" or "step-left" => "aKey",
                "walk-right" or "step-right" => "dKey",
                "repair-use" when controls && rescue && RepairSetup.PermitE(false) => "eKey",
                "use" when controls && StockExercise.Top<StateCarRepair>() == null => "eKey",
                "menu" when controls => "qKey",
                "focus-wheel" when !exercise => "qKey",
                "winch-menu" when controls => "wKey",
                "tools" when controls => "dKey",
                "view" when controls => "bKey",
                "crouch" when controls => "cKey",
                "map" when controls => "mKey",
                "light" when controls => "lKey",
                "push" when controls => "hKey",
                "brake" when controls => "gKey",
                "bank-park" when controls && exercise && BankStopTrial.Parking(now,false) =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_Driving_ParkingBrake),
                "spray-park" when controls && exercise && SprayTrial.Parking(now,false) =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_Driving_ParkingBrake),
                "unpark" when controls && GameInput.IsReady && StockExercise.Top<StateGame>() != null &&
                    File.Exists(Path.Combine(Path.GetDirectoryName(command),"brake")) &&
                    !GameInput.PlayerInputActions.m_Driving_ParkingBrake.IsPressed() =>
                    StockExercise.Binding(GameInput.PlayerInputActions.m_Driving_ParkingBrake),
                "grip-nudge" when controls && exercise && GripHangSurvey.Permit(command,true) => "wKey",
                "grip" when controls => "zKey",
                "grip-space" when controls && exercise && GripLoadSurvey.Permit(command) => "sKey",
                "bed" when controls => "jKey",
                "sprint" or "stride" when controls => "wKey",
                "jump" or "vault" when controls => "spaceKey",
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
            confirmingRear = rearRequired && (request == "confirm-anchor" ||
                request == "use" && StockExercise.Top<StatePortableWinchAnchorPositioning>() != null);
            var keyboard = UnityKey.Keyboard;
            if (motorRange && request is "pay" or "reel")
            {
                // Bind both buttons during the stationary payout. The route
                // then holds W + Shift with the same private Unity keyboard.
                // Do not change the idle-device guard in the shared key helper.
                if (drumKeyboard == null && request == "pay")
                {
                    drumIn = new UnityKey(keyboard, "rKey");
                    drumOut = new UnityKey(keyboard, "tKey");
                    drumKeyboard = keyboard;
                }
                if (!Live.Same(keyboard, drumKeyboard)) throw new InvalidOperationException();
                key = request == "pay" ? drumOut : drumIn;
            }
            else key = new UnityKey(keyboard, field);
            if (FleetHangTrial.Loaded && action is "grip-nudge" or "grip")
            {
                // Consume the live permit in this update. A separate 100 ms
                // key delay would outlast many legitimate rest intervals.
                if (GripPulse.Read((DateTime.UtcNow-stamp).TotalMilliseconds,
                    allowed && FleetHangTrial.Permit(command),
                    GripHangSurvey.Permit(command,action=="grip-nudge"))!=GripPulse.Decision.Press)
                { Finish("cancelled changed high grip"); return; }
                key.Press();
                held=true;
                until=now+(action=="grip-nudge" ? 28 : FleetHangTrial.HoldMs);
                log("check start "+action);
                return;
            }
            if (action=="roof-vault")
            {
                modifier=new UnityKey(keyboard,"wKey");
                diagonal=new RoofChord(keyboard as Keyboard);
                diagonal.Press();
                held=true;
                until=now+360;
                log("check start "+action);
                return;
            }
            string chord = action switch
            {
                "tools" or "winch-menu" => "qKey",
                "sprint" => "leftShiftKey",
                "vault" => "wKey",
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
            // Stock S is a single key. Require a later update and fresh
            // speed/strip guards, without spending the 100 ms chord delay.
            until = now + (action=="reverse" && modifier==null && ImpactApproach.AwaitingBrake(now) ? 20 : 100);
            log("check start " + action);
            if (!exercise) log("focus binding " + action + " " + (chord ?? "plain") + " " + field);
        }
        catch (Exception e)
        {
            if (SprayLane.Current?.Busy==true) log("check spray-align cancelled");
            SprayLane.Current?.Dispose();
            ground?.Dispose();
            rear?.Dispose();
            rear = null;
            Finish("cancelled " + e.GetBaseException().GetType().Name);
        }
    }

    private void Finish(string reason)
    {
        bool up=action=="drive" && releasing && reason=="released" && ImpactApproach.Selected;
        try { diagonal?.Release(); }
        finally
        {
            diagonal=null;
            try { key?.Release(); }
            finally { modifier?.Release(); }
        }
        key = modifier = null;
        held = releasing = false;
        confirmingRear = false;
        log("check " + action + " " + reason);
        action = null;
        var now=Environment.TickCount64;
        if (up) ImpactApproach.ThrottleUp(now);
        next = now + (up && ImpactApproach.AwaitingBrake(now) ? 20 : 400);
    }

    public void Dispose()
    {
        SprayLane.Current?.Dispose();
        RadioTrial.Disarm();
        rear?.Dispose();
        rear = null;
        if (key != null) Finish("closed");
    }

    // The stock cursor starts at the same side of each player's home truck.
    // Aim its bound Unity pointer at terrain behind the selected truck. Never
    // write the cursor hit, candidate, placement state or OS mouse position.
    private sealed class RearAim : IDisposable
    {
        private readonly StatePortableWinchAnchorPositioning screen = StockExercise.Top<StatePortableWinchAnchorPositioning>();
        private readonly Mouse mouse = Mouse.current;
        private readonly Vector2 start, aim;
        private readonly Vector3 point;
        private readonly uint item;

        internal RearAim(Action<string> note, bool own)
        {
            var input = GameInput.PlayerInputActions.m_UI_Point;
            note($"rear preview present={screen != null} bound action={input?.enabled} pointer={Pointer}");
            if (screen == null || screen.camera == null || screen.playerCarTransform == null ||
                screen.consumableItemId == 0 || screen.consumableItemId != FieldSurvey.AnchorItem() ||
                input == null || !input.enabled || !Pointer) throw new InvalidOperationException();
            item = screen.consumableItemId;
            var bindings = input.controls;
            bool bound = false;
            for (int i = 0; i < bindings.Count; i++) bound |= Live.Same(bindings[i], mouse.position);
            if (!bound) throw new InvalidOperationException();
            start = mouse.position.ReadValue();
            note("rear preview pointer bound");
            var runner = OverlandNetworkRunner.Instance.NetworkRunner;
            VehicleWinchSystem winch = null;
            foreach (var player in UnityEngine.Object.FindObjectsOfType<FusionPlayer>())
            {
                var obj = player?.Object;
                if (player == null || !player.isActiveAndEnabled || obj == null || !obj.IsValid || obj.HasInputAuthority != own ||
                    obj.Runner?.Pointer != runner.Pointer || !obj.InputAuthority.IsRealPlayer ||
                    !runner.IsPlayerValid(obj.InputAuthority)) continue;
                if (winch != null || Live.VehicleWinch(player.vehicleBase) is not VehicleWinchSystem other)
                    throw new InvalidOperationException();
                winch = other;
            }
            if (winch == null || winch.WinchIsAttached || winch.carRigidbody == null ||
                winch.CarWinchPoints == null || winch.CarWinchPoints.Length > 128) throw new InvalidOperationException();
            var body = winch.carRigidbody;
            Transform rear = null;
            foreach (var socket in winch.CarWinchPoints)
            {
                if (socket == null) continue;
                var local = VehicleWinchSystem.ToLocal(body, socket.position);
                if (local.z >= -1 || MathF.Abs(local.x) >= .5f) continue;
                if (rear != null) throw new InvalidOperationException();
                rear = socket;
            }
            if (rear == null) throw new InvalidOperationException();
            var forward = body.transform.forward;
            var right = body.transform.right;
            int side = own ? -1 : Math.Sign(Vector3.Dot(screen.playerCarTransform.position - rear.position, right));
            if (side == 0 || forward.z < .9f) throw new InvalidOperationException();
            note("rear preview socket found");
            foreach (float metres in new[] { 5f, 4.25f, 5.75f })
            {
                var target = rear.position - metres * forward + side * 1.25f * right;
                if (!Physics.Raycast(target + Vector3.up * 4, Vector3.down, out var hit, 10,
                    Layers.TerrainLayerMask, QueryTriggerInteraction.Ignore))
                {
                    note($"rear preview {metres} m terrain miss");
                    continue;
                }
                var pixel = screen.camera.WorldToScreenPoint(hit.point);
                note($"rear preview {metres} m uv={pixel.x/Screen.width:F2},{pixel.y/Screen.height:F2} depth={pixel.z:F2}");
                if (!(pixel.z > 0 && pixel.x >= 4 && pixel.x < Screen.width - 4 &&
                    pixel.y >= 4 && pixel.y < Screen.height - 4)) continue;
                point = hit.point;
                aim = new Vector2(pixel.x, pixel.y);
                note($"rear preview aiming {metres} m aft");
                InputControlExtensions.QueueValueChange<Vector2>(mouse.position, aim, -1d);
                return;
            }
            throw new InvalidOperationException();
        }

        private bool Pointer => mouse != null && mouse.added && mouse.enabled && Live.Same(mouse, Mouse.current) &&
            !mouse.leftButton.isPressed && !mouse.rightButton.isPressed;
        internal bool Open => Live.Same(screen, StockExercise.Top<StatePortableWinchAnchorPositioning>()) &&
            screen.consumableItemId == item;
        internal string Status =>
            !Open ? "screen" :
            !Pointer || !(Vector2.Distance(mouse.position.ReadValue(), aim) <= 2f) ? "pointer" :
            !screen.cursorWithinViewport || !screen.HasCursorHit ? "ray" :
            !(Vector3.Distance(screen.CursorWorldPosition, point) <= .2f) ? "terrain" :
            !(Vector3.Distance(screen.CursorWorldPosition, screen.candidatePoint) <= .05f) ? "candidate" : null;
        internal bool Valid => Status == null;

        public void Dispose()
        {
            if (Pointer && Vector2.Distance(mouse.position.ReadValue(), aim) <= 2f)
                InputControlExtensions.QueueValueChange<Vector2>(mouse.position, start, -1d);
        }
    }
}
