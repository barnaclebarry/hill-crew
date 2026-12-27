namespace HillCrew.Local;

// Shared with the synthetic field tests, without loading Unity or reading input.
public static class ViewAim
{
    // The hood has mechanical stops. A turn across the wrap boundary would
    // keep pushing into the inward stop instead of crossing the windscreen.
    public static float YawDelta(float current, float target, bool mounted) =>
        mounted ? target - current : System.MathF.IEEERemainder(target - current, 360);
}
