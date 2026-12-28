using System;

namespace HillCrew.Local;

// An additional, explicitly selected experiment. No surface or telemetry
// value here can award a checkpoint. All limits concern this pilot only.
internal sealed class TrailCrawl
{
    internal readonly record struct Reading(int Driver,uint Truck,uint Generation,bool Authority,
        float Roll,float Pitch,float Speed,float Offset,int Loaded,bool Clear,bool Gas,bool Input,float Progress=0);
    internal readonly record struct Source(int Driver,uint Truck,uint Generation);

    private readonly Source owner;
    private int begun,completed,samples,clear,gas,input,loaded=24;
    private int rising;
    private float peakRise;
    private float high,finishedDistance;
    private int Metres=>(int)MathF.Floor(finishedDistance+high);
    // The signed drive sustained 1.55 m/s here versus 3.13 m/s on the
    // ordinary leg. Only new distance actually covered on a crawl can
    // extend its total time. Waiting and revisiting a bend earn nothing.
    internal int BonusMs=>Math.Min(600,Metres)*400;
    private string blocked="";
    private float roll,pitch,speed,drift;
    private long stopAt;
    private bool authority;
    internal bool Active {get;private set;}
    internal string Failure {get;private set;}="";

    internal TrailCrawl(Source owner)
    {
        if(owner.Driver<=0 || owner.Truck==0 || owner.Generation==0) throw new ArgumentOutOfRangeException();
        this.owner=owner;
    }

    internal const float Radius=.41f, Height=.85f, Look=2.95f;

    // A forward point projected along a pitched chassis can intersect a
    // rising road before the vehicle gets there. Only a continuous dry
    // terrain profile with an unobstructed swept bumper can replace it.
    // The guard is never moved up at the actual front of the vehicle.
    internal static bool Profile(float distance,float nearY,float farY,float hitY,float normal,
        ReadOnlySpan<float> floor)
    {
        if(distance is not (>=.4f and <=1.65f) || floor.Length!=9 || normal is not (>=.805f and <=1.001f) ||
            !float.IsFinite(nearY+farY+hitY) || MathF.Abs(floor[^1]-hitY)>.055f ||
            farY<=hitY || farY-hitY>=Height || floor[^1]-floor[0]<=0 ||
            floor[^1]-floor[0]>distance*.44f) return false;
        for(int i=0;i<floor.Length;i++)
        {
            float y=nearY+(hitY+Height-nearY)*(i/8f);
            if(!float.IsFinite(floor[i]) || y-floor[i]<=Radius ||
                i>0 && MathF.Abs(floor[i]-floor[i-1])>distance*.62f/8) return false;
        }
        return true;
    }

    internal bool Block(string at) { if(blocked=="")blocked=at; return false; }
    internal bool Rise(float rise) { rising++; peakRise=MathF.Max(peakRise,rise); return true; }

    internal void Read(Reading v,long now)
    {
        authority=v.Authority && v.Driver==owner.Driver && v.Truck==owner.Truck && v.Generation==owner.Generation;
        if(Failure!="") return;
        if(!Active) {Active=true;begun++;}
        samples++;
        if(!authority) Failure="CrawlSource";
        else if(!float.IsFinite(v.Roll+v.Pitch+v.Speed+v.Offset) || v.Speed<0 || v.Offset<0 ||
            v.Loaded is <0 or >24 || v.Progress is not (>=0 and <=200)) Failure="CrawlInvalid";
        else
        {
            if(v.Clear)clear++;
            if(v.Gas)gas++;
            if(v.Gas && v.Input && v.Speed>.1f)input++;
            loaded=Math.Min(loaded,v.Loaded);
            roll=MathF.Max(roll,MathF.Abs(v.Roll));
            pitch=MathF.Max(pitch,MathF.Abs(v.Pitch));
            speed=MathF.Max(speed,v.Speed);
            drift=MathF.Max(drift,v.Offset);
            if(!v.Clear) Failure="CrawlBlocked";
            else if(v.Loaded<3) Failure="CrawlLoad";
            else if(roll>25) Failure="CrawlRoll";
            else if(pitch>25) Failure="CrawlPitch";
            else if(speed>3.5f) Failure="CrawlSpeed";
            else if(drift>1.2f) Failure="CrawlDrift";
            else if(v.Speed>.1f) high=MathF.Max(high,v.Progress);
        }
        if(Failure!="") stopAt=now;
    }

    // Brake only on the original, forward-moving input owner. Never request
    // reverse, transfer input, keep coasting under W, or retry a lost lane.
    internal bool Braking(long now,float forward)=>Failure!="" && authority &&
        forward>1.1f && now-stopAt is >=0 and <1300;

    internal void End()
    {
        if(Active && Failure=="") {completed++;finishedDistance+=high;high=0;}
        Active=false;
    }

    // Rear-axle travel includes sideslip but excludes the sweep of the
    // nose during ordinary cornering. Correct only a downhill slide.
    // Bound the correction by the bank itself and a single probe radius
    // at the measured look distance. Never steer on a stalled turnout.
    internal static float Drift(float rightY,float lateral,float forward)
    {
        if(!float.IsFinite(rightY+lateral+forward) || forward<=0 || lateral*rightY>=0) return 0;
        float limit=MathF.Min(MathF.Abs(rightY),MathF.Atan2(Radius,Look));
        return Math.Clamp(MathF.Atan2(lateral,MathF.Max(1,forward)),-limit,limit);
    }

    internal static int Control(float error,float yaw,float velocity,float forward,float drift=0)
    {
        int keys=TrailRoad.Controls(error-drift,yaw,velocity,1.75f,false);
        float bend=MathF.Max(MathF.Abs(error),MathF.Abs(error-drift));
        if(velocity>2.25f || bend>.55f && velocity>1.5f)
            return (keys&6) | (forward>1.1f ? 8 : 0);
        return keys;
    }

    internal object Sample()=>new
    {
        driver=owner.Driver,truck=owner.Truck,generation=owner.Generation,authority,active=Active,
        begun,completed,samples,clear,gas,input,rising,peakRise,blocked,metres=Metres,minimumLoaded=samples==0 ? 0 : loaded,
        peakRoll=roll,peakPitch=pitch,peakSpeed=speed,peakDrift=drift,failure=Failure
    };
}
