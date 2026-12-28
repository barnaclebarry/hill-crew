using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Passive readings from the deployed plugin's actual skinned hand, moving mesh
// transforms and LineRenderer. No inputs, pose writes or physics changes.
internal static class HandsTrial
{
    private static object Field(object target, string name, int player) =>
        Live.Get(target, name) is IDictionary map ? map[player] : null;
    private static int Slot(string type, string field)
    {
        var t = Live.TypeOf("HillCrew.Foot." + type);
        return t == null ? -1 : Convert.ToInt32(Enum.Parse(t, field));
    }

    private static Vector3 Pad(object[] bones, int digit)
    {
        string bone = digit == 0 ? "ThumbR3" : "IndexR3";
        var tip = (Transform)bones[Slot("Joint", bone)];
        var lengths = (System.Numerics.Vector3)Live.Call(Live.TypeOf("HillCrew.Foot.Skeleton"), "Lengths", digit);
        return tip.TransformPoint(0, -lengths.Z, 0);
    }

    private static Vector3 Unity(Vec point) => new(point.X, point.Y, point.Z);
    private static Vector3 Contact(HumanRig rig, string name) =>
        Unity((Vec)Live.Get(Live.Get(rig, name), "World"));
    private static float Mm(Vector3 a, Vector3 b) => MathF.Round(Vector3.Distance(a, b) * 1000, 2);

    // Measure the rendered polyline independently of the drape solver. Good
    // endpoints and positive sag can coexist with a fold over the tailgate.
    private static float RiseMm(LineRenderer line, int knots)
    {
        if (knots != 13) return -1;
        float from = line.GetPosition(0).y, to = line.GetPosition(knots - 1).y, peak = 0;
        for (int i = 1; i < knots - 1; i++)
        {
            float chord = from + (i / (knots - 1f)) * (to - from);
            float height = line.GetPosition(i).y - chord;
            if (!float.IsFinite(height)) return -1;
            peak = MathF.Max(peak, height);
        }
        return 1000 * peak;
    }

    private static bool Drawn(Renderer render, Camera camera) => render != null &&
        render.gameObject.activeInHierarchy && render.enabled &&
        (camera.cullingMask & (1 << render.gameObject.layer)) != 0 &&
        render.sharedMaterial?.shader?.isSupported == true;

    private static Transform Key(IDictionary keys, string name)
    {
        if (keys != null)
            foreach (DictionaryEntry key in keys)
                if (key.Key.ToString() == name) return key.Value as Transform;
        return null;
    }

    internal static object Sample(GameSession session, int player)
    {
        try
        {
            var host = session?.Host;
            var camera = Camera.main;
            if (camera == null || host?.Complete != true ||
                host.Bus.GetService(typeof(Equipment)) is not Equipment equipment ||
                host.Module<WalkerModule>() is not WalkerModule walkers ||
                !walkers.TryGetHuman(player, out var rig) || rig.Seated ||
                Field(equipment, "actors", player) is not object actor ||
                Live.Get(actor, "Pose") is not HandPose pose) return null;
            bool partner = player != host.Bus.Current.Me;
            if (partner && !rig.Carrying && pose.Raised < .95f) return null;
            var model = Field(Live.Get(Live.Get(walkers, "port"), "view"), "models", player);
            if (Live.Get(model, "Bones") is not object[] bones || Live.Get(model, "Skins") is not object[] skins)
                return null;
            var wrist = (Transform)bones[Slot("Joint", "WristR")];
            var grip = (Transform)bones[Slot("Joint", "Grip")];
            var thumb = Pad(bones, 0);
            var index = Pad(bones, 1);
            var glove = skins[Slot("Garment", "Gloves")] as Renderer;
            var tool = Field(equipment, "tools", player);
            bool hook = Live.Get(tool, "Hook") is true;
            var root = Live.Get(tool, "Root") as Transform;
            bool remote = root != null && !hook;
            var mesh = root == null ? null : Live.Component(root.gameObject, typeof(MeshRenderer)) as MeshRenderer;
            var keys = Live.Get(tool, "Keys") as IDictionary;
            var pull = Key(keys, "In");
            var pay = Key(keys, "Out");
            var release = Key(keys, "Trigger");
            var latch = Key(keys, "Latch");
            var gate = Key(keys, "Gate");
            bool gateDrawn = hook && gate != null &&
                Drawn(Live.Component(gate.gameObject, typeof(MeshRenderer)) as MeshRenderer, camera);
            float hingeMm = gateDrawn ? Mm(root.TransformPoint(-.086f, -.064f, 0), gate.position) : -1;
            float gateDegrees = gateDrawn ? 2 * MathF.Atan2(MathF.Abs(gate.localRotation.z), MathF.Abs(gate.localRotation.w))
                * (180 / MathF.PI) : -1;
            // Verify the terminal splice against the pin measured on the
            // rendered hook independently of the cable's placement helper.
            var splice = hook ? root.TransformPoint(-.168f, -.019f, 0) : default;
            bool buttons = remote && pull != null && pay != null && release != null && latch != null;
            float inMm = buttons ? pull.localPosition.z * 1000 : 0;
            float outMm = buttons ? pay.localPosition.z * 1000 : 0;
            float releaseMm = buttons ? -release.localPosition.z * 1000 : 0;
            float safetyMm = buttons ? latch.localPosition.z * 1000 : 0;
            var anchor = remote ? root.TransformPoint(.040f, -.013f, .008f) : hook ? root.position : grip.position;
            var aim = buttons ? root.TransformPoint(0, .016f, -.021f) : anchor;
            var uv = camera.WorldToViewportPoint(aim);
            bool onScreen = uv.z > camera.nearClipPlane && uv.x is > .02f and < .98f && uv.y is > .02f and < .98f;
            var hooks = host.Module<HookModule>();
            var renderer = Live.Get(Live.Get(hooks, "native"), "renderer");
            var rope = Field(renderer, "ropes", player);
            var line = Live.Get(Live.Get(rope, "Line"), "Renderer") as LineRenderer;
            var drape = Live.Get(rope, "Drape");
            int knots = line != null && line.enabled ? line.positionCount : 0;
            float riseMm = knots > 0 ? RiseMm(line, knots) : 0;
            if (partner)
            {
                // Measure the observer's copy of the equipment independently.
                // The driver's own hook preview belongs to a different player.
                bool shown = onScreen && Drawn(mesh, camera) && mesh.isVisible;
                if (shown && ((hook && knots == 13 && Drawn(line, camera)) || remote))
                {
                    partnerCue = hook ? "PartnerHook" : "PartnerRemote";
                    partnerFrame = Time.frameCount;
                }
                var handle = grip.position;
                var origin = (Truck)Live.Get(actor, "Source");
                return new
                {
                    frame = Time.frameCount, owner = player, shown, tool = hook ? "Hook" : remote ? "Remote" : "None",
                    gripMm = Mm(grip.position, anchor), knots, riseMm, lineDrawn = Drawn(line, camera),
                    swivelMm = knots > 0 && hook ? Mm(line.GetPosition(knots - 1), splice) : -1,
                    gateDrawn, hingeMm, gateDegrees, gateTravel = pose.GateTravel,
                    truck = origin.NetworkId, generation = origin.Generation,
                    grip = new { x = handle.x, y = handle.y, z = handle.z },
                    inMm, outMm, releaseMm, latchMm = safetyMm
                };
            }
            var hint = hooks?.Preview;
            var source = (Truck)Live.Get(actor, "Source");
            WinchReadback read = default;
            Control control = default;
            if (Live.Get(session, "cables") is Dictionary<Truck, WinchReadback> cables)
                cables.TryGetValue(source, out read);
            if (Live.Get(session, "control") is Dictionary<Truck, Control> controls)
                controls.TryGetValue(source, out control);
            return new
            {
                owner = player, frame = Time.frameCount, ms = host.Bus.Current.NowMs,
                eye = Live.Get(model, "EyeView") is true, phase = pose.Phase.ToString(),
                tool = hook ? "Hook" : remote ? "Remote" : "None", raised = MathF.Round(pose.Raised, 3),
                glove = Drawn(glove, camera), drawn = Drawn(mesh, camera),
                visible = mesh != null && mesh.isVisible, onScreen,
                wristMm = Mm(wrist.position, Contact(rig, "RightWrist")),
                handMm = Mm(grip.position, Contact(rig, "CarryDisplay")),
                gripMm = Mm(grip.position, anchor),
                thumbMm = Mm(thumb, Contact(rig, "RightThumbPad")),
                indexMm = Mm(index, Contact(rig, "RightIndexPad")),
                keys = buttons, inMm = MathF.Round(inMm, 3), outMm = MathF.Round(outMm, 3),
                releaseMm = MathF.Round(releaseMm, 3), latchMm = MathF.Round(safetyMm, 3),
                travelErrorMm = MathF.Round(MathF.Max(
                    MathF.Max(MathF.Abs(releaseMm - 4 * pose.ReleaseTravel), MathF.Abs(safetyMm - 4 * pose.ReleaseTravel)),
                    MathF.Max(MathF.Abs(inMm - 4 * pose.InTravel), MathF.Abs(outMm - 4 * pose.OutTravel))), 3),
                contactInMm = buttons ? Mm(thumb, pull.TransformPoint(-.015f, .016f, -.021f)) : -1,
                contactOutMm = buttons ? Mm(thumb, pay.TransformPoint(.015f, .016f, -.021f)) : -1,
                contactReleaseMm = buttons ? Mm(index, release.TransformPoint(.016f, .004f, .022f)) : -1,
                contactLatchMm = buttons ? Mm(thumb, latch.TransformPoint(-.006f, -.014f, -.021f)) : -1,
                loose = knots > 0, knots, riseMm, lineDrawn = Drawn(line, camera),
                socketMm = knots > 0 && hint.HasValue && hint.Value.Hand.Player == player ?
                    Mm(line.GetPosition(0), Unity(hint.Value.Socket.World)) : -1,
                swivelMm = knots > 0 && hook ? Mm(line.GetPosition(knots - 1), splice) : -1,
                gateDrawn, hingeMm, gateDegrees, gateTravel = pose.GateTravel,
                sag = Live.Get(drape, "Sag"), supports = Live.Get(drape, "Supported"),
                truck = source.NetworkId, generation = source.Generation, cable = read.Cable,
                attached = read.Attached, length = read.LengthM, stalled = read.Stalled, slipping = read.Slipping,
                motor = pose.Motor.ToString(), lamp = pose.Lamp.ToString(),
                button = Live.Get(actor, "Button")?.ToString(),
                operating = control.Grant != 0 && control.Operator == player && control.Cable == read.Cable
            };
        }
        catch (Exception) { return null; } // Missing evidence must fail the proof, never the game session.
    }

    private static CrewHost watching;
    private static IDisposable observer;
    private static long hookStarted = -1, readyStarted = -1, squeezed = -1;
    private static readonly HashSet<string> shots = new(StringComparer.Ordinal);

    private static int partnerFrame;
    private static string partnerCue;

    private static void Save(string request, string cue)
    {
        if (cue == null || shots.Contains(cue) || Path.GetFileName(request) is not ("Host.view" or "Guest.view"))
            return;
        var dir = Path.GetDirectoryName(request);
        var watch = Path.Combine(dir, "watch");
        if (!File.Exists(Path.Combine(dir, "live")) || File.Exists(Path.Combine(dir, "stop")) ||
            !File.Exists(watch) || (DateTime.UtcNow - File.GetLastWriteTimeUtc(watch)).TotalSeconds is < 0 or > 60 ||
            File.ReadAllText(Path.Combine(dir, "mode.txt")).Trim() != "Controls") return;
        shots.Add(cue);
        var file = Path.ChangeExtension(request, ".hands." + cue + ".png");
        if (!File.Exists(file)) ScreenCapture.CaptureScreenshot(file);
    }

    // Called only by the supervised Controls runner. Queue at most nine end-of-frame
    // screenshots per role. Neither sampling nor image writes can delay a control edge.
    internal static void Capture(string request, GameSession session)
    {
        var next = session is { Scripted: true, Host.Complete: true } && shots.Count < 9 ? session.Host : null;
        if (partnerCue != null)
        {
            var cue = partnerCue;
            partnerCue = null;
            try
            {
                if (next != null && !session.Paused && !session.Picker.Open && partnerFrame == Time.frameCount)
                    Save(request, cue);
            }
            catch (Exception) { /* Optional review only. */ }
        }
        if (next == watching) return;
        observer?.Dispose();
        watching = next;
        hookStarted = readyStarted = squeezed = -1;
        observer = next?.Bus.On<RenderView>(_ =>
        {
            try
            {
                if (session.Host != next || !session.Scripted || session.Paused || session.Picker.Open ||
                    Live.Get(session, "self") is not CrewState { Mode: Mode.Walking } self ||
                    next.Bus.GetService(typeof(Equipment)) is not Equipment equipment ||
                    Live.Get(Field(equipment, "actors", self.Player), "Pose") is not HandPose pose) return;
                var view = Live.Get(Live.Get(next.Module<WalkerModule>(), "port"), "view");
                if (Live.Get(Field(view, "models", self.Player), "EyeView") is not true) return;
                if (pose.Phase != Gesture.Hook) hookStarted = -1;
                else if (hookStarted < 0) hookStarted = next.Bus.Current.NowMs;
                if (pose.Raised < .99f || pose.Phase != Gesture.Idle) readyStarted = -1;
                else if (readyStarted < 0) readyStarted = next.Bus.Current.NowMs;
                if (pose.ReleaseTravel < .98f) squeezed = -1;
                else if (squeezed < 0) squeezed = next.Bus.Current.NowMs;
                string cue = pose switch
                {
                    // Give the stock temporal image history a few frames to settle after the reach.
                    { Phase: Gesture.Hook } when next.Bus.Current.NowMs - hookStarted >= 440 => "Hook",
                    { Phase: Gesture.Drawing, Raised: > .35f and < .85f } => "Draw",
                    { Raised: >= .99f, InTravel: >= .98f } => "In",
                    { Raised: >= .99f, OutTravel: >= .98f } => "Out",
                    { Raised: >= .99f, ReleaseTravel: >= .98f } when next.Bus.Current.NowMs - squeezed >= 40 => "Release",
                    { Raised: >= .99f, Phase: Gesture.Idle } when next.Bus.Current.NowMs - readyStarted >= 150 => "Ready",
                    { Raised: 0 } when next.Module<HookModule>().Pickup.HasValue => "Pickup",
                    _ => null
                };
                Save(request, cue);
            }
            catch (Exception) { /* Optional visual review. Never touch the active game or its inputs. */ }
        });
    }
}
