namespace HillCrew.Local;

// Shared with the synthetic field tests, without loading Unity or reading input.
public static class ViewAim
{
    // The hood has mechanical stops. A turn across the wrap boundary would
    // keep pushing into the inward stop instead of crossing the windscreen.
    public static float YawDelta(float current, float target, bool mounted) =>
        mounted ? target - current : System.MathF.IEEERemainder(target - current, 360);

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
