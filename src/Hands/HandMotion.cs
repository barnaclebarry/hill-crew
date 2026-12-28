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
    Gesture Phase, Panel Lamp, Direction Motor)
{
    // Angular travel of the strap in the closed glove and spring latch
    // fraction. Both are visual and never participate in hit testing.
    public float Swing { get; init; } = 0;
    public float GateTravel { get; init; } = 0;
}

internal static class HandSpace
{
    internal const float Stroke = .004f;
    internal static readonly Vector3 Grip = new(.040f, -.013f, .008f);
    internal static readonly Vector3 Swivel = new(-.168f, -.019f, 0);
    internal static readonly Vector3 Hinge = new(-.086f, -.058f, 0);
    internal static Quaternion HookRotation(Quaternion grip, HandPose pose) =>
        grip * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, pose.Swing);
    internal static Quaternion GateRotation(HandPose pose) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .93f * pose.GateTravel);
    internal static Vector3 Point(Vec p) => new(p.X, p.Y, p.Z);
    internal static Vec Game(Vector3 v) => new(v.X, v.Y, v.Z);
    internal static Vector3 Thumb(Direction button, float travel) =>
        new(button == Direction.In ? -.015f : .015f, .016f, -.021f + Stroke * travel);
    internal static Vector3 Index(float travel) => new(.016f, .004f, .022f - Stroke * travel);
    internal static Vector3 Latch(float travel) => new(-.006f, -.014f, -.021f + Stroke * travel);
}

/// <summary>Reach, press, hold and withdraw. No physical keys, network or Unity dependencies.</summary>
internal sealed class HandMotion
{
    private float raise, press, trigger, stance, stanceFrom, stanceTime, gate, heldFor;
    private bool initialized, crouched, eyeMode;
    private float viewAngle, previousView, viewTime;
    private Direction aimed;
    private Vector3 thumb = Rest;
    private Vector3 destination = Rest;
    private float approach;
    private static readonly Vector3 Rest = new(.027f, -.009f, -.028f);

    private static float Ease(float t) => t * t * (3 - 2 * t);
    private static float Toward(float value, bool on, float step) =>
        Math.Clamp(value + (on ? step : -step), 0, 1);

    internal void ReleaseHook() => gate = heldFor = 0;
    internal void Stow() => raise = approach = press = trigger = gate = heldFor = 0;

    internal HandPose Sample(Pose actor, float pitch, bool eye, float dt,
        bool remote, Panel lamp, Direction button, Direction motor, bool release, long now, float? eyeAdvance = null,
        bool nearAnchor = false)
    {
        if (!initialized) { stanceTime = .22f; viewTime = .12f; }
        else if (crouched != actor.Crouched) { stanceFrom = stance; stanceTime = 0; }
        if (initialized && eyeMode != eye) { previousView = viewAngle; viewTime = 0; }
        eyeMode = eye;
        crouched = actor.Crouched;
        initialized = true;
        stanceTime = Math.Min(.22f, stanceTime + Math.Clamp(dt, 0, .1f));
        stance = stanceFrom + ((crouched ? 1 : 0) - stanceFrom) * Ease(stanceTime / .22f);
        dt = Math.Clamp(dt, 0, .075f);
        heldFor = actor.Carrying ? MathF.Min(heldFor + dt, 1) : 0;
        gate = actor.Carrying ? Toward(gate, nearAnchor, dt / (nearAnchor ? .14f : .078f)) : 0;
        raise = actor.Carrying ? 0 : Toward(raise, remote, dt / (remote ? .295f : .23f));
        if (raise == 0)
        {
            // A new hook may be picked up before the old switch finishes returning.
            // The glove has changed tools, so none of that stroke can carry over.
            aimed = Direction.Neutral;
            thumb = destination = Rest;
            press = trigger = approach = 0;
        }
        float weight = Ease(raise);
        if (raise < .78f || !remote || release) button = Direction.Neutral;
        // Never drag a depressed finger across a second button. Unload, lift and traverse.
        bool squeezing = remote && release && raise >= .78f;
        if (press == 0 && trigger == 0) aimed = button;
        bool reaching = aimed != Direction.Neutral && aimed == button;
        bool front = trigger > 0 || squeezing && press == 0;
        Vector3 aim = front ? HandSpace.Latch(0) :
            aimed == Direction.Neutral ? Rest : HandSpace.Thumb(aimed, 0);
        float lift = 0;
        if (press == 0 && trigger == 0)
        {
            Vector3 delta = aim - thumb;
            float distance = delta.Length();
            if (destination != aim) { destination = aim; approach = distance; }
            thumb += distance <= dt * .73f ? delta : delta / distance * (.73f * dt);
            // Arc over the other rubber key, then settle flush before starting the stroke.
            if (approach > .01f)
                lift = .005f * MathF.Sin(MathF.PI * Vector3.Distance(thumb, aim) / approach);
        }
        bool landed = Vector3.DistanceSquared(thumb, aim) < .00000001f;
        bool contact = reaching && landed;
        press = Toward(press, contact, dt / .060f);
        trigger = Toward(trigger, squeezing && front && landed, dt / .055f);
        float down = Ease(press), rear = Ease(trigger);
        if (press > 0 || trigger > 0) thumb = aim;

        // Pitch down positively. Use the same stance and collision-limited
        // eye as the camera, while leaving the physical reach to the rig.
        float angle = eye ? Math.Clamp(pitch, -82f, 85f) : 0;
        viewTime = Math.Min(.12f, viewTime + dt);
        viewAngle = previousView + (angle - previousView) * Ease(viewTime / .12f);
        // The rig blends the carried hook separately. The remote and all
        // its fingertips move as a unit about the eye through a B toggle.
        if (!actor.Carrying) angle = viewAngle;
        const float rad = MathF.PI / 180;
        var look = Quaternion.CreateFromYawPitchRoll(actor.Yaw * rad, angle * rad, 0);
        float desired = FirstPersonEye.Forward(angle);
        float advance = eyeAdvance is float z && float.IsFinite(z) ? Math.Clamp(z, 0, desired) : desired;
        var eyes = HandSpace.Point(actor.Position) + Vector3.UnitY * (1.55f - .49f * stance) +
            Vector3.Transform(new Vector3(0, 0, advance), Quaternion.CreateFromAxisAngle(Vector3.UnitY, actor.Yaw * rad));
        float shorten = Math.Clamp(-angle / 70f, 0, 1);
        float pace = Math.Clamp(actor.SpeedMps / 4, 0, 1);
        float sway = (.002f + pace * .006f) * MathF.Sin((now % 10000) * MathF.PI * .0028f);
        Vector3 arm = new(.146f + sway, -.118f + sway * .7f - .002f * rear, .368f + .002f * down);
        var center = eyes + Vector3.Transform(arm * (1 - shorten * .28f), look);
        var rotation = look * Quaternion.CreateFromYawPitchRoll(.33f, .29f + .025f * rear,
            -.108f - 1.6f * sway + (aimed == Direction.In ? .013f : -.013f) * down);
        Vec Pad(Vector3 deck) => HandSpace.Game(center + Vector3.Transform(deck, rotation));
        Vec? display = actor.Carrying && eye ? HandSpace.Game(eyes + Vector3.Transform(
            new Vector3(.213f + sway, -.058f + sway, .465f) * (1 - shorten * .29f), look)) : null;
        var phase = actor.Carrying ? Gesture.Hook : raise == 0 ? Gesture.Idle : !remote ? Gesture.Stowing :
            raise < 1 ? Gesture.Drawing : press == 1 || trigger == 1 ? Gesture.Held :
            press > 0 || trigger > 0 ? (contact || release ? Gesture.Pressing : Gesture.Returning) :
            reaching || release ? Gesture.Aiming : Gesture.Idle;
        var index = HandSpace.Index(rear) + Vector3.UnitZ * (.006f * (1 - rear));
        return new(display, weight, HandSpace.Game(center), rotation,
            Pad(thumb + Vector3.UnitZ * ((down + rear) * HandSpace.Stroke - lift)), Pad(index),
            aimed == Direction.In ? down : 0, aimed == Direction.Out ? down : 0, rear, phase, lamp, motor)
        {
            // The weighted end trails a pickup and settles on a short strap.
            // The pivot remains centred on the folded fabric in the palm.
            Swing = actor.Carrying ? -.22f * MathF.Cos(heldFor * 18) * MathF.Exp(-6 * heldFor) +
                9 * sway + .045f * stance : 0,
            GateTravel = Ease(gate)
        };
    }
}
