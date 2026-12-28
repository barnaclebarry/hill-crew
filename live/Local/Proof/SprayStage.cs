using System;

namespace HillCrew.Local;

// One optional approach while both drivers are still seated. Right steering
// may cease before throttle. Once released it can never return in this run.
public sealed class SprayStage
{
    public bool Started { get; private set; }
    public bool Right { get; private set; }
    public bool Released { get; private set; }
    public bool Cut { get; private set; }
    private long since,last;
    private long stable,lastPair;
    private float x0,y0,z0;

    public const int Rows=7,Columns=5;

    // The loaded tire travels across a strip. A single test line can
    // graze its edge. Require at least twelve adjacent dry loose samples
    // spanning .50 m across and .90 m along the projected rear path.
    public static int Patch(string grid)
    {
        if (grid==null || grid.Length!=Rows*Columns) return -1;
        foreach (char cell in grid) if ("DGMSN-".IndexOf(cell)<0) return -1;
        for(int row=0;row<=Rows-4;row++)
        for(int col=0;col<=Columns-3;col++)
        {
            int start=row*Columns+col;
            bool loose=true;
            for(int step=0;step<4;step++)
                if(grid.AsSpan(start+step*Columns,3).IndexOf('-')>=0) loose=false;
            if(loose) return start;
        }
        return -1;
    }

    // One truck can still occupy the staging scene for seconds after
    // both network identities appear. Do not capture that as a parked lane.
    public bool PairReady(long now,float x,float y,float z,float facing,float speed,float peerSpeed)
    {
        if (Started || now<=0 || !(x is >4.7f and <5.35f && MathF.Abs(y)<.7f && MathF.Abs(z)<.4f &&
            facing is >.97f and <=1.001f && speed is >=0 and <.08f && peerSpeed is >=0 and <.08f))
        {
            stable=lastPair=0;
            return false;
        }
        float dx=x-x0,dy=y-y0,dz=z-z0;
        if (stable==0 || now<lastPair || now-lastPair>225 || dx*dx+dy*dy+dz*dz>.03f*.03f)
        {
            x0=x; y0=y; z0=z;
            stable=now;
        }
        lastPair=now;
        return now-stable>=500;
    }

    public bool Advance(long now,bool press,bool fresh,float steering,float brake,float throttle,
        float right,float lateral,float distance,float forward,float speed,float gap)
    {
        bool Stop() { Right=false;Cut=true;return false; }
        if (Released || Cut || !fresh || now<=0 || now<last || Started==press ||
            !(steering is >=-.04f and <=1 && brake is >=0 and <=.05f && throttle is >=0 and <=1) ||
            !(right is >=-.035f and <=.43f && lateral is >=-.10f and <=1.3f && distance is >=-.08f and <=2.4f) ||
            !(speed is >=0 and <=3.6f && forward>=-.12f && forward<=speed+.01f && gap>.42f)) return Stop();
        if (press)
        {
            if (speed>.12f || Math.Abs(distance)>.10f || Math.Abs(steering)>.04f || throttle>.05f) return Stop();
            since=now;
            Right=Started=true;
        }
        else if (now-last>225 || now-since>=1800) return Stop();
        last=now;
        // 0.20 is sin(11.54 deg). Leave room for the steering to unwind.
        if (right>=.20f || distance>=1.16f || speed>=2.6f || now-since>=1290) Right=false;
        if (right<.37f && now-since<1550 && distance<1.58f && speed<2.90f) return true;
        Right=false;
        Released=true;
        return false;
    }
}
