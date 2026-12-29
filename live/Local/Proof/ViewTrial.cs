using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Only FieldMod's supervised Controls exercise can call Tick. The observer reads
// the rendered main camera after the plugin's final pass. No truck, camera, menu,
// seat or global mouse API is written here. Queue deltas on this Unity device only.
internal static class ViewTrial
{
    private readonly record struct Reading(
        int frame, long ms, string mode, int seat, uint truck, uint generation,
        string selected, string live, bool hood, bool first, float lookYaw, float lookPitch,
        float worldYaw, float bodyYaw, float yaw, float pitch, float roll, float eyeM,
        float fov, float near, Point lens, Point anchor, Point ground, bool groundHit,
        bool clear, bool wall, float speed, float steering, float slope, float dx, float dy,
        bool w, bool a, bool s, bool d, float aimError,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        bool? shoreReleased);

    private static GameSession Session => Live.Get(Melon<CrewMod>.Instance, "session") as GameSession;
    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit> sideHits = new(64L);
    private static object Runtime(GameSession session) => Live.Get(session.Host.Module<SeatModule>(), "runtime");

    // Verify only. Observe both ends of the native Cinemachine pass, plus
    // intervening writes (even a hide/show pair leaves a counter change).
    // The regular Controls lab consumes synthetic mouse deltas, so its input
    // is deliberately excluded from this independent foreground check.
    internal static bool WatchingCursor { get; private set; }
    private static int locks, shows, warps, repairs, beforeFrame=-1;
    private static CursorState before;
    private static readonly StringBuilder cursorFrames = new();
    private static bool cursorFault;
    private readonly record struct CursorState(string mode, bool visible, int locks, int shows, int warps, int repairs);
    private static CursorState PointerState() =>
        new(UnityEngine.Cursor.lockState.ToString(), UnityEngine.Cursor.visible, locks, shows, warps, repairs);
    private static void CountLock(UnityEngine.CursorLockMode __0)
    {
        // Capture the real pre-write state, even for changes that complete
        // before Cinemachine. Never infer a reset from the write count alone.
        if (__0==UnityEngine.CursorLockMode.Locked && !UnityEngine.Cursor.visible &&
            UnityEngine.Cursor.lockState==UnityEngine.CursorLockMode.Confined)
            System.Threading.Interlocked.Increment(ref repairs);
        System.Threading.Interlocked.Increment(ref locks);
    }
    private static void CountShow() => System.Threading.Interlocked.Increment(ref shows);
    private static void CountWarp() => System.Threading.Interlocked.Increment(ref warps);

    internal static void WatchCursor(HarmonyLib.Harmony harmony)
    {
        if (WatchingCursor) return;
        void Watch(Type owner, string method, string prefix, string postfix = null)
        {
            var target = HarmonyLib.AccessTools.Method(owner, method) ??
                throw new MissingMethodException(owner.Name, method);
            harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(typeof(ViewTrial), prefix),
                postfix: postfix == null ? null : new HarmonyLib.HarmonyMethod(typeof(ViewTrial), postfix)
                    { after = new[] { "HillCrew.Camera.AfterManualUpdate" } });
        }
        Watch(typeof(UnityEngine.Cursor), "set_lockState", nameof(CountLock));
        Watch(typeof(UnityEngine.Cursor), "set_visible", nameof(CountShow));
        Watch(typeof(Mouse), "WarpCursorPosition", nameof(CountWarp));
        Watch(typeof(Il2Cpp.CinemachineManualUpdateDriver), "LateUpdate", nameof(BeforeCamera), nameof(AfterCamera));
        WatchingCursor = true;
    }

    private static void BeforeCamera()
    {
        if (!WatchingCursor) return;
        try { beforeFrame = Time.frameCount; before = PointerState(); }
        catch { cursorFault = true; }
    }

    private static void AfterCamera()
    {
        if (!WatchingCursor) return;
        try
        {
            var session = Session;
            if (session?.Host?.Complete != true || session.Solo || Live.Get(session, "self") is not CrewState self ||
                Live.Get(session, "active") is not Delegate read ||
                Live.Get(read.Target, "Foreground") is not Func<bool> foreground) return;
            if (cursorFrames.Length > 128 * 1024 || beforeFrame != Time.frameCount)
            { cursorFault = true; return; }
            var mouse = Mouse.current;
            var delta = mouse?.delta?.ReadValue() ?? Vector2.zero;
            cursorFrames.Append(JsonSerializer.Serialize(new {
                frame = beforeFrame, pid = Environment.ProcessId, host = session.Host.Bus.Current.IsHost,
                mode = self.Mode.ToString(), scripted = session.Scripted, focus = Application.isFocused && foreground(),
                paused = session.Paused, eye = session.FirstPerson, reticle = session.ShowCrosshair,
                owned = Live.Get(Runtime(session), "cursor") != null,
                mouse = mouse != null && mouse.added && mouse.enabled, moved = delta.x != 0 || delta.y != 0,
                page = session.Picker.Page.ToString(), before, after = PointerState()
            })).Append('\n');
        }
        catch { cursorFault = true; }
    }

    internal static string CursorFrames()
    {
        if (cursorFault) throw new InvalidOperationException("Foreground cursor probe lost an observation.");
        if (cursorFrames.Length == 0) return null;
        var rows = cursorFrames.ToString();
        cursorFrames.Clear();
        return rows;
    }

    internal static object Sample(FusionPlayer local)
    {
        if (local?.Object == null || !local.Object.IsValid || !local.Object.HasInputAuthority) return null;
        var session = Session;
        if (session?.Host?.Complete != true || Live.Get(session, "self") is not CrewState state ||
            state.Home.NetworkId != local.Object.Id.Raw) return null;
        return Read(session, state);
    }

    private static Reading? Read(GameSession session, CrewState state, Vector3? target = null)
    {
        var truck = state.Mode == Mode.Walking ? state.Home : state.Current;
        var car = session.Host.Bus.FindTruck(truck) as VehicleBase;
        var camera = Camera.main;
        var player = car?.CachedFusionPlayer;
        if (camera == null || player?.Object == null || !player.Object.IsValid || player.Object.Id.Raw != truck.NetworkId ||
            car.cachedRigidbody == null)
            return null;
        var runtime = Runtime(session);
        var native = Live.Get(Live.Get(runtime, "controller"), "Value") as VehicleCameraController;
        var mount = Live.Get(runtime, "mount");
        var walk = Live.Get(runtime, "walk");
        var look = state.Mode == Mode.Walking ? walk : Live.Get(mount, "Look");
        var anchor = Live.Get(mount, "Anchor") as VehicleCameraAnchor;
        var root = car.transform;
        bool hood = Live.Get(mount, "Hood") is true;
        if (hood && (anchor == null || anchor.View != VehicleCameraView.Hood || !anchor.transform.IsChildOf(root)))
            return null;
        var from = camera.transform.position;
        var ray = camera.transform.forward;
        var aim = state.Mode == Mode.Walking ? ray : root.InverseTransformDirection(ray);
        var origin = anchor == null ? root.position : anchor.transform.position;
        const int mask = ~(1 << 2);
        const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
        bool ground = Physics.Raycast(from, ray, out var hit, 6, mask, ignore) &&
            hit.collider != null && !hit.collider.transform.IsChildOf(root) && hit.normal.y > .35f &&
            (Layers.TerrainLayerMask & (1 << hit.collider.gameObject.layer)) != 0;
        bool clear = true, wall = false;
        foreach (var item in Physics.OverlapSphere(from, .075f, mask, ignore))
            if (item != null && !item.transform.IsChildOf(root)) { clear = false; break; }
        if (anchor != null && state.Seat is >= 0 and <= 3)
        {
            var side = root.right * ViewAim.CabinSide(state.Seat);
            int count = Physics.SphereCastNonAlloc(origin, .18f, side, sideHits, 1.8f, mask, ignore);
            if (count >= sideHits.Length) return null;
            for (int i=0;i<count;i++)
            {
                var obstacle=sideHits[i];
                if (obstacle.collider != null && !obstacle.collider.transform.IsChildOf(root) &&
                    MathF.Abs(obstacle.normal.y) < .55f) { wall = true; break; }
            }
        }
        var eye = Live.Get(runtime, "eye") is Vec p ? new Vector3(p.X, p.Y, p.Z) : from;
        if (state.Mode == Mode.Walking && Live.Get(walk, "FirstPerson") is true && ray.y < 0)
        {
            // Measure the residual from the intended look-down eye, using the
            // rendered ray and an independent sweep rather than mod telemetry.
            float pitch = -MathF.Asin(Math.Clamp(ray.y, -1, 1)) * (180 / MathF.PI);
            float shift = FirstPersonEye.Forward(pitch);
            var forward = new Vector3(ray.x, 0, ray.z).normalized;
            if (shift > 0 && Physics.SphereCast(eye, .075f, forward, out var stop, shift, mask, ignore))
                shift = Math.Clamp(stop.distance - .025f, 0, shift);
            eye += forward * shift;
        }
        var motor = Live.Get(session.Host.Module<WalkerModule>(), "motor");
        var delta = Mouse.current?.delta?.ReadValue() ?? Vector2.zero;
        var keys = Keyboard.current;
        const float deg = 180 / MathF.PI;
        return new Reading(Time.frameCount, Environment.TickCount64, state.Mode.ToString(), state.Seat,
            truck.NetworkId, truck.Generation, native?.SelectedView.ToString(), native?.LiveView.ToString(),
            hood, state.Mode == Mode.Walking && Live.Get(walk, "FirstPerson") is true,
            Live.Get(look, "Yaw") as float? ?? 0, Live.Get(look, "Pitch") as float? ?? 0,
            camera.transform.eulerAngles.y, Live.Get(motor, "Pose") is HillCrew.V1.Pose pose ? pose.Yaw : 0,
            MathF.Atan2(aim.x, aim.z) * deg, -MathF.Asin(Math.Clamp(aim.y, -1, 1)) * deg,
            Mathf.DeltaAngle(0, camera.transform.eulerAngles.z), state.Mode == Mode.Walking ? Vector3.Distance(eye, from) : 0,
            camera.fieldOfView, camera.nearClipPlane, At(root.InverseTransformPoint(from)),
            At(root.InverseTransformPoint(origin)), At(ground ? root.InverseTransformPoint(hit.point) : Vector3.zero),
            ground, clear, wall, car.cachedRigidbody.linearVelocity.magnitude, player.lastConfirmedInput.Steering,
            Vector3.Angle(Vector3.up, root.up), delta.x, delta.y, keys?.wKey?.isPressed == true,
            keys?.aKey?.isPressed == true, keys?.sKey?.isPressed == true, keys?.dKey?.isPressed == true,
            target.HasValue ? Vector3.Angle(ray, target.Value - from) : -1,
            state.Mode==Mode.Driving ? SwimWitness.Released(keys,delta) : null);
    }

    private sealed class Capture
    {
        internal readonly string file, step;
        private readonly GameSession session;
        private readonly CrewState state;
        private readonly Vector3? target;
        private readonly IDisposable observer;
        private readonly StringBuilder trace = new();
        private readonly long started = Environment.TickCount64;
        private readonly ViewAim.MouseStart mouseStart = new();
        private long settled;
        private int lastFrame = -1, sentFrame = -10;
        private bool done;

        internal Capture(string file, string step, Vector3? target)
        {
            this.file = file;
            this.step = step;
            this.target = target;
            session = Session;
            if (session?.Host?.Complete != true || session.Paused || Live.Get(session, "self") is not CrewState local ||
                (local.Mode == Mode.Walking) != (step is "Eye" or "Follow" or "Walking" or "Aim") ||
                (step == "Driver" && local.Mode != Mode.Driving)) throw new InvalidOperationException("seat");
            state = local;
            observer = session.Host.Bus.On<RenderView>(_ => Observe());
        }

        internal void Update(bool allowed)
        {
            if (!allowed || Session != session || session.Host?.Complete != true ||
                Live.Get(session, "self") is not CrewState s || s.Home != state.Home || s.Seat != state.Seat ||
                s.Current != state.Current || s.Mode != state.Mode || session.Paused ||
                Environment.TickCount64 - started > 11000) Finish("interrupted");
        }

        private bool Aim(Reading value)
        {
            if (step is not ("Side" or "Ground" or "Return" or "Aim")) return true;
            if (step == "Aim" ? !value.first : !value.hood) throw new InvalidOperationException("mode");
            var mouse = Mouse.current;
            bool present = mouse != null && mouse.added && mouse.enabled;
            bool pressed = present && (mouse.leftButton?.isPressed == true || mouse.rightButton?.isPressed == true);
            bool available = present && mouse.leftButton != null && mouse.rightButton != null && mouse.delta != null;
            if (!mouseStart.Ready(step == "Aim", value.ms - started, available, pressed)) return false;
            float yaw, pitch, rate, horizontal = 0;
            if (target.HasValue)
            {
                var to = target.Value - Camera.main.transform.position;
                horizontal = MathF.Sqrt(to.x*to.x + to.z*to.z);
                if (to.sqrMagnitude < .0009f) throw new InvalidOperationException("target");
                yaw = MathF.Atan2(to.x, to.z) * (180 / MathF.PI);
                pitch = -MathF.Asin(Math.Clamp(to.normalized.y, -1, 1)) * (180 / MathF.PI);
                if (pitch is < -82 or > 85) throw new InvalidOperationException("pitch");
                var walk = Live.Get(Runtime(session), "walk");
                rate = Live.Get(walk?.GetType(), "DegreesPerPixel") as float? ?? 0;
            }
            else
            {
                yaw = (step switch { "Side" => 172, "Ground" => 134, _ => 0 }) * ViewAim.CabinSide(state.Seat);
                pitch = step switch { "Side" => 5, "Ground" => 83, _ => 0 };
                var look = Live.Get(Live.Get(Runtime(session), "mount"), "Look");
                rate = Live.Get(look, "sensitivity") as float? ?? 0;
            }
            float x = ViewAim.YawDelta(value.lookYaw, yaw, mounted: !target.HasValue);
            float y = value.lookPitch - pitch;
            if (MathF.Abs(x) < .25f && MathF.Abs(y) < .25f) return true;
            if (target.HasValue) x=ViewAim.WalkingTurn(x,horizontal,FirstPersonEye.Forward(value.lookPitch));
            if (value.frame - sentFrame >= 2)
            {
                if (!float.IsFinite(rate) || rate is < .08f or > .35f)
                    throw new InvalidOperationException("sensitivity");
                var motion = Vector2.ClampMagnitude(new Vector2(x / rate, y / rate), 95);
                try { InputControlExtensions.QueueValueChange<Vector2>(mouse.delta, motion, -1d); }
                catch (InvalidOperationException e) { throw new InvalidOperationException("mouse-queue", e); }
                sentFrame = value.frame;
            }
            return false;
        }

        private void Observe()
        {
            if (done || lastFrame == Time.frameCount) return;
            try
            {
                if (Session != session || session.Paused) { Finish("paused"); return; }
                if (Read(session, state, target) is not Reading value) { Finish("unavailable"); return; }
                lastFrame = value.frame;
                trace.AppendLine(JsonSerializer.Serialize(value));
                if (!Aim(value)) { settled = 0; return; }
                if (settled == 0) settled = value.ms;
                // Outlast the measured 400 ms native recenter delay. Give the walk
                // route a full five-second interval of direction changes.
                if (value.ms - settled < (step switch { "Walking" => 5250, "Forward" => 2000, _ => 900 })) return;
                ScreenCapture.CaptureScreenshot(file + ".png");
                if (step == "Aim" && RoofTrial.ModeName == "Swim" && !SwimTrial.FarEnabled)
                    SwimWitness.Observe(file,session,state,value.frame,value.ms);
                Finish(null);
            }
            catch (InvalidOperationException e) when (e.Message is "mouse-held" or "mouse-lost" or
                "mouse-unavailable" or "mouse-timeout" or "mouse-queue" or "target" or "mode" or "pitch" or "sensitivity")
            { Finish("aim-" + e.Message); }
            catch (Exception error) { Finish(error.GetBaseException().GetType().Name); }
        }

        private void Finish(string error)
        {
            if (done) return;
            done = true;
            observer.Dispose();
            current = null;
            File.WriteAllText(file + ".ndjson", trace.ToString());
            File.WriteAllText(file + ".done", error ?? "captured");
        }
    }

    // Only a supervised Controls run can ask for a screenshot. Record the last
    // completed paint rather than recomputing projection or simulating input.
    private static readonly ViewPickerFrames ringFrames = new();
    internal static object Rings(GameSession session)
    {
        var result = new List<object>();
        if (Live.Get(session, "Painted") is not System.Collections.IEnumerable paint) return result;
        foreach (var entry in paint)
        {
            if (Live.Get(entry, "Point") is not Intent p || Live.Get(entry, "Screen") is not Vec s) continue;
            result.Add(new
            {
                kind = p.Kind.ToString(), truck = p.Truck.NetworkId, generation = p.Truck.Generation,
                socket = p.Target.Socket, type = p.Target.Kind.ToString(), objectId = p.Target.ObjectId,
                destination = p.Target.Destination.NetworkId, destinationGeneration = p.Target.Destination.Generation,
                destinationSocket = p.Target.DestinationSocket, x = s.X, y = s.Y, depth = s.Z,
                world = new { x = p.Target.World.X, y = p.Target.World.Y, z = p.Target.World.Z },
                style = Live.Get(entry, "Style")?.ToString(), textured = Live.Get(entry, "Textured") is true
            });
        }
        return result;
    }

    private static void WatchRings(string request)
    {
        var session = Session;
        if (session is not { Scripted:true, Paused:false, ShowCrosshair:true } || session.Picker.Open ||
            Live.Get(session, "Painted") is not System.Collections.IList { Count:>0 } painted) return;
        string frame = session.Offered is Intent offer && offer.Kind is ActionKind.TakeHook or ActionKind.Clip ?
            offer.Kind.ToString() : Live.Get(painted[0], "Point") is Intent { Kind: ActionKind.Clip } ? "Carrying" : "Approach";
        ringFrames.ObserveRings(request, frame, ScreenCapture.CaptureScreenshot);
    }

    private static Capture current;
    private static readonly ViewPickerFrames pickerFrames = new();
    private static CrewHost pickerHost;
    private static IDisposable pickerObserver;

    private static void WatchPicker(string request, bool allowed)
    {
        var session = allowed && !(pickerFrames.Complete && pickerFrames.WheelComplete) ? Session : null;
        var host = session is { Scripted: true, Host.Complete: true } ? session.Host : null;
        if (host == pickerHost) return;
        pickerObserver?.Dispose();
        pickerFrames.CloseWheel();
        pickerHost = host;
        // Observe the page rendered after input handling, never hold a key or wait
        // for a capture before allowing the next picker action.
        pickerObserver = host?.Bus.On<RenderView>(_ =>
        {
            var picker = session.Picker;
            bool eligible=picker.Open && current==null && !session.Paused && session.Scripted && session.Host==host &&
                Live.Get(session, "self") is CrewState { Mode: Mode.Walking };
            if (eligible && picker.Page==PickerPage.Radial)
            {
                pickerFrames.Wheel(request,Environment.TickCount64,picker.Sector==WheelItem.Neutral,
                    NavigationTrial.Observed(session,picker.Sector),file=>
                    {
                        ScreenCapture.CaptureScreenshot(file);
                        if (!file.EndsWith(".picker.Radial.png",StringComparison.Ordinal))
                            WheelLayers.Save(Live.Get(Live.Get(session,"installed"),"menu") as Il2Cpp.RadialMenu,
                                picker.Sector.ToString(),file);
                    });
                return;
            }
            pickerFrames.CloseWheel();
            if (!eligible || !session.ShowCrosshair || picker.Index<0) return;
            pickerFrames.Observe(request, picker.Page.ToString(), ScreenCapture.CaptureScreenshot);
        });
    }

    internal static void Tick(string request, bool allowed)
    {
        // Unity services one screenshot request per frame here. The
        // parked rain comparison already takes the required exterior
        // views. A generic Third shot once displaced the first damp coat.
        if (!WeatherPair.Rain)
        {
            WatchPicker(request, allowed);
            HandsTrial.Capture(request, allowed ? Session : null);
            if (allowed) CharacterTrial.Capture(request, Session);
            if (allowed && current == null) WatchRings(request);
        }
        if (current != null) { current.Update(allowed); return; }
        if (!File.Exists(request)) return;
        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(request);
        var command = File.ReadAllText(request).Trim().Split(' ');
        File.Delete(request);
        if (command.Length < 2 || !Guid.TryParseExact(command[1], "N", out var id)) return;
        string file = request + "." + id.ToString("N");
        if (!allowed || age.TotalSeconds is < 0 or > 3 ||
            command.Length != (command[0] == "Aim" ? 5 : 2) ||
            command[0] is not ("Driver" or "Eye" or "Follow" or "Walking" or "Forward" or "Side" or "Ground" or "Return" or "Aim"))
        {
            File.WriteAllText(file + ".done", "rejected");
            return;
        }
        static float Number(string text)
        {
            float v = float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            return MathF.Abs(v) <= 1000000 ? v : throw new ArgumentOutOfRangeException();
        }
        try
        {
            Vector3? target = command.Length == 5 ?
                new Vector3(Number(command[2]), Number(command[3]), Number(command[4])) : null;
            current = new Capture(file, command[0], target);
        }
        catch (Exception e) { File.WriteAllText(file + ".done", e.GetBaseException().GetType().Name); }
    }
}
