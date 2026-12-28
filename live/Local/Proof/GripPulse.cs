namespace HillCrew.Local;

// Private three-player trial only. The suspension may briefly exceed the
// parked angular limit after a second player lines up. Check the current permit
// every time. Never hold an unstarted request indefinitely.
public static class GripPulse
{
    public const int WindowMs=420;
    public enum Decision { Reject, Wait, Press }

    public static Decision Read(double ageMs,bool active,bool permitted)
    {
        if (!active || !(ageMs>=0 && ageMs<WindowMs)) return Decision.Reject;
        return permitted ? Decision.Press : Decision.Wait;
    }
}
