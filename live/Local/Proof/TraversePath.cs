using System;
using System.Collections.Generic;
using System.Globalization;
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
        public float SurveyLength;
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
    private Vec start,origin,spur;
    private Vec? cabin;
    private bool atBank;
    private float spurGap;
    private float sin,cos,firstRange,target,bestGap;
    private Node farthest;
    private bool longWalk,retreating,rim,broaden,north,approach,lower;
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

    // Eight fixed world directions around this search's start. Coordinates
    // are X/Z offsets from the parked truck. Record the farthest connected
    // endpoint and rejected sample separately. Neither counts as walking.
    internal sealed class Sector
    {
        public string direction { get; }
        public int cells { get; internal set; }
        public float? x { get; internal set; }
        public float? z { get; internal set; }
        public float? pathM { get; internal set; }
        public string limit { get; internal set; }
        public float? stoppedX { get; internal set; }
        public float? stoppedZ { get; internal set; }
        internal float reach,stop;
        internal Sector(string name) { direction=name; }
    }
    // A record class would emit nullable metadata the Unity bindings cannot supply.
    internal sealed class Survey
    {
        public int id { get; }
        public string end { get; }
        public float fromX { get; }
        public float fromZ { get; }
        public float gridM { get; }
        public float targetM { get; }
        public int edges { get; }
        public int cells { get; }
        public int probes { get; }
        public int clear { get; }
        public int wideChecks { get; }
        public int wideClear { get; }
        public Dictionary<string,int> rejected { get; }
        public Sector[] sectors { get; }

        internal Survey(int id,string end,float fromX,float fromZ,float gridM,float targetM,
            int edges,int cells,int probes,int clear,int wideChecks,int wideClear,
            Dictionary<string,int> rejected,Sector[] sectors)
        {
            this.id=id;
            this.end=end;
            this.fromX=fromX;
            this.fromZ=fromZ;
            this.gridM=gridM;
            this.targetM=targetM;
            this.edges=edges;
            this.cells=cells;
            this.probes=probes;
            this.clear=clear;
            this.wideChecks=wideChecks;
            this.wideClear=wideClear;
            this.rejected=rejected;
            this.sectors=sectors;
        }
    }
    private Sector[] sectors;
    private Dictionary<string,int> rejected;
    private int baseline,clear,wideChecks,wideClear;
    private Survey recent;
    private long completed;
    // Several field samples can carry the same id. No per-edge disk writes.
    internal Survey RecentSurvey(long now) => now-completed is >=0 and <1000 ? recent : null;

    private Sector SectorAt(Vec p) =>
        sectors[(int)(8.5f+MathF.Atan2(p.X-start.X,p.Z-start.Z)*4/MathF.PI)&7];

    private bool Reject(Vec p,string reason)
    {
        if (sectors==null) return false;
        rejected[reason]=rejected.GetValueOrDefault(reason)+1;
        var s=SectorAt(p);
        float r=Range(start,p);
        if (r>s.stop)
        {
            s.stop=r;
            s.limit=reason;
            s.stoppedX=p.X-origin.X;
            s.stoppedZ=p.Z-origin.Z;
        }
        return false;
    }

    private void FinishSurvey(string reason,long now)
    {
        if (sectors==null) return;
        recent=new Survey(Plans,reason,start.X-origin.X,start.Z-origin.Z,spacing,target,
            tested,visited.Count-1,Samples-baseline,clear,wideChecks,wideClear,rejected,sectors);
        completed=now;
        sectors=null;
        rejected=null;
    }

    // The grid rotates with the actual WASD vectors. Adjacent centres differ
    // by one of the eight directions a keyboard can produce.
    private Vec At(Cell c) => new(start.X+spacing*(cos*c.X+sin*c.Z),start.Y,
        start.Z+spacing*(cos*c.Z-sin*c.X));

    // Hint for the supervised kilometre starting south of the cabin.
    // Never supply a walking position, a floor or a scored distance.
    internal bool ParkFirst(Vec parked,string hint,bool allowBank=false)
    {
        var fields=hint.Split(' ');
        bool bank=allowBank && fields.Length==3 && fields[2]=="bank";
        if (Active || cabin.HasValue || (!bank && fields.Length!=2) ||
            !float.TryParse(fields[0],NumberStyles.Float,CultureInfo.InvariantCulture,out float x) ||
            !float.TryParse(fields[1],NumberStyles.Float,CultureInfo.InvariantCulture,out float z)) return false;
        if (bank ? !(x-parked.X is >=3 and <=7 && z-parked.Z is >=22 and <=26)
                 : !(MathF.Abs(x-parked.X)<=16 && z-parked.Z is >=31 and <=51)) return false;
        cabin=new Vec(x,0,z);
        atBank=bank;
        return true;
    }

    // Coarse bends from measured walks relative to the original truck
    // row. The polyline only ranks neighbours. Every link still has to
    // pass the current floor, water, slope and capsule probes in Cross.
    private static readonly (float x,float z)[] Valley={
        (-2,6),(-17,20),(-13,49),(-24,84),(-50,89),(-130,160),(-122,211),
        (-138,245),(-215,323),(-163,379),(-158,399),(-178,588),(-220,637),
        (-192,706),(-173,728),(-194,777),(-206,831),(-203,877),(-209,924),(-214,952)
    };
    private float ValleyGap(Vec q)
    {
        var row=cabin.Value;
        float z=q.Z-row.Z;
        int i=1;
        while (i<Valley.Length-1 && Valley[i].z<z) i++;
        var a=Valley[i-1];
        var b=Valley[i];
        float u=Math.Clamp((z-a.z)/(b.z-a.z),0,1);
        float axis=a.x+u*(b.x-a.x);
        if (atBank)
        {
            // Stay west of the Guest's reverse lane on the way home.
            // The surveyed northern shelf bends west beside the last lip.
            axis-=3*Math.Clamp((20-z)/14,0,1)+4*Math.Clamp((z-934)/18,0,1);
        }
        return MathF.Abs(q.X-row.X-axis);
    }

    private void Begin(Vec home,Vec p,float yaw,int goal,long now)
    {
        Active=true;
        Plans++;
        origin=home;
        start=p;
        firstRange=Range(home,p);
        if (goal==1000)
        {
            sectors=new Sector[]{new("N"),new("NE"),new("E"),new("SE"),new("S"),new("SW"),new("W"),new("NW")};
            rejected=new();
            baseline=Samples;
            clear=wideChecks=wideClear=0;
        }
        // Look for a complete route from the first bend. If only the
        // high spur is in reach, survey the lower trail to the next fork.
        approach=north && firstRange<(lower ? 740 : 585);
        longWalk=goal==1000 && (!approach || firstRange>=24);
        // Three walks hit obstacles 214-220 m west and 953-963 m north of
        // the parked truck. Seek another branch from the cabin.
        spur=new Vec(home.X-216,home.Y,home.Z+955);
        spurGap=Range(p,spur);
        rim=longWalk && goal-firstRange<60;
        // Keep the narrow approach until the closing stretch, even
        // when the previous partial plan advanced by several cells.
        bool wide=rim && broaden && goal-firstRange<24;
        // Resolve narrow openings beside the cabin. Only the survey
        // resolution changes. New waypoint arrivals use the same 5 m cells.
        bool fine=rim || north && !approach || cabin.HasValue && (firstRange<60 || firstRange>800);
        spacing=fine && !wide ? Grid*.5f : longWalk && firstRange<24 ? 3 : Grid;
        broaden=false;
        retreating=false;
        // Look for the full route while alternative exits are still near.
        // A limited terrain horizon still publishes a checked partial leg.
        target=!longWalk ? MathF.Min(goal+2,firstRange+150) :
            approach ? MathF.Min(lower ? 800 : 615,firstRange+225) : goal+2;
        if (cabin.HasValue) target=MathF.Min(goal+2,firstRange+180);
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

    // Bias the second search east. These terms rank paths only.
    // Every progress check uses actual player and truck positions.
    private float East(Vec q) => lower && !approach && !rim ? Math.Clamp(q.X-start.X,0,240) : 0;
    private float Rank(Vec q) => cabin.HasValue ?
        Range(origin,q)+.4f*(q.Z-start.Z)+ValleyGap(start)-ValleyGap(q) : Range(origin,q)+0.55f*East(q)+
        (longWalk && !approach && !rim ? .9f*(Range(q,spur)-spurGap) : 0);

    // Keep partial legs off the high spur and out of the northern
    // cul-de-sac. The lower path can approach a different flank or
    // the far side to load more terrain. A complete route through
    // either area is usable if every link passes its ground checks.
    private bool MayStage(Vec q)
    {
        if (!north) return true;
        if (!lower) return Range(q,spur)>=75;
        if (Range(q,new Vec(origin.X-386,origin.Y,origin.Z+687))<65) return false;
        return Range(q,spur)>=75 || MathF.Abs(q.X-spur.X)>=40 || q.Z>spur.Z+20;
    }

    private void Expand(Node parent)
    {
        for (int i=0;i<8;i++)
        {
            var c=new Cell(parent.Cell.X+X[i],parent.Cell.Z+Z[i]);
            if (visited.Contains(c)) continue;
            var q=At(c);
            float away=longWalk ? Range(q,spur) : 0;
            // The first survey avoids the blocked tip entirely. From the
            // northern fork a complete, finely probed contour can cross it.
            if (longWalk && !north && !cabin.HasValue && away<75 && away<Range(parent.Foot,spur)) continue;
            float length=(i&1)==0 ? spacing : spacing*1.414214f;
            float gain=Range(origin,q)-firstRange;
            float turn=parent.Direction<0 || parent.Direction==i ? 0 : .65f;
            // Favour outward travel. On long walks reward covering new
            // ground too, so a contour round a ridge beats a cloud of
            // nearly stationary probes at the apparent high-water mark.
            float seed=firstRange<24 ? -Grid*(c.X+.45f*c.Z) : 0;
            float merit=longWalk ? 1.6f*gain+.9f*MathF.Min(280,Range(start,q))
                                : 1.85f*gain+1.35f*seed;
            if (cabin.HasValue) merit=1.5f*gain+.95f*(q.Z-start.Z)-1.65f*ValleyGap(q);
            else if (longWalk && !approach && !rim) merit+=(north ? .7f : 1.65f)*(away-spurGap);
            // Search northwest from the first bend and east from the
            // lower fork. Both searches can still use either flank.
            if (north && !approach && !rim)
                merit+=lower ? 1.15f*East(q) : Math.Clamp(start.X-q.X,0,220);
            float priority=parent.Cost+length+turn-merit;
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
        // A plan begun at 615 m missed a collision at 977 m. Sample the
        // final 60 m densely even if this plan started much earlier.
        bool close=longWalk && MathF.Max(Range(origin,a),Range(origin,dest))>=940;
        float stride=close ? ExitSolver.Radius*.5f : longWalk && !approach ? .375f : .78f;
        int count=(int)MathF.Ceiling(edge.Length/stride);
        float step=edge.Length/count,cost=edge.Length;
        // The last ridge can exceed 36 degrees even on a walkable floor.
        // Keep the native slope and capsule tests on every sample.
        float grade=rim ? .84f : .72f;
        float y=a.Y;
        for(int i=1;i<=count;i++)
        {
            float t=(float)i/count;
            var q=new Vec(a.X+t*(dest.X-a.X),y+.49f,a.Z+t*(dest.Z-a.Z));
            foreach(var wall in blocked)
                if(Range(wall,q)<2.35f && Range(wall,q)<Range(wall,a)) return Reject(q,"History");
            Samples++;
            if (!ground.TryFloor(q,out var f)) return Reject(q,"TryFloor");
            if (!ExitSolver.Walkable(f) || f.WaterDepth>.04f)
            {
                if (sectors==null) return false;
                if (!float.IsFinite(f.Height) || !float.IsFinite(f.NormalY) || f.NormalY>1.001f ||
                    !float.IsFinite(f.WaterDepth) || f.WaterDepth<0) return Reject(q,"Invalid");
                return Reject(q,f.WaterDepth>.04f ? "Water" : "Slope");
            }
            if (MathF.Abs(f.Height-y)>step*grade) return Reject(q,"Rise");
            q=q with { Y=f.Height };
            if (!ground.CanStand(q,ExitSolver.Radius,ExitSolver.Height)) return Reject(q,"Capsule");
            if (sectors!=null) clear++;
            cost+=MathF.Abs(f.Height-y)*.85f+(1-f.NormalY)*step;
            y=f.Height;
        }
        var foot=dest with { Y=y };
        // Prefer room to retrace the turn. A narrow but supported
        // waypoint remains usable if there is no wider alternative.
        if (close)
        {
            bool room=ground.CanStand(foot,2*ExitSolver.Radius,ExitSolver.Height);
            if (!room) cost+=Grid;
            if (sectors!=null) { wideChecks++; if (room) wideClear++; }
        }
        reached=new Node(edge.Cell,foot,edge.From,edge.Direction,edge.From.Cost+cost);
        if (sectors!=null)
        {
            reached.SurveyLength=edge.From.SurveyLength+edge.Length;
            var s=SectorAt(foot);
            s.cells++;
            float r=Range(start,foot);
            if (r>s.reach)
            {
                s.reach=r;
                s.x=foot.X-origin.X;
                s.z=foot.Z-origin.Z;
                s.pathM=reached.SurveyLength;
            }
        }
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
    private void Search(IFootGround ground,float yaw,long now)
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
                if (MayStage(next.Foot) && range>firstRange && Rank(next.Foot)>Rank(farthest.Foot) &&
                    !arrivals.Contains(CellAt(next.Foot))) farthest=next;
                if (range>=target)
                {
                    FinishSurvey("Target",now);
                    // Check continuity to the fork, but stop on that
                    // same chain early enough to see a sideways turn.
                    if (lower && approach && target>=800)
                        while(next.Parent!=null && Range(origin,next.Parent.Foot)>=760) next=next.Parent;
                    Publish(next,now);
                    return;
                }
                Expand(next);
            }
            if (frontier.Count>0 && (--budget==0 || Environment.TickCount64>=until)) return;
        }
        FinishSurvey(frontier.Count==0 ? "Frontier" : tested>=cap ? "EdgeCap" : "TimeCap",now);
        // A partial path may end at a cliff or at the edge of streamed
        // terrain. Re-expand from an earlier junction while alternate paths
        // are still available, instead of walking to the very tip.
        // A fine search can use its whole budget inside the same pocket.
        // Try one normal-grid plan next to reach a more distant junction.
        // Only waypoint spacing changes, never the ground checks or clock.
        broaden=rim && spacing<Grid && frontier.Count>0;
        if (longWalk)
        {
            float retain=firstRange+.62f*(Rank(farthest.Foot)-firstRange);
            while (farthest.Parent!=null && Range(origin,farthest.Parent.Foot)>firstRange &&
                Rank(farthest.Parent.Foot)>=retain && MayStage(farthest.Parent.Foot))
                farthest=farthest.Parent;
        }
        // The southwest partial leg ended at 110 m. Eleven retreats and
        // 1.2 km on foot never cleared 244 m from home. If the full survey
        // cannot even offer a 250 m leg, try the northern opening once.
        // Replanning awards no arrivals and never resets the stall timer.
        if (longWalk && !north && !cabin.HasValue && firstRange<24 && Range(origin,farthest.Foot)<250)
        {
            north=true;
            Begin(origin,start,yaw,1000,now);
            return;
        }
        // A partial northwest path climbed to a dead end at 788 m.
        // Try the lower trail once, before climbing its western spur.
        if (longWalk && north && !lower && !approach && firstRange<740)
        {
            lower=true;
            Begin(origin,start,yaw,1000,now);
            return;
        }
        if (farthest.Parent==null) { frontier.Clear(); return; }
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
        // Nine occupied points folded into just 4 m at the last hairpin.
        // Keep the required displacement and the per-link gap bound.
        for (int i=trail.Count-1;i>=0 && route.Count<16;--i)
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
            Search(ground,yaw,now);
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
