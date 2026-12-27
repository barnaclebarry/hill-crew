using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.V1;

namespace HillCrew.Local;

// Guidance for the supervised long walk. Only reads the shipping ground port.
// Every proposed heading is still checked by Route.Probe before the key event.
internal sealed class TraversePath
{
    private const float Grid=5;
    private static readonly int[] X={0,1,1,1,0,-1,-1,-1};
    private static readonly int[] Z={1,1,0,-1,-1,-1,0,1};
    private readonly record struct Cell(int X,int Z);
    private sealed class Node
    {
        public readonly Cell Cell;
        public readonly Vec Foot;
        public readonly Node Parent;
        public readonly int Direction;
        public readonly float Cost;
        public Node(Cell cell,Vec foot,Node parent,int direction,float cost)
        {
            Cell=cell;
            Foot=foot;
            Parent=parent;
            Direction=direction;
            Cost=cost;
        }
    }
    private readonly record struct Edge(Node From,Cell Cell,int Direction,float Length);
    private readonly PriorityQueue<Edge,float> frontier=new();
    private readonly HashSet<Cell> visited=new();
    private readonly List<Vec> route=new();
    private readonly List<Vec> blocked=new();
    private readonly HashSet<(int X,int Z)> arrivals=new();
    public int Arrivals => arrivals.Count;
    private Vec start,origin;
    private float sin,cos,firstRange,target,bestGap;
    private Node farthest;
    private bool longWalk,retreating,rim,broaden;
    private float spacing;
    private long retry;
    public int Retreats { get; private set; }
    private (int X,int Z) CellAt(Vec at) =>
        ((int)MathF.Round((at.X-origin.X)/Grid),(int)MathF.Round((at.Z-origin.Z)/Grid));
    private long began,improved;
    private int cursor,tested,lastCorner;
    public bool Active { get; private set; }
    public bool Ready => cursor<route.Count;
    public float Aim { get; private set; }
    public float Bearing { get; private set; }
    public float Open { get; private set; }
    public int Detours { get; private set; }
    public int Plans { get; private set; }
    public int Edges { get; private set; }
    public int Samples { get; private set; }
    private static float Range(Vec a,Vec b) =>
        MathF.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));

    // The grid rotates with the actual WASD vectors. Adjacent centres differ
    // by one of the eight directions a keyboard can produce.
    private Vec At(Cell c) => new(start.X+spacing*(cos*c.X+sin*c.Z),start.Y,
        start.Z+spacing*(cos*c.Z-sin*c.X));

    private void Begin(Vec home,Vec p,float yaw,int goal,long now)
    {
        Active=true;
        Plans++;
        origin=home;
        start=p;
        firstRange=Range(home,p);
        // The measured 150 m cabin opening reaches the first junction
        // sooner. Explore farther only when leaving that opening.
        longWalk=goal>=1000 && firstRange>=24;
        // Resolve narrow gaps near the rim without doubling the cost of
        // the entire walk. Progress still uses the same 5 m cells.
        bool fine=longWalk && goal-firstRange<60;
        rim=goal==1000 && fine;
        // Keep the narrow approach until the closing stretch, even
        // when the previous partial plan advanced by several cells.
        bool wide=rim && broaden && goal-firstRange<24;
        spacing=fine && !wide ? Grid*.5f : Grid;
        broaden=false;
        retreating=false;
        // Avoid committing to a blind ridge on the last leg. When the
        // remaining distance is short, seek a complete way through first.
        bool finish=goal==1000 && goal-firstRange<425;
        target=longWalk ? (finish ? goal+2 : firstRange+225)
                        : MathF.Min(goal+2,firstRange+150);
        if (finish && !rim) junction??=p;
        float angle=yaw*MathF.PI/180;
        sin=MathF.Sin(angle);
        cos=MathF.Cos(angle);
        route.Clear();
        frontier.Clear();
        visited.Clear();
        cursor=tested=lastCorner=0;
        began=now;
        Open=0;
        farthest=new Node(default,p,null,-1,0);
        visited.Add(default);
        Expand(farthest);
    }

    // The straight valley ended at two obstructions at 977 and 987 m.
    // Explore both sides from the preceding fork. Keep that same reference
    // across streamed sections so the return to the fork earns no bonus.
    // This ranks alternatives only. All distances still use the truck.
    private Vec? junction;
    private float Flank(Vec q)
    {
        if (rim || junction is not Vec j) return 0;
        float side=MathF.Abs((q.X-j.X)*cos-(q.Z-j.Z)*sin);
        return 1.75f*MathF.Min(side,225);
    }

    private float Rank(Vec q) => Range(origin,q)+MathF.Max(0,Flank(q)-Flank(start));

    private void Expand(Node parent)
    {
        for (int i=0;i<8;i++)
        {
            var c=new Cell(parent.Cell.X+X[i],parent.Cell.Z+Z[i]);
            if (visited.Contains(c)) continue;
            var q=At(c);
            float length=(i&1)==0 ? spacing : spacing*1.414214f;
            float gain=Range(origin,q)-firstRange;
            float turn=parent.Direction<0 || parent.Direction==i ? 0 : .65f;
            // Favour outward travel. On long walks reward covering new
            // ground too, so a contour round a ridge beats a cloud of
            // nearly stationary probes at the apparent high-water mark.
            float seed=firstRange<24 ? -Grid*(c.X+.45f*c.Z) : 0;
            float merit=longWalk ? 1.6f*gain+.9f*MathF.Min(280,Range(start,q))+2.2f*seed
                                : 1.85f*gain+1.35f*seed;
            float priority=parent.Cost+length+turn-merit-Flank(q);
            frontier.Enqueue(new Edge(parent,c,i,length),priority);
        }
    }

    // TryFloor is the real raycast and water query, with a vertical search
    // window of +.48/-1.46 m. Centre it on the previous floor. Probe each
    // link in both slope directions so the measured trail can be retraced.
    private bool Cross(IFootGround ground,Edge edge,out Node reached)
    {
        reached=null;
        var a=edge.From.Foot;
        var dest=At(edge.Cell);
        // Two projected finishes hit clearance at 987 m. Near the end
        // of the kilometre, use half a capsule radius between samples
        // to catch narrow obstructions between ordinary probes.
        bool close=rim && target-Range(origin,a)<24;
        float stride=close ? ExitSolver.Radius*.5f : .78f;
        int count=(int)MathF.Ceiling(edge.Length/stride);
        float step=edge.Length/count,cost=edge.Length;
        // The last ridge can exceed 36 degrees even on a walkable floor.
        // Keep the native slope and capsule tests on every sample.
        float grade=spacing<Grid || rim ? .84f : .72f;
        float y=a.Y;
        for(int i=1;i<=count;i++)
        {
            float t=(float)i/count;
            var q=new Vec(a.X+t*(dest.X-a.X),y+.49f,a.Z+t*(dest.Z-a.Z));
            foreach(var wall in blocked)
                if(Range(wall,q)<2.35f && Range(wall,q)<Range(wall,a)) return false;
            Samples++;
            if (!ground.TryFloor(q,out var f) || !ExitSolver.Walkable(f) ||
                f.WaterDepth>.04f || MathF.Abs(f.Height-y)>step*grade) return false;
            q=q with { Y=f.Height };
            if (!ground.CanStand(q,ExitSolver.Radius,ExitSolver.Height)) return false;
            cost+=MathF.Abs(f.Height-y)*.85f+(1-f.NormalY)*step;
            y=f.Height;
        }
        var foot=dest with { Y=y };
        // Prefer room to retrace the turn. A narrow but supported
        // waypoint remains usable if there is no wider alternative.
        if (close && !ground.CanStand(foot,2*ExitSolver.Radius,ExitSolver.Height)) cost+=Grid;
        reached=new Node(edge.Cell,foot,edge.From,edge.Direction,edge.From.Cost+cost);
        return true;
    }

    private void Publish(Node last,long now)
    {
        for(var n=last;n.Parent!=null;n=n.Parent) route.Add(n.Foot);
        route.Reverse();
        frontier.Clear();
        improved=now;
        bestGap=float.PositiveInfinity;
        Open=Range(start,last.Foot);
    }

    // Lazy edge validation keeps a straight run cheap. On a cliff the next
    // cheapest untried branch can start well behind the obstruction.
    private void Search(IFootGround ground,long now)
    {
        long until=Environment.TickCount64+(longWalk ? 4 : 3);
        int budget=longWalk ? 12 : 8;
        int cap=longWalk ? 4200 : 1300;
        while (frontier.Count>0 && tested<cap && now-began<(longWalk ? 7800 : 4500))
        {
            var edge=frontier.Dequeue();
            if (visited.Contains(edge.Cell)) continue;
            tested++;
            Edges++;
            if (Cross(ground,edge,out var next))
            {
                visited.Add(next.Cell);
                float range=Range(origin,next.Foot);
                if (range>firstRange && Rank(next.Foot)>Rank(farthest.Foot) &&
                    !arrivals.Contains(CellAt(next.Foot))) farthest=next;
                if (range>=target) { Publish(next,now); return; }
                Expand(next);
            }
            if (frontier.Count>0 && (--budget==0 || Environment.TickCount64>=until)) return;
        }
        // A partial path may end at a cliff or at the edge of streamed
        // terrain. Re-expand from an earlier junction while alternate paths
        // are still available, instead of walking to the very tip.
        // A fine search can use its whole budget inside the same pocket.
        // Try one normal-grid plan next to reach a more distant junction.
        // Only waypoint spacing changes, never the ground checks or clock.
        broaden=rim && spacing<Grid && frontier.Count>0;
        if (farthest.Parent==null) { frontier.Clear(); return; }
        if (longWalk)
        {
            float retain=firstRange+.62f*(Rank(farthest.Foot)-firstRange);
            while (farthest.Parent!=null && Range(origin,farthest.Parent.Foot)>firstRange &&
                Rank(farthest.Parent.Foot)>=retain)
                farthest=farthest.Parent;
        }
        Publish(farthest,now);
    }

    // A short edge into a cul-de-sac can leave no outgoing grid link,
    // even in the direction we entered. Back out on occupied ground and
    // sample a fresh grid from the earlier approach. Copy the points as
    // the live breadcrumb list is pruned while retracing them.
    private bool Retreat(Vec p,IReadOnlyList<Vec> trail,long now)
    {
        if (!longWalk || trail==null || trail.Count<5) return false;
        route.Clear();
        cursor=0;
        for (int i=trail.Count-1;i>=0 && route.Count<9;--i)
        {
            var point=trail[i];
            float gap=Range(p,point);
            if (route.Count==0 && gap<1.15f) continue;
            if (Range(route.Count==0 ? p : route[^1],point)>3.1f) break;
            route.Add(point);
            if (gap>=8.5f) break;
        }
        if (route.Count==0 || Range(p,route[^1])<6) { route.Clear(); return false; }
        Block(p);
        Retreats++;
        retreating=true;
        bestGap=float.PositiveInfinity;
        improved=now;
        Open=Range(p,route[^1]);
        return true;
    }

    private void Block(Vec point)
    {
        blocked.Add(point);
        if (blocked.Count>24) blocked.RemoveAt(0);
    }

    public void Tick(IFootGround ground,Vec home,Vec p,float yaw,int goal,long now,
        IReadOnlyList<Vec> trail=null)
    {
        if (!Ready)
        {
            if (now<retry) return;
            if (frontier.Count==0) Begin(home,p,yaw,goal,now);
            Search(ground,now);
            if (!Ready)
            {
                if (frontier.Count>0) return;
                if (!Retreat(p,trail,now)) { retry=now+300; return; }
            }
        }
        // A 1.15 m arrival can cut the corner on the 2.5 m grid. Approach
        // its centre once before treating the next passage as obstructed.
        if (spacing<Grid && !retreating && cursor>lastCorner && now-improved>650 &&
            Range(p,route[cursor-1]) is >.55f and <1.7f)
        {
            lastCorner=cursor;
            cursor--;
            improved=now;
            bestGap=float.PositiveInfinity;
        }
        while (Ready && Range(p,route[cursor])<(cursor+1==lastCorner ? .55f : 1.15f))
        {
            // A route around a ridge can run inward for over 100 m. Count
            // actual arrivals on a route that leads farther out. Keep the
            // visited cells across replans so loops cannot refresh the clock.
            if (!retreating && cursor+1!=lastCorner && Range(origin,route[^1])>firstRange+.4f)
                arrivals.Add(CellAt(route[cursor]));
            cursor++;
            bestGap=float.PositiveInfinity;
            improved=now;
        }
        if (!Ready) return;
        var q=route[cursor];
        float gap=Range(p,q);
        Aim=MathF.Atan2(q.X-p.X,q.Z-p.Z);
        Bearing=Aim*180/MathF.PI-yaw;
        if(gap+.22f<bestGap) { bestGap=gap; improved=now; }
        if (now-improved<1750) return;

        // A narrow collision between samples, a moving vehicle or a loaded
        // tile can invalidate a link. Keep the evidence and try a new branch.
        float ahead=MathF.Min(gap,1.65f);
        Block(new Vec(p.X+ahead*MathF.Sin(Aim),p.Y,p.Z+ahead*MathF.Cos(Aim)));
        Detours++;
        Begin(home,p,yaw,goal,now);
    }
}
