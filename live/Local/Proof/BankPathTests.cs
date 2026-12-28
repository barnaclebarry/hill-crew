using System;

namespace HillCrew.Local;

public static class BankPathTests
{
    public static int Check()
    {
        int n=0;
        void Check(bool value)
        {
            if (!value) throw new InvalidOperationException("Bank path check "+n);
            n++;
        }
        foreach(int sign in new[]{-1,1})
        {
            // The live straight lines were blocked 19-21 m from the last dry
            // turn. Side passages and submerged grades below are synthetic.
            var path=new BankPath(162,32);
            while(!path.Done) path.Step((x,z)=>
            {
                float floor=162-.30f*MathF.Max(0,x-15);
                float depth=160.4f-floor;
                float feet=depth>=1.4f ? 159.05f : floor;
                return new(feet,depth,x<18 || x>21 || z*sign>=2.1f);
            });
            Check(path.Path is {Count: >1 and <=20} && path.Stage==2);
            Check(path.Path[^1].Row*BankPath.Cell>32);
            Check(path.Path.Exists(node=>node.Col*BankPath.Cell*sign>2));
            Check(path.Path.Count<=6);
            Check(path.Deep>0);
        }
        // At the measured 24.96 m frontier, a direct series of forward
        // steps ran out. This synthetic offset bank requires a lateral walk,
        // temporary retreat and a crossing beyond the old 11.7 m half-width.
        foreach(int sign in new[]{1,-1})
        {
            var around=new BankPath(162,34);
            while (!around.Done) around.Step((x,z)=>
            {
                z*=sign;
                bool wall=(z>4 && z<5 && x<21) || (z>10 && z<11 && x>18) ||
                    (x>=24 && z<15);
                float floor=162-.35f*MathF.Max(0,x-23);
                float water=160.4f-floor;
                return new(water>=1.4f ? 159.05f : floor,water,!wall);
            });
            Check(around.Path is {Count: >2 and <=20} && around.Exits>0);
            bool back=false;
            for(int i=1;i<around.Path.Count;i++)
                if(around.Path[i-1].Row>around.Path[i].Row) back=true;
            Check(back && around.Stage==2 && around.Furthest>64);
            Check(around.Path[^1].Col*sign*BankPath.Cell>=15);
        }
        foreach (int reason in new[]{0,1,2,3,4,5})
        {
            var path=new BankPath(0,25);
            while(!path.Done) path.Step((x,z)=>x<8 ? new(0,0,true) : reason switch
            {
                0=>new(0,1,true),                    // shallow only
                1=>new(0,5,true),                    // immediate abyss
                2=>new(.45f,x<10 ? 1 : 5,true),      // excessive vertical step
                3=>new(0,x<10 ? 1 : 5,false),        // no clearance
                4=>new(0,x<10 ? 1 : 2.5f,true),      // still a visible bed
                _=>new(0,x<10 ? 1 : float.NaN,true)
            });
            Check(path.Path==null && path.Row<=144);
        }
        return n;
    }
}
