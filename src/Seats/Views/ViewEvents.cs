namespace HillCrew.Seats;

// Local only. The host resolves control remaps, focus and UI priority before Frame,
// then signals the final camera pass after the game's camera update.
public readonly record struct ViewInput(bool Focused, bool Ui, bool Toggle)
{
    public bool AllowCursor { get; init; } = true;
    public bool Picking { get; init; } = false;
    public bool Radial { get; init; } = false;
}
public readonly record struct RenderView()
{
    public bool Crouched { get; init; } = false;
    public bool BedSeated { get; init; } = false;
    // Measured at the local walker. Dry, seated and disconnected views have no plane.
    public float? Waterline { get; init; } = null;
}
public readonly record struct LocalView(float Yaw, bool FirstPerson, bool Steer, float Pitch = 0)
{
    public float? EyeAdvance { get; init; } = null;
}
