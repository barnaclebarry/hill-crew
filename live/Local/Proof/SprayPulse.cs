using System;

namespace HillCrew.Local;

// One short W stroke away from the observer. A missed precondition or
// lapsed frame cancels the pulse and cannot become a second attempt.
public sealed class SprayPulse
{
    public bool Started { get; private set; }
    public bool Released { get; private set; }
    public bool Cut { get; private set; }
    private long since,last;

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
        if (now-since<1550 && distance<1.55f && speed<2.9f) return true;
        Released=true;
        return false;
    }
}
