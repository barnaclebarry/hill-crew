using System;

namespace HillCrew.Local;

// One passive, capped preview of the straight chord between each pair of
// gates. No steering, guidance, confirmation or credit reads these results.
// A missing distant tile can mean it simply wasn't streamed at this point.
internal sealed class TrailForecast
{
    // Preserve the byte order of the private atlas masks.
    internal enum Surface : byte { Clear, Missing, RigidBody, Steep, Water, Blocked }
    internal readonly record struct Segment(float Distance,float ExitDegrees);
    internal readonly record struct Reading(Surface Kind,float Y);
    private readonly Segment[] segments;
    private readonly float flank;
    private readonly object[] rows;
    private readonly int[] hits=new int[6];
    private int index,row,bank,grade,probes,frames,dry;
    private float before;
    internal bool Complete=>index==segments.Length;

    internal TrailForecast(Segment[] segments,float flank)
    {
        if(segments.Length is <1 or >47 || flank is not (>=1.15f and <=1.7f))
            throw new ArgumentOutOfRangeException();
        this.segments=segments;
        this.flank=flank;
        rows=new object[segments.Length];
    }

    // Two cross sections per update, at most 2,400 individual rays total.
    internal void Sample(Func<int,float,float,Reading> read)
    {
        if(Complete) return;
        frames++;
        for(int i=0;i<2 && !Complete;i++)
        {
            var s=segments[index];
            if(s.Distance is not (>=12 and <=150) || !float.IsFinite(s.ExitDegrees))
                throw new ArgumentOutOfRangeException();
            int total=Math.Min(800/segments.Length,(int)MathF.Ceiling(s.Distance/1.5f));
            float fraction=++row/(float)total;
            Reading Cast(float side)
            {
                var sample=read(index,fraction,side);
                if(sample.Kind==Surface.Clear && !float.IsFinite(sample.Y))
                    sample=new(Surface.Missing,0);
                hits[(int)sample.Kind]++;
                probes++;
                return sample;
            }
            var a=Cast(-flank);var b=Cast(0);var c=Cast(flank);
            if(a.Kind==Surface.Clear && b.Kind==Surface.Clear && c.Kind==Surface.Clear)
            {
                dry++;
                if(MathF.Abs(a.Y-c.Y)>.41f*2*flank)bank++;
            }
            if(row>1 && b.Kind==Surface.Clear && float.IsFinite(before) &&
                MathF.Abs(b.Y-before)>.62f*s.Distance/total)grade++;
            before=b.Kind==Surface.Clear ? b.Y : float.NaN;
            if(row<total) continue;
            rows[index]=new {leg=index+1,metres=s.Distance,turn=s.ExitDegrees,total,dry,bank,grade,
                missing=hits[1],body=hits[2],steep=hits[3],wet=hits[4],blocked=hits[5]};
            index++;
            row=dry=grade=bank=0;
            Array.Clear(hits,0,hits.Length);
        }
    }

    internal object Summary()=>new {complete=Complete,flank,probes,frames,legs=rows};
}

// Read-only survey on a measured Crawl approach. The final bends go first,
// so a stopped attempt can still expose the far shore. The in-game pilot
// has no reader for these observations. Distant tiles can change on arrival.
internal sealed class TrailStripSurvey
{
    private const int Half=32, Columns=Half*2+1, Limit=16384;
    internal readonly record struct Surface(TrailForecast.Surface Kind,float Height,float Up);
    private readonly uint trail;
    private int cursor,frame=-1,probes;
    private float span;
    private Surface[] cells;
    internal int Leg {get;private set;}
    internal TrailStripSurvey(uint trail,int legs)
    {
        if(trail==0 || legs is <1 or >47) throw new ArgumentOutOfRangeException();
        this.trail=trail;
        Leg=legs;
    }

    // Six casts at most, never alongside the existing near-gate forecast.
    // Skip long frames. A partial strip is never written as a complete leg.
    internal byte[] Sample(int now,float dt,float remaining,float speed,float distance,
        Func<float,float,Surface> read)
    {
        if(Leg==0 || now<=frame || dt is not (>0 and <=.05f) ||
            !(remaining>110) || speed is not (>=.5f and <=14)) return null;
        frame=now;
        if(cells==null)
        {
            if(distance is not (>=12 and <=150)) throw new ArgumentOutOfRangeException();
            int count=(1+(int)MathF.Ceiling(distance/3.5f))*Columns;
            if(probes+count>Limit) {Leg=0;return null;}
            cells=new Surface[count];
            span=distance;
        }
        if(distance!=span) throw new InvalidOperationException();
        for(int i=0;i<6 && cursor<cells.Length;i++)
        {
            float u=(cursor/Columns)/(float)(cells.Length/Columns-1);
            float side=(cursor%Columns-Half)*TrailRoad.Spacing;
            var s=read(u,side);
            probes++;
            if(s.Kind is TrailForecast.Surface.Clear or TrailForecast.Surface.Steep)
            {
                if(!float.IsFinite(s.Height) || s.Up is not (>=-1.001f and <=1.001f) ||
                    (s.Kind==TrailForecast.Surface.Clear)!=(s.Up>=.805f))
                    s=new(TrailForecast.Surface.Missing,0,0);
            }
            else s=new(s.Kind,0,0);
            cells[cursor++]=s;
        }
        if(cursor!=cells.Length) return null;
        using var stream=new System.IO.MemoryStream(24+9*cells.Length);
        using var output=new System.IO.BinaryWriter(stream);
        output.Write(0x31584348); // HCX1. All heights relative to the preceding gate.
        output.Write(trail);
        output.Write(Leg--);
        output.Write(span);
        output.Write(TrailRoad.Spacing);
        output.Write(cells.Length/Columns);
        foreach(var sample in cells)
        {
            output.Write((byte)sample.Kind);
            output.Write(sample.Height);
            output.Write(sample.Up);
        }
        cells=null;
        cursor=0;
        return stream.ToArray();
    }
}
