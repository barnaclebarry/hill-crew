using System;

namespace HillCrew.Local;

// A bounded fan on the outgoing side of a real swim. A remote dry point
// cannot authorize movement. Screen a continuous deep, shallow and dry
// strip in three parallel lanes, with space for a real second departure.
internal sealed class FarBankPath
{
    internal readonly record struct Cell(float Y,float Depth,bool Clear,bool Open=false);
    internal readonly record struct Exit(float Ahead,float Across,float Y,float Distance,int Heading,int Open,int Wade);
    internal const int Count=29,Steps=200;
    internal const float Stride=.36f,Shoulder=.36f;
    internal Exit? Best {get; private set;}
    internal int Samples {get;private set;}
    internal int Sector {get;private set;}
    internal int Blocked {get;private set;}
    internal int Abrupt {get;private set;}
    internal int Reentered {get;private set;}
    internal int NoDry {get;private set;}
    internal int NoWidth {get;private set;}
    internal int Shallow {get;private set;}
    internal int EndedDeep {get;private set;}
    internal int Candidates {get;private set;}
    internal bool Done=>Sector>=Count;
    private readonly float water;
    private int lane,step,open,wade,dry,limit;
    private float height;
    private bool rising;
    private Exit center;

    internal FarBankPath(float surface)
    {
        if (!float.IsFinite(surface)) throw new ArgumentOutOfRangeException(nameof(surface));
        water=surface;
        Begin(0,Steps);
    }

    private void Begin(int side,int length)
    {
        height=water-1.35f;
        lane=side;limit=length;
        open=wade=dry=step=0;
        rising=false;
    }

    private void Next(bool rejected=true)
    {
        if (rejected && lane!=0) NoWidth++;
        Sector++;
        Begin(0,Steps);
    }

    private static float Score(Exit e) => e.Distance+MathF.Abs(e.Heading)*.18f;

    internal void Step(Func<float,float,Cell> sample)
    {
        if (Done) return;
        int angle=(Sector%2==0 ? -1 : 1)*((Sector+1)/2)*5;
        float theta=angle*MathF.PI/180;
        float along=MathF.Cos(theta),across=MathF.Sin(theta);
        float distance=++step*Stride;
        float x=distance*along,z=distance*across;
        var t=sample(x-lane*Shoulder*across,z+lane*Shoulder*along);
        Samples++;
        if (!t.Clear || !float.IsFinite(t.Y+t.Depth) || t.Depth<0 || t.Open && t.Depth<3.08f)
        { Blocked++;Next();return; }
        bool swimming=t.Depth>=1.40f;
        if (MathF.Abs(height-t.Y)>.25f || swimming && MathF.Abs(t.Y-water+1.35f)>.08f ||
            !swimming && (t.Depth>0 ? MathF.Abs(water-t.Depth-t.Y)>.08f : t.Y<water))
        { Abrupt++;Next();return; }
        height=t.Y;
        if (swimming && rising || dry>0 && t.Depth>0)
        { Reentered++;Next();return; }
        if (!swimming) rising=true;
        if (t.Open) open++;
        if (t.Depth is >.42f and <1.18f) wade++;
        if (t.Depth==0) dry++;
        // Leave two additional dry cells along the middle ray so an
        // oblique shoreline can still put both shoulders firmly on land.
        bool landing=dry>=(lane==0 ? 6 : 4) && height>=water+.08f;
        if (landing && (lane==0 || step==limit))
        {
            if (wade<2 || open<10 || distance<8) { Shallow++; Next();return; }
            if (lane==0)
            {
                center=new(x,z,height,distance,angle,open,wade);
                Candidates++;
                Begin(-1,step);
            }
            else if (lane<0) Begin(1,step);
            else
            {
                if (Best is not Exit prior || Score(center)<Score(prior)) Best=center;
                Next(false);
            }
        }
        else if (step>=limit)
        {
            if (!rising) EndedDeep++;
            NoDry++;Next();
        }
    }
}
