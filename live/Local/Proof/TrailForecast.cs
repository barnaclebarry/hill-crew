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
