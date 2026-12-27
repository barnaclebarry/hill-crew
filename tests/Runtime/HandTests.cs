using System;
using System.Numerics;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;

internal static class HandTests
{
    public static int Run()
    {
        int checks = 0;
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
            Check(Step(400).Raised == 0, "remote stowed");
            Check(intents == 4 && drives == 0, "animation never emits an intent or motor command");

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
}
