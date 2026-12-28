using System;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.V1;

namespace HillCrew.Effects;

// Advance once for each actor pose. A state refresh changes the aim,
// never the progress of the switch. A snapshot bypasses the entire action.
internal sealed class LampMotion
{
    private bool requested, returning;
    private float height, travel;
    private Quaternion destination, from;
    private float turn = 1;
    private long last = -1;
    internal bool Powered { get; private set; }
    internal Vec Direction { get; private set; }
    internal float Raised => Smooth(height);
    internal float Press => Smooth(travel);
    internal bool Stowed => !requested && !Powered && height == 0;
    private static float Smooth(float t) => t * t * (3 - 2 * t);

    internal void Accept(LampAim aim, bool snapshot)
    {
        if (aim.On)
        {
            var ray = Skeleton.V(aim.Direction);
            if (ray.LengthSquared() is not (> .80f and < 1.20f)) return;
            var target = HumanRig.AimLamp(Vector3.Normalize(ray));
            if (!requested || snapshot)
            {
                turn = 1;
                Direction = Skeleton.Game(Vector3.Normalize(ray));
            }
            else if (target != destination)
            {
                from = HumanRig.AimLamp(Skeleton.V(Direction));
                turn = 0;
            }
            destination = target;
        }
        requested = aim.On;
        if (!snapshot) return;
        Powered = requested;
        height = Powered ? 1 : 0;
        travel = 0;
        returning = false;
    }

    // Returns one click on actual contact. A fast reversal before the pad
    // reaches the button cancels the first press without a spurious sound.
    internal bool Advance(Frame frame)
    {
        if (last == frame.NowMs) return false;
        last = frame.NowMs;
        float dt = FootMath.Delta(frame.DeltaSeconds);
        if (turn < 1)
        {
            turn = MathF.Min(1, turn + dt / .08f);
            var q = Quaternion.Slerp(from, destination, Smooth(turn));
            Direction = Skeleton.Game(Vector3.Transform(Vector3.UnitZ, q));
        }
        if (requested && height < 1)
            height = MathF.Min(1, height + dt / .215f);
        else if (returning || requested == Powered)
        {
            if (travel > 0) travel = MathF.Max(0, travel - dt / .125f);
            else if (!requested) height = MathF.Max(0, height - dt / .18f);
            if (travel == 0) returning = false;
        }
        else
        {
            travel = MathF.Min(1, travel + dt / .095f);
            if (travel == 1)
            {
                returning = true;
                Powered = requested;
                return true;
            }
        }
        return false;
    }
}
