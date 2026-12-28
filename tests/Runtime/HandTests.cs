using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HillCrew.Hands;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.V1;

internal static class HandTests
{
    public static int Run()
    {
        int checks = Geometry();
        foreach (int fps in new[] { 30, 60, 120 })
        {
            void Check(bool ok, string message)
            {
                if (!ok) throw new Exception($"Equipment at {fps} fps: {message}");
                ++checks;
            }
            var truck = new Truck(12, 4);
            var actor = new Pose(7, new(3, 6, -1), 37, 2.2f, false);
            var line = new WinchReadback(truck, 8, true, 4, 0, false, false);
            int frame = 0, intents = 0, drives = 0;
            using var bus = new CrewBus(new Frame(4, 7, true, 10000, 1f / fps));
            using var equipment = new Equipment(bus);
            using var watch = bus.On<Intent>(_ => ++intents);
            using var motors = bus.On<DriveWinch>(_ => ++drives);
            Drape(fps, Check);
            Pickup(fps, Check);
            LowHands(fps, Check);
            Strap(fps, Check);
            HandPose Step(int ms = 1, bool paused = false, float pitch = 0, int player = 7)
            {
                HandPose value = default;
                int steps = (int)Math.Ceiling(ms * fps / 1000.0);
                for (int f = 0; f < steps; ++f)
                {
                    bus.Advance(bus.Current with { NowMs = 10000 + ++frame * 1000 / fps });
                    value = equipment.Prepare(actor with { Player = player }, player == 7, pitch, paused);
                    var grip = HandSpace.Point(value.Center) + Vector3.Transform(HandSpace.Grip, value.Rotation);
                    equipment.Display(player, HandSpace.Game(grip), value.Rotation, value.ThumbPad, value.IndexPad);
                    if (value.InTravel * value.OutTravel != 0) throw new Exception("Both arrows depressed");
                    if (value.ReleaseTravel * (value.InTravel + value.OutTravel) != 0)
                        throw new Exception("Overlapping release and arrow");
                }
                return value;
            }
            void Intent(ActionKind action) => bus.Emit(new Intent(action, truck, Cable: line.Cable));
            void Decide(ActionKind action, bool accepted = true, int player = 7) =>
                bus.Emit(new Decision(new Request(4, player, 3,
                    new Intent(action, truck, Cable: action == ActionKind.Clip ? 0 : line.Cable)), accepted, ""));
            static float Gap(HandPose p, Vec finger, Vector3 target) => Vector3.Distance(
                HandSpace.Point(finger) - HandSpace.Point(p.Center), Vector3.Transform(target, p.Rotation));

            actor = actor with { Carrying = true };
            var held = Step();
            Check(held.Phase == Gesture.Hook && held.CarryDisplay != null &&
                equipment.CarryGrip(7, out _, out _), "first-person grip");
            Check(equipment.Prepare(actor, false, 0, false).CarryDisplay == null, "third-person grip is unmodified");
            Decide(ActionKind.Clip);
            Check(Step(130).Raised == 0, "clip approval alone never draws a remote");
            bus.Emit(line);
            actor = actor with { Carrying = false };
            var draw = Step(120);
            Check(draw.Raised > 0 && draw.Raised < 1 && draw.Phase == Gesture.Drawing &&
                !equipment.CarryGrip(7, out _, out _), "immediate loose line handoff and progressive draw");
            foreach (float pitch in new[] { 0f, 68f, -62f })
            {
                var pose = Step(210, pitch: pitch);
                var eye = HandSpace.Point(actor.Position) + Vector3.UnitY * 1.55f;
                var camera = Quaternion.CreateFromYawPitchRoll(actor.Yaw * MathF.PI / 180, pitch * MathF.PI / 180, 0);
                var local = Vector3.Transform(HandSpace.Point(pose.Center) - eye, Quaternion.Inverse(camera));
                Check(pose.Raised == 1 && local.Z > .24f && MathF.Abs(local.Y) + .045f < .675f * local.Z &&
                    MathF.Abs(local.X) + .045f < .85f * local.Z, "remote inside 68-degree camera");
            }
            Intent(ActionKind.ReelIn);
            var press = Step(170);
            Check(press.InTravel == 1 && press.OutTravel == 0 && press.Phase == Gesture.Held &&
                Gap(press, press.ThumbPad, HandSpace.Thumb(Direction.In, 1)) < .00001f,
                "remapped IN with physical contact");
            Check(Gap(press, press.ThumbPad, HandSpace.Thumb(Direction.In, 0) +
                  RecoveryKit.Stroke(GearPart.In, press)) < .00001f, "thumb follows actual IN mesh");
            Check(press.Lamp == Panel.Ready && press.Motor == Direction.Neutral, "no invented motor movement");
            bus.Emit(line with { LengthM = 3.5f });
            Check(Step().Lamp == Panel.In, "measured reel-in");
            bus.Emit(line with { LengthM = 3.5f, Stalled = true });
            var stalled = Step(100);
            Check(stalled.InTravel == 1 && stalled.Lamp == Panel.Stalled, "stalled cable, continued pressure");
            bus.Emit(new Input(ActionKind.ReelIn, false));
            Intent(ActionKind.PayOut);
            var transfer = Step();
            Check(transfer.InTravel < 1 && transfer.OutTravel == 0, "release precedes reversal");
            var reverse = Step(210);
            Check(reverse.OutTravel == 1 && Gap(reverse, reverse.ThumbPad, HandSpace.Thumb(Direction.Out, 1))
                < .00001f, "remapped OUT contact");
            Check(Gap(reverse, reverse.ThumbPad, HandSpace.Thumb(Direction.Out, 0) +
                  RecoveryKit.Stroke(GearPart.Out, reverse)) < .00001f, "thumb follows actual OUT mesh");
            bus.Emit(line);
            Check(Step().Lamp == Panel.Out, "measured pay-out");
            Decide(ActionKind.PayOut, false);
            var refused = Step(90);
            Check(refused.OutTravel == 0 && refused.Lamp == Panel.Rejected, "rejection");
            Intent(ActionKind.ReelIn);
            Check(Step(170).InTravel == 1, "fresh edge");
            Check(Step(275, paused: true).Raised == 0, "blur hides and releases");
            Check(Step(340).InTravel == 0, "focus never restarts a stale press");
            bus.Emit(line);
            Intent(ActionKind.Detach);
            bus.Emit(line with { Cable = 0, Attached = false });
            var release = Step(100);
            Check(release.Lamp == Panel.Release && release.ReleaseTravel == 1 &&
                Gap(release, release.IndexPad, HandSpace.Index(1)) < .00001f, "index follows quick detach");
            Check(Gap(release, release.IndexPad, HandSpace.Index(0) +
                  RecoveryKit.Stroke(GearPart.Trigger, release)) < .00001f, "index follows actual rear mesh");
            Check(Gap(release, release.ThumbPad, HandSpace.Latch(0) +
                  RecoveryKit.Stroke(GearPart.Latch, release)) < .00001f, "thumb squeezes the front release paddle");
            Check(Step(490).Raised == 0, "remote stowed");
            Check(intents == 4 && drives == 0, "animation never emits an intent or motor command");
            bus.Emit(line);
            Intent(ActionKind.ReelIn);
            Check(Step(450).InTravel == 1, "held IN before immediate detach");
            Intent(ActionKind.Detach);
            bus.Emit(line with { Cable = 0, Attached = false });
            var squeeze = Step(210);
            Check(squeeze.ReleaseTravel == 1 && squeeze.InTravel == 0 &&
                Gap(squeeze, squeeze.ThumbPad, HandSpace.Latch(1)) < .00001f &&
                Gap(squeeze, squeeze.IndexPad, HandSpace.Index(1)) < .00001f, "release moves across from IN");
            Decide(ActionKind.TakeHook);
            actor = actor with { Carrying = true };
            var swapped = Step();
            Check(swapped.Phase == Gesture.Hook && swapped.ReleaseTravel == 0 && swapped.Raised == 0,
                "fresh hook cannot inherit the old release stroke");
            actor = actor with { Carrying = false };
            Check(Step(430).Raised == 0 && drives == 0, "automatic return without a drive command");

            bus.Emit(line);
            Decide(ActionKind.PayOut, player: 9);
            Check(Step(450, player: 9).OutTravel == 1, "replicated operator on existing cable");
            bus.Emit(new Control(truck, 8, 0, 0));
            Check(Step(100, player: 9).OutTravel == 0, "expired operating stroke");
            bus.Emit(new CrewState(9, Mode.Riding, truck, truck, 1, default));
            Check(Step(player: 9).Raised == 0, "seat transition");
            bus.Emit(new CrewState(9, Mode.Walking, truck, truck, -1, default));
            Decide(ActionKind.ReelIn, player: 9);
            bus.Emit(new MemberLeft(9, truck));
            Check(Step(400, player: 9).Raised == 0, "disconnect");
            Decide(ActionKind.ReelIn, player: 9);
            bus.Emit(new TruckLost(truck));
            Check(Step(400, player: 9).Raised == 0, "vehicle despawn");
            bus.Emit(line);
            Intent(ActionKind.ReelIn);
            Check(Step(2850).Raised == 0, "silent loss of readback");
            bus.Emit(line);
            Intent(ActionKind.Detach);
            bus.Emit(new Reset(5, "travel"));
            Check(Step(480).Raised == 0, "travel drops every contact");
        }
        return checks;
    }

    private static int Geometry()
    {
        int checks = 0, count = 0;
        var palette = new HashSet<uint>();
        foreach (var part in Enum.GetValues<GearPart>())
        {
            var mesh = RecoveryKit.Create(part);
            var v = mesh.Vertices;
            var t = mesh.Triangles;
            if (t.Count == 0 || t.Count % 3 != 0 || v.Count != mesh.Tints.Count)
                throw new Exception($"Bad geometry buffers for {part}");
            count += v.Count;
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var n = Vector3.Cross(b - a, c - a);
                if (!float.IsFinite(n.LengthSquared()) || n.LengthSquared() < 1e-24f ||
                    MathF.Max(a.Length(), MathF.Max(b.Length(), c.Length())) > .2f)
                    throw new Exception($"Invalid triangle {i / 3} on {part}");
                int j = t[i];
                uint color = mesh.Tints[j];
                if (color != mesh.Tints[t[i + 1]] || color != mesh.Tints[t[i + 2]])
                    throw new Exception($"Atlas UV bleed on {part}");
                palette.Add(color);
            }
            ++checks;
        }
        if (count > 20000 || palette.Count is > 256 or < 12)
            throw new Exception("Equipment exceeds shared palette or mesh budget");
        return checks + 1 + HookProfile();
    }

    // Project the generated enamel vertices, excluding the independent
    // latch, pin, thimble and fabric. Measure the narrowest mouth between
    // the point and the shoulder, not the wider inside of the bowl.
    private static int HookProfile()
    {
        int checks=0;
        void Check(bool ok,string part)
        {
            if(!ok) throw new Exception("Clevis profile: "+part);
            ++checks;
        }
        var hook=RecoveryKit.Create(GearPart.Hook);
        var cast=hook.Vertices.Where((p,i)=>hook.Tints[i]==RecoveryKit.Forging)
            .Select(p=>1000*new Vector2(p.X,p.Y)).Distinct().ToArray();
        var height=cast.Max(p=>p.Y)-cast.Min(p=>p.Y);
        var width=cast.Max(p=>p.X)-cast.Min(p=>p.X);
        var nose=cast.Where(p=>p.X< -120 && p.Y> -84).ToArray();
        var back=cast.Where(p=>p.X> -114 && p.Y> -94 && p.Y< -41).ToArray();
        float gap=nose.Min(a=>back.Min(b=>Vector2.Distance(a,b)));
        Console.WriteLine($"Clevis body {height:F1} x {width:F1} mm, throat {gap:F1} mm, pin {RecoveryKit.PinRadius*2:F1} mm");
        Check(MathF.Abs(height-129)<1,"overall height");
        Check(MathF.Abs(width-87)<1,"forging width");
        Check(MathF.Abs(gap-29)<1,"throat");
        Check(RecoveryKit.PinRadius*2==11,"pin shaft diameter");
        var closed=1000*HandSpace.Hinge+RecoveryKit.Catch;
        Check(Vector3.Distance(closed,RecoveryKit.Nose)<2.5f,"gate meets turned-in nose");
        var opened=1000*HandSpace.Hinge+Vector3.Transform(RecoveryKit.Catch,
            HandSpace.GateRotation(default(HandPose) with {GateTravel=1}));
        Check(opened.Y<closed.Y-22 && opened.X>closed.X+18 &&
            Vector3.Distance(opened,RecoveryKit.Nose)>29,"spring opens into the bowl");
        var strap=hook.Vertices.Where((p,i)=>hook.Tints[i] is 0xE2A946 or 0x8D5631 or 0xFFEABC)
            .Select(p=>p*1000).ToArray();
        Check(strap.All(p=>Vector3.Distance(p,RecoveryKit.Pin)>30),"cloth clears pin");
        Check(strap.Any(p=>p.X< -85 && p.Y< -82 && MathF.Abs(p.Z)<2) &&
            strap.Any(p=>p.X< -67 && p.Z< -14) && strap.Any(p=>p.X< -67 && p.Z>14),
            "pull loop wraps both sides of shank");
        return checks;
    }

    private static void Drape(int fps, Action<bool, string> check)
    {
        var source = new HookSocket(new Truck(7, 3), 1, new(0, .55f, 0), 18);
        var hand = new Hand(8, new(4, 1.2f, 0));
        var hint = new HookLine(hand, source, default, HookProblem.NoAnchor);
        var eye = new Vec(3.95f, 1.16f, .07f);
        var points = new Vec[CableDrape.Count];
        var drape = new CableDrape();
        int probes = 0;
        float? Floor(Vec p) { ++probes; return p.X > 1.6f && p.X < 2.4f ? .70f : null; }
        drape.Update(hint, eye, 0, points, Floor);
        check(points[0] == source.World && points[^1] == eye && hint.Hand == hand, "true pin and independent display end");
        check(points[6].Y > .70f && drape.Supported > 0 && drape.Sag > .05f, "slack settles on a shelf");
        drape.Update(hint, eye, 0, points, Floor);
        check(probes == CableDrape.Count - 2, "repeat preview reuses samples within a frame");
        var moved = eye with { Z = 1.07f };
        drape.Update(hint, moved, 1000 / fps, points, Floor);
        check(points[^1] == moved && points[6].Z < moved.Z / 2 - .05f, "middle has inertia while pins follow");
        for (int frame = 2; frame <= fps; ++frame)
            drape.Update(hint, moved, frame * 1000 / fps, points, Floor);
        check(MathF.Abs(points[6].Z - moved.Z / 2) < .005f, "motion damps at rest");
        check(probes < 220, "stationary support queries are amortized");
        drape.Update(hint, new(18, .55f, 0), 1100, points, null);
        check(drape.Sag < .001f && points[6] == new Vec(9, .55f, 0), "no slack beyond native range");
    }

    private static void Strap(int fps, Action<bool, string> check)
    {
        var motion = new HandMotion();
        var source = new HookSocket(new Truck(13, 1), 1, new(-.5f, .68f, 1), 10);
        var drape = new CableDrape();
        var cable = new Vec[CableDrape.Count];
        float first = 0, last = 0, opened = 0, drift = 0;
        bool continuous = true, returned = false;
        for (int i = 0; i < fps; i++)
        {
            float t = i / (float)fps;
            var actor = new Pose(3, new(t, 0, 0), 180 * t, 1.25f, true) { Crouched = t > .4f };
            var p = motion.Sample(actor, 85 * t, true, 1f / fps, false, Panel.Off,
                Direction.Neutral, Direction.Neutral, false, 1000 * i / fps, nearAnchor: t is > .25f and < .65f);
            if (i == 0) first = p.Swing;
            last = p.Swing;
            opened = MathF.Max(opened, p.GateTravel);
            returned |= opened == 1 && p.GateTravel == 0;
            var glove = Quaternion.CreateFromYawPitchRoll(t * MathF.PI, t * 1.48f, .09f);
            var rotation = HandSpace.HookRotation(glove, p);
            var point = p.CarryDisplay.Value;
            var eye = HandSpace.Game(HandSpace.Point(point) + Vector3.Transform(HandSpace.Swivel, rotation));
            var hint = new HookLine(new Hand(actor.Player, point), source, default, HookProblem.NoAnchor);
            drape.Update(hint, eye, i * 1000 / fps, cable, null);
            continuous &= cable[0] == source.World && cable[^1] == eye && p.Raised == 0;
            var expected = HandSpace.Point(point) + Vector3.Transform(new Vector3(-.168f, -.019f, 0), rotation);
            drift = MathF.Max(drift, Vector3.Distance(HandSpace.Point(cable[^1]), expected));
        }
        check(continuous && drift < .00001f && first < -.07f && MathF.Abs(last) < .095f,
            "the hanging hook settles without leaving a gap at the rope eye");
        check(returned, "the spring gate opens fully over a valid target and returns when clear");
        motion.ReleaseHook();
        var reset = motion.Sample(new Pose(3, default, 0, 0, true), 0, true, 0, false, Panel.Off,
            Direction.Neutral, Direction.Neutral, false, 1000);
        check(reset.Swing < -.15f && reset.GateTravel == 0, "immediate re-grab starts with a fresh closed latch");
    }

    private static void LowHands(int fps, Action<bool, string> check)
    {
        var actor = new Pose(4, default, 0, 0, false);
        float dt = 1f / fps;
        foreach (bool hook in new[] { true, false })
        {
            var motion = new HandMotion();
            var reference = new HandMotion();
            var wall = new HandMotion();
            bool aligned = true;
            for (int i = 0; i < fps * 2; i++)
            {
                bool low = i >= fps / 2 && i < 3 * fps / 2;
                HandPose Sample(HandMotion device, bool crouched, float? forward = null) =>
                    device.Sample(actor with { Carrying = hook, Crouched = crouched }, 85, true, dt,
                        !hook, Panel.In, Direction.In, Direction.In, false, i * 1000 / fps, forward);
                static Vector3 Point(HandPose p) => HandSpace.Point(p.CarryDisplay ?? p.Center);
                var normal = Sample(reference, false);
                var held = Sample(motion, low);
                var clipped = Sample(wall, low, .043f);
                var offset = Point(normal) - Point(held);
                var delta = Point(held) - Point(clipped);
                float phase = i < fps / 2 ? 0 : low ? Math.Min(1, (i - fps / 2 + 1) * dt / .22f)
                    : Math.Max(0, 1 - (i - 3 * fps / 2 + 1) * dt / .22f);
                aligned &= Vector3.Distance(offset, Vector3.UnitY * (.49f * phase * phase * (3 - 2 * phase))) < .0001f &&
                    Vector3.Distance(delta, Vector3.UnitZ * (.255f - .043f)) < .0001f &&
                    held.Phase == normal.Phase && held.InTravel == normal.InTravel;
            }
            check(aligned, $"low look follows eye height and collision-limited advance, hook={hook}");
        }
    }

    private static void Pickup(int fps, Action<bool, string> check)
    {
        // Rear pickup showed 9.6 / 10 m left at reach, then 9.3 m. Model a tailgate
        // within the downward probe's reach on only part of that short span.
        var socket = new HookSocket(new Truck(7, 3), 2, new(0, .54f, 0), 10);
        var eye = new Vec(.36f, .71f, .04f);
        var hint = new HookLine(new Hand(8, eye), socket, default, HookProblem.NoAnchor);
        var points = new Vec[CableDrape.Count];
        var free = new Vec[CableDrape.Count];
        var drape = new CableDrape();
        int step = 1000 / fps;
        hint.Sample(free);
        drape.Update(hint, eye, 0, points, p => p.X < .21f ? .99f : null);
        check(points.AsSpan().SequenceEqual(free) && drape.Supported == 0,
            $"vehicle above pickup cannot lift cable (first sample {points[1].Y:F3} m, free {free[1].Y:F3} m)");
        void CheckSpan(Vec end)
        {
            check(points[0] == socket.World && points[^1] == end, "both pickup pins stay exact");
            float rise = 0;
            for (int i = 1; i < points.Length - 1; ++i)
            {
                float t = i / (points.Length - 1f);
                float chord = socket.World.Y + t * (end.Y - socket.World.Y);
                rise = MathF.Max(rise, points[i].Y - chord);
            }
            check(rise <= .00001f, $"no fold above moving pins (peak rise {rise:F4} m)");
        }
        eye = new(.68f, .39f, .04f);
        drape.Update(hint, eye, step, points, null);
        CheckSpan(eye);

        // A cached ground hit can cross above the span before its timeout, even
        // when neither pin has moved far enough to force a new spatial query.
        eye = new(.4f, .54f, 0);
        var point = new { x = .2f, y = .523f, z = 0f };
        var shelf = HookRenderer.FloorHeight(new { point, rigidbody = (object)null! });
        check(shelf == point.y && HookRenderer.FloorHeight(new { point, rigidbody = new object() }) == null,
            "inside the sag the cable distinguishes static ground from a truck body");
        drape.Update(hint, eye, 500, points, p => p.X is > .17f and < .23f ? shelf : null);
        check(drape.Supported > 0 && MathF.Abs(points[6].Y - .5315f) < .00001f,
            "a low shelf still carries the loose pickup with cable clearance");
        eye = eye with { Y = .46f };
        drape.Update(hint, eye, 500 + step, points, _ => .511f);
        CheckSpan(eye);
        check(drape.Supported == 0, "lowering grip discards stale shelf and rejects higher hits");
        eye = eye with { Y = .54f };
        drape.Update(hint, eye, 500 + 2 * step, points, _ => null);
        check(drape.Supported == 0 && points[6].Y < .5195f, "raising grip cannot revive rejected contact");

        drape.Update(hint, eye, 900, points, _ => .539f);
        CheckSpan(eye);
        check(drape.Supported == points.Length - 2 && drape.Sag == 0,
            "flush ground fills the sag without lifting the cable by its radius");
    }
}
