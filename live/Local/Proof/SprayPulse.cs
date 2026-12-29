using System;

namespace HillCrew.Local;

// One short W stroke past the observer. A missed precondition or
// lapsed frame cancels the pulse and cannot become a second attempt.
public sealed class SprayPulse
{
    public bool Started { get; private set; }
    public bool Released { get; private set; }
    public bool Cut { get; private set; }
    public bool ParkRequested { get; private set; }
    private long since,last;

    // Distances to the outside of the real, tilted truck box. Keep the
    // whole capsule clear as well as each glove and boot outside its side.
    public static bool Beside(float bodyGap,float handGap,float bootGap,float closing) =>
        bodyGap>=.12f && handGap>=.14f && bootGap>=.18f && closing<=.28f &&
        float.IsFinite(bodyGap+handGap+bootGap+closing);

    // A single bound parking brake press after W is back up. Never tap
    // an already latched brake, reapply gas or switch into reverse.
    public bool Park(long now,bool press,bool fresh,bool neutral,bool latched,float forward,float speed)
    {
        if (!Started || !Released || Cut || ParkRequested || !fresh || !neutral || latched ||
            now-last is <0 or >1400 || !(forward>=.12f && speed<=3.6f && forward<=speed+.01f)) return false;
        if (press) ParkRequested=true;
        return true;
    }

    public bool Allow(long now,bool press,bool fresh,float steering,float brake,float throttle,
        float heading,float lateral,float distance,float forward,float speed)
    {
        bool Stop() { Cut=true; return false; }
        if (Released || Cut || !fresh || now<=0 || now<last || Started==press ||
            !(Math.Abs(steering)<.05f && brake is >=0 and <=.05f && throttle is >=0 and <=1) ||
            !(heading is >=.985f and <=1.001f && Math.Abs(lateral)<.32f && distance is >=-.08f and <=2.25f) ||
            !(speed is >=0 and <=3.6f && forward>=-.12f && forward<=speed+.01f)) return Stop();
        if (press)
        {
            if (speed>.12f || Math.Abs(distance)>.10f || throttle>.05f) return Stop();
            since=now;
            Started=true;
        }
        else if (now-last>225 || now-since>=1800) return Stop();
        last=now;
        // Some stock shifts use most of the initial stroke at rest.
        // For a slow start, continue to the observer's longitudinal
        // station (1.25 m) for at most 150 ms inside the time guard.
        bool approaching=now-since<1550 || now-since<1700 && distance<1.25f;
        if (approaching && distance<1.55f && speed<2.9f) return true;
        Released=true;
        return false;
    }
}
