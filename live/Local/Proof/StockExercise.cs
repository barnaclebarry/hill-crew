using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.Lab;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppFusion;
using MelonLoader;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using Button = Il2Cpp.NetworkInputData.VehicleButtons;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// One disposable solo game. The stock menus, active buttons and bound Unity
// keyboard controls are the only entry points. Every step is single-shot.
internal sealed class StockExercise : IDisposable
{
    private readonly record struct Wait(string Step, long Until, Func<bool> Ready);
    private readonly List<FieldSurvey.Tree> trees = new();
    private readonly StockTrace trace;
    private readonly bool toolsOnly;
    private readonly string run;
    private readonly Action<string> finish, log;
    private IEnumerator<Wait> route;
    private FusionPlayer player;
    private NetworkRunner runner;
    private VehicleWinchSystem winch;
    private UnityKey key;
    private long sampleAt;
    private uint truck;
    private int firstTick, owner, socket;
    private string screen, step, recovery = "UNRUN", equipment = "UNRUN";
    private readonly HashSet<string> diagnostics = new();
    private bool ended;
    private PlayerInputActions Keys => GameInput.PlayerInputActions;
    internal static T Top<T>() where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase =>
        HybridSingleton<GameStateManager>.Instance?.PeekState()?.TryCast<T>();
    private static long Now => Environment.TickCount64;

    internal StockExercise(string run, StockTrace trace, Action<string> finish, Action<string> log, bool toolsOnly)
    {
        this.run = run;
        this.trace = trace;
        this.toolsOnly = toolsOnly;
        this.finish = finish;
        this.log = log;
    }

    public void Tick()
    {
        if (ended) return;
        try
        {
            var game = OverlandNetworkRunner.Instance;
            var network = game?.NetworkRunner;
            if (network == null || !network.IsRunning || network.IsShutdown || !OverlandNetworkRunner.IsLocalPlayerSpawned)
            {
                if (route != null) End("lost runner");
                return;
            }
            var crew = Melon<CrewMod>.Instance;
            if (!FieldSaves.Selected || crew == null || Live.Get(crew, "settings") is not CrewSettings { Enabled: false } ||
                Live.Get(crew, "session") != null || !network.IsSinglePlayer || network.GameMode != GameMode.Single ||
                game.GameSetupContext?.AreaInfo?.name != "R1A1_Valley")
                throw new InvalidOperationException("Not an isolated stock game.");
            if (network.IsResimulation || !HybridSingleton<GameStateManager>.Initialised()) return;
            if (route == null)
            {
                if (Top<StateGame>() == null || StateLobbyMenu.IsInLobby || StateMapScreen.IsOpen || !GameInput.IsReady) return;
                var local = game.LocalPlayerNetworkObject;
                if (local == null || !local.IsValid || !local.HasInputAuthority || local.Id.Raw == 0) return;
                player = Live.Component(local, typeof(FusionPlayer)) as FusionPlayer;
                if (player == null || player.vehicleBase == null) return;
                winch = Live.VehicleWinch(player.vehicleBase) as VehicleWinchSystem;
                if (winch == null || winch.carRigidbody == null) return;
                runner = network;
                owner = network.LocalPlayer.RawEncoded;
                truck = local.Id.Raw;
                firstTick = network.Tick.Raw;
                route = Run().GetEnumerator();
            }
            var obj = player?.Object;
            if (!Live.Same(network, runner) || obj == null || !obj.IsValid || !obj.HasInputAuthority ||
                obj.Id.Raw != truck || obj.InputAuthority.RawEncoded != owner || !Live.Same(obj.Runner, runner) ||
                !Live.Same(player.vehicleBase, winch.fusionPlayer?.vehicleBase))
            { End("changed driver or vehicle"); return; }
            trace.Frame(runner, player);
            if (Now >= sampleAt)
            {
                sampleAt = Now + 65;
                Sample();
            }
            if (step != null)
            {
                if (!route.Current.Ready())
                {
                    if (Now > route.Current.Until) End("missing " + step);
                    return;
                }
            }
            if (!route.MoveNext()) { End(""); return; }
            step = route.Current.Step;
            trace.Record("waiting", new { step });
            trace.Flush();
        }
        catch (Exception e)
        {
            var error = e.GetBaseException();
            trace.Record("error", new { step, type = error.GetType().Name, method = FieldProof.Asset(error.TargetSite?.Name) });
            End((step ?? "startup") + " " + error.GetType().Name);
        }
    }

    private void Sample()
    {
        string current = FieldProof.Asset(HybridSingleton<GameStateManager>.Instance?.PeekState()?.GetIl2CppType()?.Name);
        if (current != screen)
        {
            screen = current;
            trace.Record("screen", new { screen });
        }
        var data = player.lastConfirmedInput;
        var body = winch.carRigidbody;
        trace.Record("sample", new
        {
            step, position = At(body.position), speed = body.linearVelocity.magnitude, dynamicBody = !body.isKinematic,
            throttle = data.Throttle, brake = data.Brake, handbrake = winch.vehicleInput.handbrakeState.ToString(),
            pull = data.Buttons.IsSet((int)Button.AttachAndPullWinch), extend = data.Buttons.IsSet((int)Button.ExtendWinch),
            release = data.Buttons.IsSet((int)Button.ReleaseWinch), cable = Cable(winch),
            registry = toolsOnly ? Portable(player.Object.InputAuthority) : null
        });
    }

    private void End(string issue)
    {
        if (ended) return;
        ended = true;
        key?.Release();
        key = null;
        trace.Record("finished", new { issue, recovery, equipment });
        trace.Flush();
        finish(JsonSerializer.Serialize(new
        {
            run, pid = Environment.ProcessId, atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            mode = "Single", gameplayDisabled = true, area = "R1A1_Valley", firstTick, tick = runner?.Tick.Raw,
            truck, owner, issue, recovery, equipment, completeTrace = trace.Complete, ground = trace.Ground?.Report
        }));
        log("Stock observation ended " + (issue == "" ? "normally" : issue));
    }

    private static Wait Until(string stage, Func<bool> ready, int ms = 5000) => new(stage, Now + ms, ready);
    private static Wait Delay(string stage, int ms)
    {
        long ready = Now + ms;
        return Until(stage, () => Now >= ready, ms + 1000);
    }

    internal static string Binding(InputAction action)
    {
        if (action == null || !action.enabled) return null;
        var controls = action.controls;
        for (int i = 0; i < controls.Count; i++)
        {
            var control = controls[i].TryCast<KeyControl>();
            if (control == null || !Live.Same(Keyboard.current, control.device)) continue;
            string name = control.keyCode.ToString();
            string field = char.ToLowerInvariant(name[0]) + name[1..] + "Key";
            if (Live.Same(control, Live.Get(Keyboard.current, field))) return field;
        }
        return null;
    }

    private IEnumerable<Wait> Press(InputAction action, string purpose, int duration)
    {
        var field = Binding(action);
        trace.Record("control", new { purpose, binding = field });
        if (field == null) throw new MissingMemberException();
        key = new UnityKey(UnityKey.Keyboard, field);
        key.Press();
        yield return Until(purpose + " key down", () => key.Down, 700);
        yield return Delay(purpose, duration);
        key.Release();
        yield return Until(purpose + " key up", () => key.Up, 700);
        key = null;
        trace.Record("released", new { purpose });
    }

    private RadialMenu Menu(bool tools)
    {
        var menus = Resources.FindObjectsOfTypeAll<RadialMenu>();
        var ready = new List<RadialMenu>();
        foreach (var menu in menus)
        {
            if (menu == null) continue;
            bool sameInput = Live.Same(menu.localPlayerVehicleInput, winch.vehicleInput) && winch.vehicleInput != null;
            bool sameWinch = Live.Same(menu.localPlayerCarWinchSystem, winch);
            bool active = menu.isActiveAndEnabled;
            string identity = $"{tools}/{active}/{sameInput}/{sameWinch}/{menu.tutorialRestrictsMenuToWinch}/{menu.isOpen}";
            if (diagnostics.Add(identity))
                trace.Record("radial menu", new { tools, active, sameInput, sameWinch, open = menu.isOpen,
                    enabled = menu.enabled, activeObject = menu.gameObject.activeInHierarchy,
                    registered = menu.firstTimeRegistered, restricted = menu.tutorialRestrictsMenuToWinch,
                    hold = Binding(Keys.m_RadialMenu_NavigationHoldAction) });
            // The registered component is disabled between holds even though its
            // vehicle and active GameObject are already bound. Ignore UI prefabs.
            if (menu.gameObject.activeInHierarchy && menu.firstTimeRegistered && !menu.isOpen &&
                sameWinch && sameInput && (!tools || !menu.tutorialRestrictsMenuToWinch))
                ready.Add(menu);
        }
        return ready.Count == 1 ? ready[0] : null;
    }

    // Observe the same map order that UnityKeys uses. StateGame can remain
    // on top while the registered vehicle radial is already accepting input.
    private void RadialMaps(RadialMenu menu, bool tools, string phase)
    {
        try
        {
            var maps = GameInput.GetActiveMaps();
            var order = new List<string>();
            for (int i = 0; maps != null && i < maps.Length && i < 12; ++i)
                order.Add(FieldProof.Asset(maps[i].ToString()));
            object current = GameInput.CurrentMap;
            string fallback = Live.Get(current, "HasValue") is false ? "" :
                FieldProof.Asset((Live.Get(current, "Value") ?? Live.Get(current, "value") ?? current)?.ToString());
            trace.Record("radial maps", new
            {
                phase, tools, held = key.Down, game = Top<StateGame>() != null,
                open = menu != null && menu.isOpen, active = menu != null && menu.isActiveAndEnabled,
                bound = menu != null && Live.Same(menu.localPlayerCarWinchSystem, winch) &&
                    Live.Same(menu.localPlayerVehicleInput, winch.vehicleInput),
                maps = order, current = fallback, top = order.Count == 0 ? fallback : order[0],
                driving = GameInput.IsMapActive(GameInput.Map.Driving)
            });
        }
        catch (Exception e)
        {
            trace.Record("radial maps", new { phase, tools, error = e.GetBaseException().GetType().Name });
        }
    }

    private IEnumerable<Wait> OpenMenu(bool tools)
    {
        var action = tools ? Keys.m_RadialMenu_ToolsMenuAction : Keys.m_RadialMenu_WinchAction;
        RadialMenu menu = null;
        long next = 0;
        yield return Until(tools ? "local tools menu" : "local winch menu", () =>
        {
            if (Top<StateGame>() == null || Now < next) return false;
            next = Now + 250;
            menu = Menu(tools);
            return Binding(action) != null || menu != null;
        }, 12000);
        if (Binding(action) != null)
        {
            foreach (var wait in Press(action, tools ? "tools menu" : "winch menu", 100)) yield return wait;
            yield break;
        }
        // Open the registered radial through the game's keyboard action, then
        // submit its normal shortcut on the bound truck while the hold is active.
        var field = Binding(Keys.m_RadialMenu_NavigationHoldAction);
        trace.Record("control", new { purpose = "open radial", binding = field });
        if (field == null) throw new MissingMemberException();
        key = new UnityKey(UnityKey.Keyboard, field);
        RadialMaps(menu, tools, "before");
        key.Press();
        yield return Until("open radial", () => key.Down && menu != null && menu.isActiveAndEnabled && menu.isOpen, 2200);
        RadialMaps(menu, tools, "open");
        yield return Delay("radial UI", 300);
        if (!key.Down || !menu.isOpen || !menu.isActiveAndEnabled || !Live.Same(menu.localPlayerCarWinchSystem, winch) ||
            !Live.Same(menu.localPlayerVehicleInput, winch.vehicleInput)) throw new InvalidOperationException();
        RadialMaps(menu, tools, "before action");
        trace.Record("radial action", new { tools, shortcut = Binding(action) });
        if (tools) menu.PerformToolsMenuAction();
        else menu.PerformWinchAction();
        // Do not also execute a hovered item when the held menu closes.
        if (menu != null && menu.isOpen) menu.CloseRadialMenu(false);
        RadialMaps(menu, tools, "closed");
        key.Release();
        yield return Until("release radial", () => key.Up, 700);
        RadialMaps(menu, tools, "released");
        key = null;
    }

    private static IEnumerable<ContextUIWinchPointButton> Choices(ContextUIWinchPointSelection panel)
    {
        var buttons = panel?.WinchPointsButtons;
        if (buttons == null) yield break;
        for (int i = 0; i < buttons.Count; i++)
        {
            var item = buttons[i];
            if (item != null && item.worldTrackingRectTransform != null && item.button != null &&
                item.button.isActiveAndEnabled && item.button.IsInteractable()) yield return item;
        }
    }

    private FunButton PickSocket()
    {
        var selection = Top<StateCarWinchPointSelection>();
        if (selection == null || !Live.Same(selection.vehicleWinchSystem, winch)) return null;
        var buttons = Choices(selection.contextUIWinchPointSelection).ToList();
        Describe("car", buttons);
        var slots = winch.CarWinchPoints;
        foreach (var tree in trees.OrderByDescending(t => t.Clear).ThenBy(t => t.Distance))
        {
            var point = slots[tree.Socket - 1];
            var ui = buttons.SingleOrDefault(b => b.worldTrackingRectTransform.transformToTrack == point);
            if (ui == null) continue;
            socket = tree.Socket;
            return ui.button;
        }
        return null;
    }

    private FunButton PickTree()
    {
        var selection = Top<StateWorldWinchPointSelection>();
        if (selection == null || selection.tutorialActionsLocked ||
            !Live.Same(selection.vehicleWinchSystem, winch) ||
            selection.carWinchPointTransform != winch.CarWinchPoints[socket - 1]) return null;
        var buttons = Choices(selection.contextUIWinchPointSelection).ToList();
        Describe("world", buttons);
        foreach (var tree in trees.Where(t => t.Socket == socket).OrderByDescending(t => t.Clear).ThenBy(t => t.Distance))
        {
            var matching = buttons.Where(b => Vector3.Distance(b.worldTrackingRectTransform.worldPositionToTrack, tree.End) <= .2f).ToArray();
            if (matching.Length == 1) return matching[0].button;
        }
        return null;
    }

    private void Describe(string kind, List<ContextUIWinchPointButton> buttons)
    {
        if (!diagnostics.Add(kind + buttons.Count)) return;
        trace.Record("buttons", new
        {
            kind, count = buttons.Count, points = buttons.Take(24).Select(b =>
            {
                var tracking = b.worldTrackingRectTransform;
                var target = tracking.transformToTrack;
                return new { world = At(tracking.worldPositionToTrack), at = target == null ? (Point?)null : At(target.position) };
            }).ToArray()
        });
    }

    private FunButton RearSocket()
    {
        var panel = Top<StateCarWinchPointSelection>();
        if (panel == null || !Live.Same(panel.vehicleWinchSystem, winch)) return null;
        var buttons = Choices(panel.contextUIWinchPointSelection).ToList();
        Describe("rear socket", buttons);
        var slots = winch.CarWinchPoints;
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot == null) continue;
            var local = VehicleWinchSystem.ToLocal(winch.carRigidbody, slot.position);
            if (local.z >= -1 || Math.Abs(local.x) > .5f) continue;
            var option = buttons.SingleOrDefault(b => b.worldTrackingRectTransform.transformToTrack == slot);
            if (option == null) continue;
            socket = i + 1;
            return option.button;
        }
        return null;
    }

    private FunButton PlacedButton(uint id)
    {
        var panel = Top<StateWorldWinchPointSelection>();
        if (panel == null || panel.tutorialActionsLocked || !Live.Same(panel.vehicleWinchSystem, winch) ||
            panel.carWinchPointTransform != winch.CarWinchPoints[socket - 1] ||
            Portable(player.Object.InputAuthority)?.id != id) return null;
        var buttons = Choices(panel.contextUIWinchPointSelection).ToList();
        Describe("portable", buttons);
        var points = winch.WorldAnchorPoints;
        for (int i = 0; i < points.Count; i++)
        {
            var point = points[i];
            if (point == null || point.Collider == null || Live.StockAnchorId(point) != id) continue;
            var selected = buttons.Where(b =>
            {
                var tracking = b.worldTrackingRectTransform;
                var match = tracking.transformToTrack;
                var end = match == null ? tracking.worldPositionToTrack : match.position;
                return Vector3.Distance(end, point.Position) <= .2f;
            }).ToArray();
            if (selected.Length == 1) return selected[0].button;
        }
        return null;
    }

    private IEnumerable<Wait> UsePlacedAnchor(uint id)
    {
        foreach (var wait in Press(Keys.m_UI_Cancel, "close exhausted tools", 125)) yield return wait;
        yield return Until("driving after unavailable repeat", () => Top<StateGame>() != null);
        yield return Delay("before rear clip", 750);
        foreach (var wait in OpenMenu(false)) yield return wait;
        yield return Until("rear socket button", () => RearSocket() != null);
        RearSocket().OnSubmit(new BaseEventData(EventSystem.current));
        yield return Until("registered portable button", () => PlacedButton(id) != null);
        PlacedButton(id).OnSubmit(new BaseEventData(EventSystem.current));
        yield return Until("stock portable cable", () => Top<StateGame>() != null && winch.WinchIsAttached &&
            Portable(player.Object.InputAuthority)?.id == id);
        yield return Delay("portable control", 1200);
        var obj = winch.WinchedMovableObjectRigidbody?.Object;
        if (obj == null || !obj.IsValid || obj.Id.Raw != id)
        {
            recovery = "BLOCKED different native mount";
            yield break;
        }
        foreach (var wait in Stroke()) yield return wait;
        StockItems("after portable release");
        recovery = "OBSERVED portable";
    }

    private IEnumerable<Wait> Stroke()
    {
        foreach (var wait in Press(Keys.m_Driving_AttachWinch, "stock reel", 1350)) yield return wait;
        yield return Delay("stock hold", 1400);
        foreach (var wait in Press(Keys.m_Driving_ExtendWinch, "stock payout", 850)) yield return wait;
        yield return Delay("stock hold after payout", 1000);
        foreach (var wait in Press(Keys.m_Driving_ReleaseWinch, "stock detach", 175)) yield return wait;
        yield return Until("detached truck", () => !winch.WinchIsAttached && winch.carRigidbody.linearVelocity.magnitude <= .12f, 12000);
    }

    internal static UIButtonSelector ToolButton(FusionPlayer player, int owner)
    {
        var panels = Top<StateSelectTool>()?.contextUISelectTool?.AvailableToolsPanels;
        if (panels == null) return null;
        for (int index = 0; index < panels.Count; index++)
        {
            var ui = panels[index];
            if (ui == null || ui.currentPlayerRef.RawEncoded != owner || !Live.Same(ui.carInventory, player.CarInventory)) continue;
            var ops = ui.usableItemOperations;
            for (int i = 0; i < ops.Count; i++)
            {
                var entry = ops[i];
                if (entry == null || entry.Operation != ContextUIAvailableToolsPanel.UsableItemsOperation.OpenPortableWinchAnchorUI ||
                    entry.ScriptableObject == null) continue;
                var icons = ui.AvailableToolIcons;
                for (int j = 0; j < icons.Count; j++)
                {
                    var button = icons[j]?.Button;
                    if (button != null && button.isActiveAndEnabled && button.IsInteractable() &&
                        ui.buttonSelectorToScriptableObject.TryGetValue(button, out var item) &&
                        item != null && item.ItemId == entry.ScriptableObject.ItemId) return button;
                }
            }
        }
        return null;
    }

    private readonly record struct Items(StockInventory? Inventory, StockPlacement? Portable);

    private Items StockItems(string phase)
    {
        var inventory = Inventory(player);
        var portable = Portable(player.Object.InputAuthority);
        trace.Record("tools", new { phase, inventory, portable });
        return new(inventory, portable);
    }

    private bool Exhausted(Items before, Items cancel, Items first, Items repeat)
    {
        var item = before.Inventory?.anchorItem;
        bool Matches(Items sample, int count) => sample.Inventory?.anchorItem == item &&
            sample.Inventory?.available == count && sample.Inventory?.equipped == before.Inventory?.equipped;
        return item is > 0 && trace.Charges == 1 && trace.Placements == 1 && trace.ChargedPlayer == owner &&
            trace.PlacedItem == item && trace.ChargedItem == item && Matches(before, 1) && Matches(cancel, 1) &&
            before.Portable?.id == 0 && cancel.Portable?.id == 0 && Matches(first, 0) && Matches(repeat, 0) &&
            first.Portable?.id > 0 && first.Portable?.position == trace.PlacedAt && repeat.Portable == first.Portable;
    }

    private IEnumerable<Wait> ObserveDriving()
    {
        // Fields from the game's generated Input Actions object. Only record
        // game action identifiers and the locally bound key, never raw input.
        var inputs = new SortedDictionary<string,string>();
        foreach (var property in typeof(PlayerInputActions).GetProperties())
        {
            if (!property.Name.StartsWith("m_", StringComparison.Ordinal) ||
                property.PropertyType != typeof(InputAction) || property.GetIndexParameters().Length != 0) continue;
            if (property.GetValue(Keys) is InputAction action && Binding(action) is string binding)
                inputs[property.Name.Substring(2)] = binding;
        }
        trace.Record("drivingKeys", inputs);
        foreach (var view in Resources.FindObjectsOfTypeAll<VehicleCameraController>())
        {
            if (!view.isActiveAndEnabled || !Live.Same(view.localPlayer, player)) continue;
            var original = view.SelectedView;
            void Snapshot(string stage)
            {
                var angles = new Dictionary<string,object>();
                foreach (var anchor in player.vehicleBase.GetComponentsInChildren<VehicleCameraAnchor>(true))
                {
                    var tr = player.vehicleBase.transform;
                    angles[anchor.view.ToString()] = new {
                        local = At(tr.InverseTransformPoint(anchor.transform.position)),
                        yaw = anchor.maxLookYaw, up = anchor.maxLookPitchUp, down = anchor.maxLookPitchDown,
                        downTravel = At(anchor.GetLookDownOffset(1f))
                    };
                }
                var camera = Camera.main;
                trace.Record("drivingView", new {
                    stage, selected = view.SelectedView.ToString(), visible = view.LiveView.ToString(),
                    angles, fov = view.fieldOfView, near = view.nearClipPlane,
                    full = view.mousePixelsForFullLook, recenter = view.mouseRecenterDelay,
                    orbit = Live.Alive(Live.Get(view, "orbitCamera")),
                    look = view.look.ToString(), offset = view.lookDownOffset.ToString(),
                    eye = camera == null ? default : At(player.vehicleBase.transform.InverseTransformPoint(camera.transform.position))
                });
            }
            Snapshot("initial");
            if (view.TrySelect(VehicleCameraView.Hood))
            {
                yield return Delay("stock hood", 750);
                Snapshot("hood");
                view.TrySelect(original);
                yield return Delay("restore stock view", 750);
                Snapshot("restore");
            }
            yield break;
        }
    }

    private IEnumerable<Wait> Run()
    {
        yield return Until("parked solo truck", () => winch.carRigidbody.linearVelocity.magnitude <= .12f &&
            !winch.carRigidbody.isKinematic && Top<StateGame>() != null, 12000);
        yield return Delay("stationary control", 4500);
        foreach (var wait in ObserveDriving()) yield return wait;
        trace.Record("survey", trace.Survey(player, trees));
        trace.Record("keyboard", new
        {
            winch = Binding(Keys.m_RadialMenu_WinchAction), tools = Binding(Keys.m_RadialMenu_ToolsMenuAction),
            pull = Binding(Keys.m_Driving_AttachWinch), extend = Binding(Keys.m_Driving_ExtendWinch),
            detach = Binding(Keys.m_Driving_ReleaseWinch)
        });
        var before = StockItems("before");
        Items cancelled = default, first = default;
        if (toolsOnly || trace.Ground != null) recovery = "UNRUN";
        else if (winch.WinchIsAttached || winch.WinchPointsDisabled || trees.Count == 0)
            recovery = "BLOCKED at cabin";
        else
        {
            foreach (var wait in OpenMenu(false)) yield return wait;
            yield return Until("selectable vehicle socket", () => PickSocket() != null);
            PickSocket().OnSubmit(new BaseEventData(EventSystem.current));
            yield return Until("selectable stock tree", () => PickTree() != null);
            PickTree().OnSubmit(new BaseEventData(EventSystem.current));
            yield return Until("fixed stock attachment", () => Top<StateGame>() != null && winch.WinchIsAttached && winch.IsStaticAnchor);
            yield return Delay("attached control", 1200);
            foreach (var wait in Stroke()) yield return wait;
            recovery = "OBSERVED";
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            foreach (var wait in OpenMenu(true)) yield return wait;
            yield return Until("stock tool menu", () => Top<StateSelectTool>() != null);
            yield return Delay("tool UI", 650);
            var menu = StockItems("tool menu");
            var button = ToolButton(player, owner);
            if (button == null)
            {
                bool exhausted = attempt == 2 && Exhausted(before, cancelled, first, menu);
                equipment = exhausted ? "OBSERVED repeat unavailable, replacement UNRUN" : "BLOCKED no usable tool";
                if (exhausted && toolsOnly)
                    foreach (var wait in UsePlacedAnchor(first.Portable.Value.id)) yield return wait;
                yield break;
            }
            button.OnSubmit(new BaseEventData(EventSystem.current));
            yield return Until("portable preview", () => Top<StatePortableWinchAnchorPositioning>() != null);
            yield return Delay("preview", 900);
            if (trace.Ground != null)
            {
                if (before.Inventory?.available != 1 || before.Inventory?.equipped != 1 || before.Portable?.id != 0 ||
                    before.Inventory?.anchorItem != Top<StatePortableWinchAnchorPositioning>()?.consumableItemId)
                    throw new InvalidOperationException();
                trace.Ground.Begin();
                yield return Until("stock terrain checks", trace.Ground.Tick, 5500);
            }
            else if (attempt > 0)
            {
                foreach (var wait in Press(Keys.m_UI_Submit, "confirm placement", 125)) yield return wait;
                yield return Delay("placement result", 950);
            }
            if (Top<StatePortableWinchAnchorPositioning>() != null)
                foreach (var wait in Press(Keys.m_UI_Cancel, "cancel placement", 125)) yield return wait;
            yield return Delay("close preview", 650);
            if (Top<StateSelectTool>() != null)
                foreach (var wait in Press(Keys.m_UI_Cancel, "close tools", 125)) yield return wait;
            yield return Until("driving after tools", () => Top<StateGame>() != null);
            var result = StockItems(attempt == 0 ? "cancel" : attempt == 1 ? "first attempt" : "repeat");
            if (trace.Ground != null)
            {
                if (trace.Charges != 0 || trace.Placements != 0 || result.Portable?.id != 0 ||
                    result.Inventory?.anchorItem != before.Inventory?.anchorItem ||
                    result.Inventory?.available != 1 || result.Inventory?.equipped != 1)
                    throw new InvalidOperationException();
                equipment = trace.Ground.Outcome;
                yield break;
            }
            if (attempt == 0) cancelled = result;
            else if (attempt == 1) first = result;
        }
        equipment = "OBSERVED";
    }

    public void Dispose()
    {
        key?.Release();
        route?.Dispose();
    }
}
