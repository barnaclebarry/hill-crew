#nullable enable
using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Hands;

public enum Panel { Off, Ready, In, Out, Release, Stalled, Slipping, Rejected }
public enum Gesture { Idle, Hook, Drawing, Aiming, Pressing, Held, Returning, Stowing }

/// <summary>World-space IK inputs before the arm solve. Travel values are fractions of full stroke.</summary>
public readonly record struct HandPose(Vec? CarryDisplay, float Raised, Vec Center, Quaternion Rotation,
    Vec ThumbPad, Vec IndexPad, float InTravel, float OutTravel, float ReleaseTravel,
    Gesture Phase, Panel Lamp, Direction Motor);

internal static class HandSpace
{
    internal const float Stroke = .004f;
    internal static readonly Vector3 Grip = new(.040f, -.013f, .008f);
    internal static readonly Vector3 Swivel = new(0, -.013f, -.102f);
    internal static Vector3 Point(Vec p) => new(p.X, p.Y, p.Z);
    internal static Vec Game(Vector3 v) => new(v.X, v.Y, v.Z);
    internal static Vector3 Thumb(Direction button, float travel) =>
        new(button == Direction.In ? -.015f : .015f, .016f, -.021f + Stroke * travel);
    internal static Vector3 Index(float travel) => new(.016f, .004f, .022f - Stroke * travel);
}

/// <summary>Reach, press, hold and withdraw. No physical keys, network or Unity dependencies.</summary>
internal sealed class HandMotion
{
    private float raise, press, trigger;
    private Direction aimed;
    private Vector3 thumb = Rest;
    private static readonly Vector3 Rest = new(.027f, -.009f, -.028f);

    private static float Ease(float t) => t * t * (3 - 2 * t);
    private static float Toward(float value, bool on, float step) =>
        Math.Clamp(value + (on ? step : -step), 0, 1);

    internal HandPose Sample(Pose actor, float pitch, bool eye, float dt,
        bool remote, Panel lamp, Direction button, Direction motor, bool release, long now)
    {
        dt = Math.Clamp(dt, 0, .075f);
        raise = actor.Carrying ? 0 : Toward(raise, remote, dt / (remote ? .295f : .23f));
        float weight = Ease(raise);
        if (raise < .78f || !remote || release) button = Direction.Neutral;
        // Never drag a depressed finger across a second button. Unload, lift and traverse.
        if (press == 0) aimed = button;
        bool reaching = aimed != Direction.Neutral && aimed == button;
        Vector3 aim = aimed == Direction.Neutral ? Rest : HandSpace.Thumb(aimed, 0);
        if (press == 0)
        {
            Vector3 delta = aim - thumb;
            float distance = delta.Length();
            thumb += distance <= dt * .73f ? delta : delta / distance * (.73f * dt);
        }
        bool contact = reaching && Vector3.DistanceSquared(thumb, aim) < .000001f;
        press = Toward(press, contact, dt / .060f);
        trigger = Toward(trigger, remote && release && raise >= .78f, dt / .08f);
        float down = Ease(press), rear = Ease(trigger);
        if (press > 0) thumb = aim;

        // Unity's first-person camera is 1.55 m above the feet and pitches down positively.
        // Keep the grip within the arm solve even near the pitch stops.
        float angle = eye ? Math.Clamp(pitch, -82f, 82f) : 0;
        const float rad = MathF.PI / 180;
        var look = Quaternion.CreateFromYawPitchRoll(actor.Yaw * rad, angle * rad, 0);
        var eyes = HandSpace.Point(actor.Position) + Vector3.UnitY * 1.55f;
        float shorten = Math.Clamp(-angle / 70f, 0, 1);
        float pace = Math.Clamp(actor.SpeedMps / 4, 0, 1);
        float sway = (.002f + pace * .006f) * MathF.Sin((now % 10000) * MathF.PI * .0028f);
        Vector3 arm = new(.146f + sway, -.118f + sway * .7f, .368f);
        var center = eyes + Vector3.Transform(arm * (1 - shorten * .28f), look);
        var rotation = look * Quaternion.CreateFromYawPitchRoll(.33f, .29f, -.108f - 1.6f * sway);
        Vec Pad(Vector3 deck) => HandSpace.Game(center + Vector3.Transform(deck, rotation));
        Vec? display = actor.Carrying && eye ? HandSpace.Game(eyes + Vector3.Transform(
            new Vector3(.186f + sway, -.169f + sway, .468f) * (1 - shorten * .29f), look)) : null;
        var phase = actor.Carrying ? Gesture.Hook : raise == 0 ? Gesture.Idle : !remote ? Gesture.Stowing :
            raise < 1 ? Gesture.Drawing : press == 1 || trigger == 1 ? Gesture.Held :
            press > 0 || trigger > 0 ? (contact || release ? Gesture.Pressing : Gesture.Returning) :
            reaching || release ? Gesture.Aiming : Gesture.Idle;
        var index = HandSpace.Index(rear) + Vector3.UnitZ * (.006f * (1 - rear));
        return new(display, weight, HandSpace.Game(center), rotation,
            Pad(thumb + Vector3.UnitZ * (down * HandSpace.Stroke)), Pad(index),
            aimed == Direction.In ? down : 0, aimed == Direction.Out ? down : 0, rear, phase, lamp, motor);
    }
}
