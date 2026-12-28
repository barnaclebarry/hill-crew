using System;
using System.Collections.Generic;

namespace HillCrew.Local;

// Route proposal for the supervised swimmer. At row 64 of the first cabin
// survey 24 cells were clear, but none was accessible in one forward step.
// Let the route follow the contour of the bank in either direction before
// crossing it. The motor still checks the real controls and each contact.
internal sealed class BankPath
{
    internal const float Cell=.39f;
    private const int Radius=64, Width=Radius*2+1;
    internal readonly record struct Tile(float Height,float Depth,bool Clear);
    internal readonly record struct Node(int Row,int Col,float Height);
    private readonly Tile[] grid;
    private readonly int limit;
    internal int Row {get;private set;}
    internal int Furthest {get;private set;}
    internal int Stage {get;private set;}
    internal int Clear {get;private set;}
    internal int Water {get;private set;}
    internal int Deep {get;private set;}
    internal int Reached {get;private set;}
    internal int Exits {get;private set;}
    internal int BlockedStep {get;private set;}
    internal int BlockedEntry {get;private set;}
    internal Node Frontier {get;private set;}
    internal bool Done {get;private set;}
    internal List<Node> Path {get;private set;}

    internal BankPath(float y,float distance)
    {
        limit=Math.Clamp((int)Math.Ceiling(distance/Cell)+22,20,144);
        grid=new Tile[(limit+1)*Width];
        grid[Radius]=new(y,0,true);
    }

    internal void Step(Func<float,float,Tile> sample)
    {
        if (Done) return;
        Row++;
        int span=Math.Min(Radius,Row+16);
        for(int col=Radius-span;col<=Radius+span;col++)
        {
            var t=sample(Row*Cell,(col-Radius)*Cell);
            if (!t.Clear || !float.IsFinite(t.Height+t.Depth)) continue;
            Clear++;
            if (t.Depth>.42f) Water++;
            if (t.Depth>=3.08f) Deep++;
            grid[Row*Width+col]=t;
        }
        // Stop only for a complete approach or the original finite budget.
        if (Row==limit || Deep>=6 && Row%12==0) Search();
        Done=Path!=null || Row==limit;
    }

    private static int Kind(Tile t)=>t.Depth>=1.4f ? 2 : t.Depth>.42f ? 1 : 0;
    private Node At(int i)=>new(i/Width,i%Width-Radius,grid[i].Height);

    private void Search()
    {
        int length=(Row+1)*Width;
        var cost=new float[length];
        var via=new int[length];
        var deep=new int[length];
        var q=new PriorityQueue<int,float>();
        q.Enqueue(Radius,1);
        cost[Radius]=1;
        Reached=Exits=BlockedStep=BlockedEntry=Stage=Furthest=0;
        while (q.TryDequeue(out var a,out float prior))
        {
            if (prior>cost[a]) continue;
            Reached++;
            var t=grid[a];
            var stage=Kind(t);
            Stage=Math.Max(Stage,stage);
            if (a/Width>Furthest) {Furthest=a/Width;Frontier=At(a);}
            if (deep[a]>=6)
            {
                var path=Build(a,via);
                if (path.Count<=20) {Path=path;return;}
            }
            int incoming=a-via[a];
            for(int across=-1;across<=1;across++)
            for(int advance=-1;advance<=1;advance++)
            {
                int col=a%Width+across, row=a/Width+advance;
                if (col<0 || col>=Width || row<1 || row>Row) continue;
                int b=row*Width+col;
                var to=grid[b];
                if (!to.Clear || b==a || cost[b]>0 && cost[b]<=prior) continue;
                bool diagonal=across!=0 && advance!=0;
                if (diagonal && (!grid[a+across].Clear || !grid[a+Width*advance].Clear)) continue;
                float dy=MathF.Abs(t.Height-to.Height);
                if (dy>.38f) {BlockedStep++;continue;}
                var next=Kind(to);
                if (next<stage || next>stage+1 || next==2 && stage==1 && dy>.28f)
                {BlockedEntry++;continue;}
                if (stage==1 && next==2) Exits++;
                float value=prior+(diagonal ? 1.414f : 1)+dy*2+
                    (a==Radius || b-a==incoming ? 0 : .8f);
                // Allow narrow passages, but prefer an extra cell of
                // clearance for the final keyboard turn when available.
                if (col==0 || col==Width-1 || !grid[b-1].Clear || !grid[b+1].Clear) value+=.6f;
                if (cost[b]>0 && cost[b]<=value) continue;
                cost[b]=value;
                via[b]=a;
                deep[b]=to.Depth>=3.08f ? deep[a]+1 : 0;
                q.Enqueue(b,value);
            }
        }
    }

    private List<Node> Build(int end,int[] via)
    {
        var nodes=new List<Node>();
        for(int i=end;i!=0;i=via[i]) nodes.Add(At(i));
        nodes.Reverse();
        // Collapse only a line which passes within one boot radius of
        // every measured cell, including turns that reverse along the bank.
        var result=new List<Node>();
        int start=0;
        while (start<nodes.Count-1 && result.Count<=20)
        {
            int last=nodes.Count-1;
            for(;last>start+1;last--)
            {
                var p=nodes[start];
                int dx=nodes[last].Row-p.Row,dz=nodes[last].Col-p.Col;
                float sq=dx*dx+dz*dz;
                bool clear=true;
                for(int k=start+1;k<last;k++)
                {
                    float x=nodes[k].Row-p.Row,z=nodes[k].Col-p.Col;
                    float dot=x*dx+z*dz,side=x*dz-z*dx;
                    if (dot<0 || dot>sq || side*side*Cell*Cell>.27f*.27f*sq)
                    {clear=false;break;}
                }
                if (clear) break;
            }
            result.Add(nodes[last]);
            start=last;
        }
        return result;
    }
}
