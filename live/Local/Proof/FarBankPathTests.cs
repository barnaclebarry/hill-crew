using System;

namespace HillCrew.Local;

public static class FarBankPathTests
{
    public static int Check()
    {
        int n=0;
        void Require(bool value)
        {
            if (!value) throw new InvalidOperationException("Far shore case "+n);
            n++;
        }
        static FarBankPath.Cell Shelf(float x)
        {
            float bed=.36f*x-5.1f;
            return new(MathF.Max(-1.35f,bed),MathF.Max(0,-bed),true,bed<=-3.08f);
        }
        FarBankPath Search(Func<float,float,FarBankPath.Cell> probe)
        {
            var fan=new FarBankPath(0);
            int limit=3*FarBankPath.Count*FarBankPath.Steps;
            while (!fan.Done && --limit>=0) fan.Step(probe);
            Require(fan.Done && fan.Sector==29 && fan.Samples<=17400);
            int count=fan.Samples;
            fan.Step((_,_)=>throw new InvalidOperationException());
            Require(fan.Samples==count);
            return fan;
        }
        var straight=Search((x,z)=>Shelf(x));
        Require(straight.Best is { Heading:0,Distance: >15,Open:>=10,Wade:>=2 });
        foreach(int sign in new[]{-1,1})
        {
            // A single radial survey misses a usable bank 35 degrees away.
            var bend=Search((x,z)=>x>4 && z*sign<.64f*x ? default : Shelf(x));
            Require(bend.Best.HasValue && sign*bend.Best.Value.Heading>=35 && bend.Blocked>0);
        }
        // Center line alone is insufficient when either shoulder is blocked.
        var thin=Search((x,z)=>MathF.Abs(z)<.24f ? Shelf(x) : default);
        Require(thin.Best==null && thin.NoWidth>0);
        foreach(int kind in new[]{0,1,2,3,4,5,6,7,8})
        {
            var invalid=Search((x,z)=>kind switch
            {
                0=>new(-1.35f,5,true,true),
                1=>new(0,0,true),
                2=>new(-1.35f,2,true,false),
                3=>x>11 ? new(.12f,0,true) : Shelf(x),
                4=>x>11 && x<12 ? new(-1.35f,4,true,true) : Shelf(x),
                5=>x>13 ? default : Shelf(x),
                6=>x>8 ? new(float.NaN,0,true) : Shelf(x),
                7=>Shelf(x) with {Open=false},
                _=>x>14 ? new(.01f,0,true) : Shelf(x)
            });
            Require(invalid.Best==null);
        }
        return n;
    }
}
