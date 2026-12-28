namespace HillCrew.Local;

// Shared with the synthetic field tests, without loading Unity or reading input.
public static class ViewAim
{
    public static int CabinSide(int seat) => seat switch
    {
        0 or 2 => -1, 1 or 3 => 1,
        _ => throw new System.ArgumentOutOfRangeException(nameof(seat))
    };

    // The hood has mechanical stops. A turn across the wrap boundary would
    // keep pushing into the inward stop instead of crossing the windscreen.
    public static float YawDelta(float current, float target, bool mounted) =>
        mounted ? target - current : System.MathF.IEEERemainder(target - current, 360);

    // Turning toward a nearby sill also swings the walking eye forward around
    // the body. A full correction can overshoot on every update at steep pitch.
    // The horizontal lever ratio bounds the correction from that moving eye.
    public static float WalkingTurn(float error, float horizontal, float radius)
    {
        if (!float.IsFinite(error + horizontal + radius) || horizontal < 0 || radius < 0)
            throw new System.InvalidOperationException("target");
        if (radius == 0) return error;
        return error * System.MathF.Max(.05f, horizontal / (horizontal + radius));
    }

    // Wait only for an unavailable device before the first walking aim input.
    // Losing an acquired mouse or observing a held button ends the request.
    public sealed class MouseStart
    {
        private bool acquired, waiting;
        public bool Ready(bool aim, long ageMs, bool available, bool pressed)
        {
            if (pressed) throw new System.InvalidOperationException("mouse-held");
            if (!available && acquired) throw new System.InvalidOperationException("mouse-lost");
            if (!available && !aim) throw new System.InvalidOperationException("mouse-unavailable");
            if (!available) waiting = true;
            if (waiting && ageMs is < 0 or >= 800) throw new System.InvalidOperationException("mouse-timeout");
            if (!available) return false;
            waiting = false;
            acquired = true;
            return true;
        }
    }
}
