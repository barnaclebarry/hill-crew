using System;

namespace HillCrew.Local;

// One measured throttle stroke and a single brake press. No velocity write.
// The first observed W took ~0.8 s to engage the stock cabin drivetrain.
// A 1550 ms pulse peaked at 2.86 m/s, below the minimum brake approach.
public sealed class ImpactPulse
{
    public const int DriveLimitMs=2250;
    public const float MinimumUp=.89f;

    // The start vector and strip distances are horizontal. Normalise
    // the live heading in the same plane, while limiting chassis tilt
    // independently to the actual surveyed strip's normal envelope.
    public static float Heading(float along,float elevation,float upright)
    {
        if (!(upright is >=MinimumUp and <=1.001f && elevation*elevation+upright*upright<=1.002f))
            return 0;
        return along/MathF.Sqrt(1-elevation*elevation);
    }
    public bool Started { get; private set; }
    public bool Coasting { get; private set; }
    public bool Braking { get; private set; }
    public bool Stopped { get; private set; }
    public bool Cut { get; private set; }
    public float Peak { get; private set; }
    public float Release { get; private set; }
    public float Distance { get; private set; }
    public long Held { get; private set; }
    public float Approach { get; private set; }
    public float Pedal { get; private set; }
    private long start,last,brake,neutral;
    private float position;

    // FieldCheck has already held W up for 80 ms and read back the actual
    // key. Keep the original deadline from throttle release, not from here.
    public void ThrottleUp(long now)
    {
        if (!Cut && Coasting && neutral==0 && now-last is >=80 and <=900)
            neutral=now;
    }
    public bool AwaitingBrake(long now) => !Cut && Coasting && neutral>0 &&
        now>=neutral && now-last<=900;

    public bool Allow(long now,bool press,bool stopping,bool fresh,float metres,float lateral,
        float heading,float speed,float forward,float pedal)
    {
        bool Stop() { Cut=true;return false; }
        if (Stopped || Cut || !fresh || now<=0 || now<last || !(speed is >=0 and <=4.25f) ||
            !(forward>=-.16f && forward<=speed+.01f) || !(Math.Abs(lateral)<=.42f && heading is >=.985f and <=1.001f) ||
            !(metres is >=-.10f and <=8.5f && pedal is >=0 and <=1) ||
            (Started && (metres<position-.05f || metres>position+.12f+(now-last)*.0043f))) return Stop();
        if (press && !stopping)
        {
            if (Started || speed>.12f || Math.Abs(metres)>.10f || pedal>.05f) return Stop();
            Started=true;
            start=now;
        }
        else if (!Started || (!press && now-last>225)) return Stop();
        if (press && stopping && !AwaitingBrake(now)) return Stop();
        last=now;
        position=metres;
        Peak=Math.Max(Peak,speed);
        if (!stopping)
        {
            if (Coasting || Braking || pedal>.05f || metres>3 || now-start>DriveLimitMs) return Stop();
            Held=now-start;
            if (speed<3.65f && metres<2.8f && Held<DriveLimitMs-70) return true;
            Release=forward;
            Distance=metres;
            Coasting=Release>=3f;
            if (!Coasting) Cut=true;
            return false;
        }
        if (press)
        {
            if (!Coasting || Braking || now-start-Held>900 || forward<3f || metres>6f) return Stop();
            Coasting=false;
            Braking=true;
            Approach=forward;
            brake=now;
        }
        if (!Braking || now-brake>=1900) return Stop();
        Pedal=Math.Max(Pedal,pedal);
        // Release before the ordinary S brake can engage reverse.
        if (forward>.38f) return true;
        Stopped=Pedal>=.45f;
        Braking=false;
        if (!Stopped) Cut=true;
        return false;
    }
}
