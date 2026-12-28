using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.V1;
using UnityEngine;

internal readonly record struct ControlEndpoint(Vec Local, Vec World, uint ObjectId);

// The two assembly contexts have separate vehicle projections. All requests
// and readbacks travel through the plugin and its serialized HillNet envelopes.
public static partial class Client
{
    private sealed class Aim : Transform { public Vector3 forward; }

    private static void SetRangeFixture(bool staticOnly)
    {
        var winch = Truck(driver).vehicleBase.winch;
        winch.MaxWinchRange = winch.MaxRopeLength = 10;
        if (staticOnly)
        {
            Il2Cpp.MapNetworkManager.Instance.PlayerRefToPortableWinchAnchorNetworkObject.Clear();
            winch.WorldAnchorPoints[0] = new();
        }
        var anchor = winch.WorldAnchorPoints[0];
        anchor.Position = new Vector3(1.1f, .95f, 10.35f);
        if (anchor.IsRigidbody)
            anchor.Collider.attachedRigidbody.position = new Vector3(1.1f, .95f - .943f, 10.35f);
    }

    private static void AimAtSocket(bool enabled)
    {
        if (!enabled) { Camera.main.transform = new Transform(); return; }
        if (!Session.Host.Module<WalkerModule>().TryGetHuman(me, out var human) || human.Seated)
            throw new InvalidOperationException("Missing walking eye position");
        var hip = human.Pieces[0].Center;
        var eye = new Vector3(hip.X, hip.Y + .65f, hip.Z);
        var to = Truck(driver).vehicleBase.winch.CarWinchPoints[0].position;
        float x = to.x-eye.x, y = to.y-eye.y, z = to.z-eye.z;
        float distance = MathF.Sqrt(x*x + y*y + z*z);
        Camera.main.transform = new Aim { position = eye, forward = new Vector3(x/distance, y/distance, z/distance) };
    }

    private static string InspectControls(string property)
    {
        var winch = Truck(driver).vehicleBase.winch;
        var menu = Session.Picker;
        var hooks = Session.Host.Module<HookModule>();
        switch (property)
        {
            case "page": return menu.Page.ToString();
            case "socket": return menu.Socket?.Truck.NetworkId.ToString();
            case "offer": return Session.Offered?.Kind.ToString();
            case "pending": return hooks.Awaiting ? "waiting" : "idle";
            case "homeClips": return Truck(3-driver).vehicleBase.winch.Clips.ToString();
            case "distanceLabel":
                if (menu.Point is not Intent current || Live.Get(Session, "feet") is not Vec feet) return "none";
                string name = current.Target.Kind == TargetKind.World ? "Anchor" : "Ground anchor";
                float distance = InteractionTarget.Distance(feet, current.Target.World);
                return GUI.Text.LastOrDefault(x => x.StartsWith(name+" ", StringComparison.Ordinal))
                    ?.Contains($"{distance:0.0} m") == true ? "ok" : "missing";
            case "cable":
                var readings = (Dictionary<Truck, WinchReadback>)Live.Get(Session, "cables");
                var line = readings.Values.Single(v => v.Truck.NetworkId == 100 + driver);
                return line.Attached ? line.Cable.ToString() : "none";
            case "endpoint":
                var point = winch.WorldAnchorPoints[0];
                var slot = winch.CarWinchPoints[0];
                var end = winch.WinchAnchorPoint;
                if (!winch.IsStaticAnchor) end = Il2Cpp.VehicleWinchSystem.ToWorld(point.Collider.attachedRigidbody, end);
                var registered = Live.StockAnchorId(point);
                if (registered == 0 || registered.HasValue == winch.IsStaticAnchor ||
                    !winch.WinchIsAttached || winch.WinchAttachPointInCar != slot.position ||
                    !Live.TryPosition(winch.WinchAttachPointInCar, out var local) ||
                    !Live.TryPosition(end, out var world) || !Live.TryPosition(point.Position, out var candidate) ||
                    InteractionTarget.Distance(world, candidate) > .002f) return "null";
                return JsonSerializer.Serialize(new ControlEndpoint(local, world, registered ?? 0));
            case "distance":
                var shown = menu.Point ?? Session.Offered;
                if (shown is not Intent { Kind: ActionKind.Clip } clip || clip.Truck.NetworkId != 100 + driver ||
                    !Session.Host.Module<WalkerModule>().TryGetHuman(me, out var operatorRig) ||
                    !Live.TryPosition(winch.CarWinchPoints[0].position, out var origin) ||
                    !Live.TryPosition(winch.WorldAnchorPoints[0].Position, out var stock) || stock != clip.Target.World ||
                    !winch.IsAnchorInRange(winch.WorldAnchorPoints[0], winch.CarWinchPoints[0].position))
                    return "missing";
                float metres = InteractionTarget.Distance(origin, stock);
                if (metres > Live.FreeWinchRange(winch)) return "outside";
                if (InteractionTarget.Distance(operatorRig.Hand, stock) <= HookPoints.HandReach) return "near";
                return metres > 9.9f ? "far" : "short";
            default: throw new ArgumentException(property);
        }
    }
}

internal static partial class Program
{
    // Separate sessions keep the legacy route and seeded stress stream intact.
    // Inspect the actual wire data and redeliver clip envelopes to both sides.
    private static void WalkingControls(int driver, bool manual, bool lateScenery = false)
    {
        int walker = 3-driver, frame = 0, before = count;
        string route = lateScenery ? "Q fixed anchor replacement" : manual ? "Q picker" : "E carry";
        string selected = (100+driver).ToString(), home = (100+walker).ToString();
        var queue = new Queue<Msg>();
        var requests = new List<Request>();
        var decisions = new List<Decision>();
        var attached = new List<WinchReadback>();
        void Send(int from, int to, string channel, string body)
        {
            if (to != 3-from) throw new Exception("Control envelope addressed to the wrong peer");
            var message = new Msg(from, to, channel, body);
            queue.Enqueue(message);
            if (channel != "HillCrew.v1") return;
            var data = Convert.FromBase64String(JsonSerializer.Deserialize<HillNetTransport.Envelope>(body).Data);
            if (!Wire.TryDecode(data, out var packet)) throw new Exception("Unrecognized control envelope");
            switch (packet.Value)
            {
                case Request r when r.Intent.Kind == ActionKind.Clip:
                    requests.Add(r);
                    queue.Enqueue(message);
                    break;
                case Decision d:
                    decisions.Add(d);
                    if (d.Request.Intent.Kind == ActionKind.Clip) queue.Enqueue(message);
                    break;
                case WinchReadback w when w.Attached && from == driver:
                    attached.Add(w);
                    break;
            }
        }
        using var one = new Instance(1, driver, (id, ch, body) => Send(1, id, ch, body));
        using var two = new Instance(2, driver, (id, ch, body) => Send(2, id, ch, body));
        var owner = driver == 1 ? one : two;
        var helper = driver == 1 ? two : one;
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception($"P{driver} {route}, frame {frame}. {name}. " +
                $"Menu {helper.Read("page")}, offer {helper.Read("offer")}, distance {helper.Read("distance")}. " +
                $"Owner {owner.Read("log")} / Walker {helper.Read("log")}");
            count++;
        }
        void Advance(int frames = 8)
        {
            while (frames-- > 0)
            {
                while (queue.TryDequeue(out var m))
                    (m.To == 1 ? one : two).Receive(m.From, m.Channel, m.Payload);
                one.Step(++frame);
                two.Step(frame);
            }
        }
        void Tap(string key)
        {
            helper.Key(key+"Key", true);
            Advance(1);
            helper.Key(key+"Key", false);
            Advance();
        }
        void Open()
        {
            owner.Key("qKey", true);
            helper.Key("qKey", true);
            Advance();
            Check(helper.Read("page") == "Radial" && owner.Read("page") == "Closed" &&
                owner.Read("axes") == "stock", "simultaneous Q stays local to the walking operator");
            helper.Key("wKey", true);
            Advance(1);
            helper.Key("wKey", false);
            owner.Key("qKey", false);
            helper.Key("qKey", false);
            Advance();
            Check(helper.Read("page") == "Sockets" && owner.Read("page") == "Closed", "release shows actual sockets");
            if (helper.Read("socket") == selected) Tap("tab");
            Check(helper.Read("socket") == home, "home socket also offered");
            Tap("tab");
            Check(helper.Read("socket") == selected, "Tab selects the borrowed socket");
            Tap("e");
            Check(helper.Read("page") == "Points" && helper.Read("distance") == "far" &&
                helper.Read("rider") == "walk", "E exposes a real stock candidate beyond hand reach");
            Check(helper.Read("distanceLabel") == "ok", "equipment label shows the distance from the walker");
        }

        if (manual)
        {
            one.Key("longRangeFixture", lateScenery);
            two.Key("longRangeFixture", lateScenery);
        }
        Advance(18);
        Tap("e");
        Check(helper.Read("rider") == "walk" && owner.Read("rider") == "walk", "plain E exits on both peers");
        if (manual)
        {
            Open();
            Tap("q");
            Check(helper.Read("page") == "Closed" && owner.Read("clip") == "0" &&
                requests.Count == 0 && !decisions.Any(d => d.Request.Intent.Kind == ActionKind.Clip),
                "Q cancel leaves no wire action or cable");
            Open();
            if (lateScenery)
            {
                // Replace the walker's pinned fixed anchor during the next native scan,
                // once on the E press and once on the timed picker refresh.
                foreach (bool confirm in new[] { true, false })
                {
                    Tap("tab");
                    helper.Key("replaceScenery", true);
                    if (confirm) Tap("e");
                    else Advance(12);
                    Check(helper.Read("page") == "Closed" && helper.Read("rider") == "walk" &&
                        helper.Read("pending") == "idle" && requests.Count == 0 && owner.Read("clip") == "0" &&
                        !decisions.Any(d => d.Request.Intent.Kind == ActionKind.Clip),
                        "a nearby fixed anchor cannot inherit a selection on " + (confirm ? "E" : "refresh"));
                    helper.Key("replaceScenery", false);
                    Open();
                }
                // Exchange the only fixed anchor on the owner after dispatch but
                // before transport delivery. The new collider is 12 cm away.
                helper.Key("eKey", true);
                Advance(1);
                owner.Key("replaceScenery", true);
                helper.Key("eKey", false);
                Advance();
                var approved = decisions.Single(d => d.Request.Intent.Kind == ActionKind.Clip);
                Check(approved.Accepted && approved.Request.Intent.Ref == 1 &&
                    approved.Request.Intent.Target.World == new Vec(1.1f,.95f,10.35f) &&
                    owner.Read("clip") == "0" && attached.Count == 0 && helper.Read("pending") == "waiting",
                    "a replacement within readback tolerance cannot take a dispatched fixed anchor's place");
                owner.Key("replaceScenery", false);
                Advance(180);
                Check(owner.Read("clip") == "0" && attached.Count == 0 && helper.Read("pending") == "idle" &&
                    owner.Read("cable") == "none" && helper.Read("cable") == "none",
                    "restoring the old position cannot replay an approved request");
                Open();
            }
        }
        else
        {
            helper.Key("lookAtHook", true);
            Advance();
            Check(helper.Read("offer") == "TakeHook", "aim selects the hook beside a door");
            Tap("e");
            helper.Key("lookAtHook", false);
            Advance();
            Check(helper.Read("rider") == "hook" && owner.Read("rider") == "hook", "physical pickup shared");
            Tap("e");
            Check(owner.Read("clip") == "0" && helper.Read("rider") == "hook", "E cannot clip a distant point");
            helper.Key("wKey", true);
            Advance(52);
            helper.Key("wKey", false);
            Advance();
            Check(helper.Read("distance") == "near", "walk the actual hand to the stock anchor");
        }
        helper.Key("eKey", true);
        Advance(20);
        helper.Key("eKey", false);
        Advance();
        var clips = decisions.Where(d => d.Request.Intent.Kind == ActionKind.Clip).ToArray();
        Check(clips.Length == (lateScenery ? 2 : 1) && clips.All(c => c.Accepted && c.Request.Sender == walker &&
            c.Request.Sequence > 0) && requests.Count == (walker == 1 ? 0 : clips.Length) &&
            (!lateScenery || clips[0].Request.Sequence < clips[1].Request.Sequence),
            "one decision per fresh press after duplicate delivery and held E");
        var intent = clips[^1].Request.Intent;
        var kind = driver == 1 || lateScenery ? TargetKind.World : TargetKind.Portable;
        var world = manual ? new Vec(1.1f,.95f,10.35f) : new Vec(1.7f,1.05f,3.3f);
        Check(intent.Truck.NetworkId == 100+driver && intent.Truck.Generation > 0 &&
            intent == new Intent(ActionKind.Clip, intent.Truck, Target: new Target(1,kind,world,kind == TargetKind.World ? 0u : 202u),
                Ref: manual ? 1u : 0u) && requests.All(r => r.Sender == walker && r.Intent == intent) &&
            decisions.Count(d => d.Request.Intent.Kind == ActionKind.TakeHook) == (manual ? 0 : 1),
            "wire preserves the selection type, socket, registered identity and world point");
        var endpoint = JsonSerializer.Deserialize<ControlEndpoint?>(owner.Read("endpoint"));
        Check(endpoint is ControlEndpoint actual && actual.Local == new Vec(1.1f,.95f,.4f) &&
            actual.ObjectId == intent.Target.ObjectId && InteractionTarget.Distance(actual.World, intent.Target.World) <= .002f &&
            owner.Read("clip") == "1" && helper.Read("clip") == "0" && owner.Read("homeClips") == "0" &&
            helper.Read("homeClips") == "0" &&
            attached.Count > 0 && attached.All(w => w.Truck == intent.Truck && w.Cable == attached[0].Cable && w.Cable != 0) &&
            owner.Read("cable") == attached[0].Cable.ToString() && helper.Read("cable") == owner.Read("cable") &&
            helper.Read("pending") == "idle" && helper.Read("rider") == "walk" && owner.Read("rider") == "walk",
            "only the chosen owner attaches and both views confirm the same cable");
        foreach (var (key, bit, starts) in new[] { ("rKey","10","1"), ("tKey","34","2") })
        {
            helper.Key(key, true);
            Advance(20);
            Check(owner.Read("bits") == bit && helper.Read("bits") == "2" && owner.Read("starts") == starts &&
                owner.Read("stroke") != "0" && owner.Read("stroke") == helper.Read("stroke") &&
                owner.Read("axes") == "stock" && helper.Read("axes") == "parked", key+" applies to the owner only");
            helper.Key(key, false);
            Advance();
            Check(owner.Read("bits") == "2" && owner.Read("stroke") == "0" && helper.Read("stroke") == "0" &&
                owner.Read("release") == "0" && helper.Read("cable") == attached[0].Cable.ToString(),
                key+" release retires motion but keeps the selected cable");
        }
        Tap("x");
        Advance(12);
        Check(owner.Read("release") == "1" && helper.Read("release") == "0" &&
            helper.Read("cable") == "none" && owner.Read("cable") == "none" && owner.Read("bits") == "2",
            "X releases once and both views become detached");
        Console.WriteLine($"PASS P{driver} driving | {route} | {count-before} linked controls checks");
    }
}
