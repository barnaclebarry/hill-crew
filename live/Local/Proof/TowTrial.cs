using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.Lab;
using Il2Cpp;
using Il2CppFunCore.Managers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using static HillCrew.Local.FieldSurvey;
using Filter = Il2Cpp.TerrainTreeManagerConfig.TreeProperties;
using Anchor = Il2Cpp.VehicleWinchSystem.AnchorPoint;

namespace HillCrew.Local;

// Paired Emerald Lake fixture only. Observe both actual rigidbodies. The seated
// reference uses stock menus and the local Unity keyboard with no mod actions.
// No physics, network, camera, attachment or player identity is written here.
internal static class TowTrial
{
    private static bool inspected, active, baseline, done;
    private static string path;
    private static UnityKey key;
    private static IEnumerator<Wait> steps;
    private static string step;
    private static int sourceIndex, targetIndex;
    private static VehicleWinchSystem mine, peer;
    private readonly record struct Wait(string Name, long Deadline, Func<bool> Ready);
    private static long Now => Environment.TickCount64;
    private static PlayerInputActions Keys => GameInput.PlayerInputActions;

    private static object[] Slots(VehicleWinchSystem system)
    {
        var slots = system.CarWinchPoints;
        var observations = new List<object>();
        if (slots == null || slots.Length > 128) return observations.ToArray();
        for (int i = 0; i < slots.Length; i++)
        {
            var t = slots[i];
            if (t == null) continue;
            var point = Live.Component(t, typeof(CarWinchPoint)) as CarWinchPoint;
            var col = Live.Component(t, typeof(Collider)) as Collider;
            // During a roll the displayed body can be a simulation step behind.
            // Read the slot in its own frame, independently of the cable bits.
            var mount = system.carRigidbody.transform.InverseTransformPoint(t.position);
            observations.Add(new
            {
                index = i + 1, position = At(t.position),
                local = At(VehicleWinchSystem.ToLocal(system.carRigidbody, t.position)),
                mount = At(mount), bodyPoint = At(VehicleWinchSystem.ToWorld(system.carRigidbody, mount)),
                markerOwner = point == null ? 0 : point.OwningPlayerId.RawEncoded,
                markerId = point?.PlayerNetworkObject?.Id.Raw ?? 0,
                collider = col != null, sameBody = col != null && col.attachedRigidbody == system.carRigidbody,
                id = t.GetInstanceID()
            });
        }
        return observations.ToArray();
    }

    // Called by the existing main-thread observer. Preserve raw local readback
    // and transform it independently on the destination at the current tick.
    internal static object Sample(VehicleWinchSystem winch, List<FusionPlayer> players)
    {
        if (!active || winch == null || winch.carRigidbody == null) return null;
        try
        {
            var owner = winch.fusionPlayer?.Object;
            if (owner == null || !owner.IsValid || owner.Runner == null) return null;
            var far = players.SingleOrDefault(p => p != null && p.isActiveAndEnabled && p.Object != null &&
                p.Object.IsValid && p.Object.Runner == owner.Runner && p.Object.Id.Raw != owner.Id.Raw &&
                p.Object.InputAuthority.IsRealPlayer && p.vehicleBase != null);
            if (far == null || Live.VehicleWinch(far.vehicleBase) is not VehicleWinchSystem other || other.carRigidbody == null)
                return null;
            var end = At(winch.WinchAnchorPoint);
            var farPoint = VehicleWinchSystem.ToWorld(other.carRigidbody, new Vector3(end.x, end.y, end.z));
            var local = At(winch.WinchAttachPointInCar);
            var nearPoint = VehicleWinchSystem.ToWorld(winch.carRigidbody, new Vector3(local.x, local.y, local.z));
            return new
            {
                slots = Slots(winch), distance = Vector3.Distance(nearPoint, farPoint), origin = At(nearPoint), end = At(farPoint),
                nearView = At(winch.carRigidbody.transform.TransformPoint(new Vector3(local.x, local.y, local.z))),
                farView = At(other.carRigidbody.transform.TransformPoint(new Vector3(end.x, end.y, end.z))),
                player = winch.WinchedCarPlayerRef.RawEncoded, farId = far.Object.Id.Raw,
                farPlayer = far.Object.InputAuthority.RawEncoded,
                farAttached = other.HasOtherWinchesAttached, disabled = (bool)winch.WinchPointsDisabled,
                up=winch.carRigidbody.transform.up.y, spin=winch.carRigidbody.angularVelocity.magnitude,
                maxRange = winch.MaxWinchRange, minLength = winch.minRopeLength
            };
        }
        catch (Exception ex) { return new { fault = ex.GetBaseException().GetType().Name }; }
    }

    private static void Record(string label, object data)
    {
        File.AppendAllText(path + ".ndjson", JsonSerializer.Serialize(new
        {
            atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), pid = Environment.ProcessId, step, label, data
        }) + "\n");
    }

    private static void End(string error)
    {
        done = true;
        Dispose();
        Record("result", new { error, sourceIndex, targetIndex });
    }

    internal static void Dispose()
    {
        try { key?.Release(); }
        finally
        {
            key = null;
            steps?.Dispose();
            steps = null;
            mine = peer = null;
        }
    }

    internal static void Tick(string command, bool allowed)
    {
        if (!inspected)
        {
            inspected = true;
            string flag = Path.Combine(Path.GetDirectoryName(command), "tow.txt");
            if (!File.Exists(flag)) return;
            string mode = File.ReadAllText(flag).Trim();
            active = mode is "Baseline" or "Walker" or "Hand";
            baseline = mode == "Baseline";
            path = command;
        }
        if (!active || done) return;
        try
        {
            if (steps == null)
            {
                if (!allowed || !File.Exists(command)) return;
                string request = File.ReadAllText(command).Trim();
                double age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(command)).TotalSeconds;
                if (age < 0 || age > 3 || !FieldSaves.Selected || !baseline || request != "stock")
                { End("out of scope"); return; }
                steps = Drive().GetEnumerator();
            }
            if (!allowed || !FieldSaves.Selected) { End("pair lost"); return; }
            if (step != null && !steps.Current.Ready())
            {
                if (Now > steps.Current.Deadline) End("missing " + step);
                return;
            }
            if (!steps.MoveNext()) { End(""); return; }
            step = steps.Current.Name;
            Record("wait", step);
        }
        catch (Exception ex)
        {
            var cause = ex.GetBaseException();
            End(cause.GetType().Name + " in " + FieldProof.Asset(cause.TargetSite?.Name));
        }
    }

    private static Wait Until(string name, Func<bool> ready, int ms = 5000) => new(name, Now + ms, ready);
    private static Wait Delay(string name, int ms)
    {
        long end = Now + ms;
        return Until(name, () => Now >= end, ms + 1500);
    }

    private static IEnumerable<Wait> Press(InputAction action, string purpose, int ms)
    {
        string binding = StockExercise.Binding(action);
        Record("key", new { purpose, binding });
        if (binding == null) throw new MissingMemberException();
        key = new UnityKey(UnityKey.Keyboard, binding);
        key.Press();
        yield return Until(purpose + " down", () => key.Down, 800);
        yield return Delay(purpose, ms);
        key.Release();
        yield return Until(purpose + " up", () => key.Up, 800);
        key = null;
    }

    private static List<ContextUIWinchPointButton> Choices(ContextUIWinchPointSelection panel)
    {
        var result = new List<ContextUIWinchPointButton>();
        var buttons = panel?.WinchPointsButtons;
        if (buttons == null) return result;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (b != null && b.worldTrackingRectTransform != null && b.button != null &&
                b.button.isActiveAndEnabled && b.button.IsInteractable()) result.Add(b);
        }
        return result;
    }

    private static Vector3 Tracked(ContextUIWinchPointButton button)
    {
        var rect = button.worldTrackingRectTransform;
        return rect.transformToTrack != null ? rect.transformToTrack.position : rect.worldPositionToTrack;
    }

    private static object ButtonInfo(ContextUIWinchPointButton button)
    {
        var icon = button.image;
        var tr = button.worldTrackingRectTransform.transformToTrack;
        return new
        {
            at = At(Tracked(button)), item = tr != null ? tr.GetInstanceID() : 0,
            sprite = FieldProof.Asset(icon?.sprite?.name),
            width = icon == null ? 0 : icon.rectTransform.rect.width,
            height = icon == null ? 0 : icon.rectTransform.rect.height,
            scale = icon == null ? (Point?)null : At(icon.rectTransform.lossyScale),
            tint = icon == null ? "" : icon.color.ToString()
        };
    }

    private static ContextUIWinchPointButton SocketButton()
    {
        var panel = StockExercise.Top<StateCarWinchPointSelection>();
        if (panel == null || panel.vehicleWinchSystem != mine) return null;
        var choices = Choices(panel.contextUIWinchPointSelection);
        var nearest = float.PositiveInfinity;
        ContextUIWinchPointButton result = null;
        var points = mine.CarWinchPoints;
        for (int i = 0; i < points.Length; i++)
        {
            var slot = points[i];
            if (slot == null) continue;
            var option = choices.SingleOrDefault(b => b.worldTrackingRectTransform.transformToTrack == slot);
            if (option == null) continue;
            float distance = Vector3.Distance(slot.position, peer.carRigidbody.position);
            if (distance >= nearest) continue;
            nearest = distance;
            result = option;
            sourceIndex = i + 1;
        }
        return result;
    }

    private static ContextUIWinchPointButton WorldButton()
    {
        var panel = StockExercise.Top<StateWorldWinchPointSelection>();
        if (panel == null || panel.vehicleWinchSystem != mine || panel.tutorialActionsLocked ||
            panel.carWinchPointTransform != mine.CarWinchPoints[sourceIndex - 1]) return null;
        var choices = Choices(panel.contextUIWinchPointSelection);
        var nearest = float.PositiveInfinity;
        ContextUIWinchPointButton result = null;
        var points = peer.CarWinchPoints;
        for (int i = 0; i < points.Length; i++)
        {
            var slot = points[i];
            if (slot == null) continue;
            var options = choices.Where(b => Vector3.Distance(Tracked(b), slot.position) < .2f).ToList();
            if (options.Count != 1) continue;
            float distance = Vector3.Distance(slot.position, panel.carWinchPointTransform.position);
            if (distance >= nearest) continue;
            nearest = distance;
            result = options[0];
            targetIndex = i + 1;
        }
        return result;
    }
    private static void DescribeTerrain()
    {
        var trees = TerrainTreeManager.Instance;
        if (trees == null) return;
        var stumps = new Il2CppSystem.Collections.Generic.List<CustomTreeInstance>();
        var eligible = new Il2CppSystem.Collections.Generic.List<CustomTreeInstance>();
        var origin = mine.carRigidbody.position;
        trees.GetCloseTrees(ref stumps, origin, 100, Filter.Stump);
        trees.GetCloseTrees(ref eligible, origin, 100, Filter.Winchable);
        var locations = new HashSet<Vector3>();
        for (int i = 0; i < eligible.Count; ++i) locations.Add(eligible[i].WorldPosition);
        var records = new List<Vector3>();
        for (int i = 0; i < stumps.Count; ++i) records.Add(stumps[i].WorldPosition);
        Record("stumps", new
        {
            total = records.Count, winchable = records.Count(locations.Contains),
            places = records.OrderBy(p => Vector3.Distance(p, origin)).Take(24).Select(p =>
                new { at = At(p), winchable = locations.Contains(p), distance = Vector3.Distance(origin, p) }).ToArray()
        });
    }

    private static object AnchorInfo(Anchor point)
    {
        var col = point.Collider;
        var marker = col == null ? null : Live.Component(col, typeof(CarWinchPoint)) as CarWinchPoint;
        var body = col?.attachedRigidbody;
        var at = point.Position;
        var from = mine.CarWinchPoints[sourceIndex - 1].position;
        bool blocked = Physics.Linecast(from, at, out var hit);
        return new
        {
            at = At(at), rigid = point.IsRigidbody, allowed = mine.IsAnchorInRange(point, from),
            layer = col == null ? -1 : col.gameObject.layer, id = col == null ? 0 : col.transform.GetInstanceID(),
            peerBody = body != null && body == peer.carRigidbody, owner = marker?.OwningPlayerId.RawEncoded,
            truck = marker?.PlayerNetworkObject?.Id.Raw, local = At(VehicleWinchSystem.ToLocal(peer.carRigidbody, at)),
            blocked, lineCollider = !blocked || hit.collider == null ? 0 : hit.collider.transform.GetInstanceID(),
            hitsPeer = blocked && hit.collider != null && hit.collider.attachedRigidbody == peer.carRigidbody
        };
    }

    private static void DescribeWorld()
    {
        var panel = StockExercise.Top<StateWorldWinchPointSelection>();
        var points = mine.WorldAnchorPoints;
        var choices = Choices(panel?.contextUIWinchPointSelection);
        var nearby = new List<object>();
        if (points != null)
            for (int i = 0; i < points.Count && i < 4096; ++i)
            {
                var item = points[i];
                if (item != null && item.Collider != null && nearby.Count < 80) nearby.Add(AnchorInfo(item));
            }
        Record("world", new { buttons = choices.Take(80).Select(ButtonInfo).ToArray(), nearby });
    }

    private static IEnumerable<Wait> Drive()
    {
        var game = OverlandNetworkRunner.Instance;
        var runner = game?.NetworkRunner;
        if (runner == null || !runner.IsRunning || runner.IsSinglePlayer || runner.IsResimulation ||
            game.GameSetupContext?.AreaInfo?.name != "R1A1_Valley" || StockExercise.Top<StateGame>() == null)
            throw new InvalidOperationException();
        var owners = UnityEngine.Object.FindObjectsOfType<FusionPlayer>().Where(p =>
            p != null && p.isActiveAndEnabled && p.vehicleBase != null && p.Object != null &&
            p.Object.IsValid && p.Object.Runner == runner && p.Object.InputAuthority.IsRealPlayer).ToList();
        if (owners.Count != 2) throw new InvalidOperationException();
        mine = Live.VehicleWinch(owners.Single(p => p.Object.HasInputAuthority).vehicleBase) as VehicleWinchSystem;
        peer = Live.VehicleWinch(owners.Single(p => !p.Object.HasInputAuthority).vehicleBase) as VehicleWinchSystem;
        if (mine == null || peer == null || mine.WinchIsAttached || peer.WinchIsAttached ||
            mine.carRigidbody.linearVelocity.magnitude > .12f || peer.carRigidbody.linearVelocity.magnitude > .12f)
            throw new InvalidOperationException();
        Record("initial", new { source = Slots(mine), destination = Slots(peer) });
        DescribeTerrain();
        var shortcut = Keys.m_RadialMenu_WinchAction;
        if (StockExercise.Binding(shortcut) != null)
        {
            foreach (var wait in Press(shortcut, "open direct", 100)) yield return wait;
        }
        else
        {
            var menu = Resources.FindObjectsOfTypeAll<RadialMenu>().Single(m => m != null &&
                m.gameObject.activeInHierarchy && m.firstTimeRegistered && !m.isOpen &&
                m.localPlayerCarWinchSystem == mine && m.localPlayerVehicleInput == mine.vehicleInput);
            string binding = StockExercise.Binding(Keys.m_RadialMenu_NavigationHoldAction);
            if (binding == null) throw new MissingMemberException();
            Record("key", new { purpose = "radial", binding });
            key = new UnityKey(UnityKey.Keyboard, binding);
            key.Press();
            yield return Until("radial", () => key.Down && menu.isActiveAndEnabled && menu.isOpen);
            yield return Delay("radial open", 300);
            if (!key.Down || !menu.isOpen || !menu.isActiveAndEnabled || menu.localPlayerCarWinchSystem != mine)
                throw new InvalidOperationException();
            menu.PerformWinchAction();
            if (menu != null && menu.isOpen) menu.CloseRadialMenu(false);
            key.Release();
            yield return Until("radial release", () => key.Up);
            key = null;
        }
        yield return Until("source buttons", () => SocketButton() != null);
        yield return Delay("source choice", 350);
        var source = SocketButton();
        Record("source", new { sourceIndex, chosen = ButtonInfo(source) });
        source.button.OnSubmit(new BaseEventData(EventSystem.current));
        yield return Until("world menu", () => StockExercise.Top<StateWorldWinchPointSelection>() != null);
        yield return Delay("world choices", 520);
        DescribeWorld();
        yield return Until("destination button", () => WorldButton() != null);
        var target = WorldButton();
        Record("destination", new { targetIndex, chosen = ButtonInfo(target) });
        target.button.OnSubmit(new BaseEventData(EventSystem.current));
        yield return Until("both endpoints", () => StockExercise.Top<StateGame>() != null && mine.WinchIsAttached &&
            mine.WinchState == VehicleWinchSystem.WinchStates.AttachedToOtherPlayer &&
            mine.WinchedCarPlayerRef.RawEncoded == peer.fusionPlayer.Object.InputAuthority.RawEncoded);
        yield return Delay("control", 1500);
        foreach (var wait in Press(Keys.m_Driving_AttachWinch, "pull", 1350)) yield return wait;
        yield return Delay("hold", 1650);
        foreach (var wait in Press(Keys.m_Driving_ExtendWinch, "pay", 850)) yield return wait;
        yield return Delay("hold payout", 1250);
        foreach (var wait in Press(Keys.m_Driving_ReleaseWinch, "detach", 170)) yield return wait;
        yield return Until("release", () => !mine.WinchIsAttached && !peer.HasOtherWinchesAttached, 5000);
        yield return Delay("detached", 1400);
    }
}
