using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Tile = HillCrew.Local.TrailRoad.Tile;

namespace HillCrew.Local;

// Optional detour. Search measured ground in the original gate plane
// before driving. Permit a lateral traverse or a short turn back around a
// dead end. A complete track supplies guidance only, never a trail event.
internal sealed partial class TrailAtlas
{
    // Candidate centres are closer than the rolling survey spacing so a
    // turn can fit between two banks. Never scale the truck to this grid.
    private const float Grid=1.27f;
    private const int ProbeLimit=45000, ExpansionLimit=180000;
    private static readonly (int x,int y)[] Directions={
        (-1,-2),(0,-2),(1,-2),(2,-2),(2,-1),(2,0),(2,1),(2,2),(1,2),(0,2),(-1,2)
    };
    private readonly record struct Cell(int X,int Y,int Heading);

    private sealed class Step
    {
        internal Cell Cell;
        internal Step From;
        internal Vector2 Position;
        internal float Cost,Metres,Elevation;
        internal float EndTilt,MidTilt,Diagonal;
        internal bool MeasuredTracks;
        internal bool Slow;
    }

    // Installed wheel centres in the truck's local right/forward plane.
    // A supported four-corner layout is required for the wheel-aware crawl passes.
    // Other survey types, including replay of old drives, remain independent.
    private Vector2[] tyres;
    // Format 4 keeps the original contacts. Format 5 adds end rows,
    // format 6 uses the measured wheelbase after those are exhausted.
    private int wheelFormat;
    private float quarterTrack, wheelbase;
    internal bool FitWheels(ReadOnlySpan<Vector2> mounts,int format=6)
    {
        if(!Crawl || tyres!=null || frames!=0 || mounts.Length!=4 || format is <4 or >6) return false;
        var corners=new Vector2[4];
        foreach(var p in mounts)
        {
            if(!(MathF.Abs(p.X)>.25f && MathF.Abs(p.X)<flank && MathF.Abs(p.Y) is >.35f and <3.5f))
                return false;
            int i=(p.X>0 ? 1 : 0)+(p.Y<0 ? 2 : 0);
            if(corners[i]!=default) return false;
            corners[i]=p;
        }
        for(int i=0;i<2;i++)
            if(MathF.Abs(corners[i*2].Y-corners[i*2+1].Y)>.15f ||
                MathF.Abs(corners[i].X-corners[i+2].X)>.20f ||
                corners[i].Y-corners[i+2].Y is <1.5f or >4.5f) return false;
        wheelFormat=format;
        quarterTrack=(corners[1].X-corners[0].X+corners[3].X-corners[2].X)*.125f;
        wheelbase=(corners[0].Y-corners[2].Y+corners[1].Y-corners[3].Y)*.5f;
        tyres=corners;
        return true;
    }

    private int trackChecks,trackMisses;
    internal object WheelSurvey()
    {
        if(tyres==null) return null;
        float peak=0;
        int spans=0;
        if(path!=null)
            foreach(var step in path)
                if(step.MeasuredTracks) {spans++;peak=MathF.Max(peak,step.Diagonal);}
        return new {checks=trackChecks,misses=trackMisses,spans,peak,section=stripPhase};
    }

    private readonly PriorityQueue<Step,(float,int)> open=new();
    private readonly Dictionary<Cell,Step> best=new();
    private readonly HashSet<Cell> closed=new();
    private readonly HashSet<Cell> retired=new();
    private readonly HashSet<(int X,int Y)> recheck=new();
    private readonly Dictionary<Cell,bool> checkedEdges=new();
    private readonly Dictionary<Vector2,Tile> cells=new();
    private readonly List<(Vector2 Point,Tile Tile)> record;
    private readonly float distance,entry,exit,flank,spacing;
    private readonly Vector2 goal;
    private readonly int rows,width;
    private readonly int nx,ny,stride;
    private readonly float dx,dy;
    private readonly Tile[] map;
    private readonly float[] guide;
    private int mapped;
    private Step[] proposed;
    private int checkIndex;
    private bool reroute;
    private readonly Step first;
    private int serial,probes,frames;
    private Step[] path;
    private int segment;
    private float high;
    internal int Missing {get;private set;}
    internal int Steep {get;private set;}
    internal int Banked {get;private set;}
    internal int Expanded {get;private set;}
    internal int Plans {get;private set;}
    internal int FailedEdges=>priorFailures+retired.Count;
    internal int Probes=>probes;
    internal int Frames=>frames;
    internal bool Done=>Reason.Length!=0;
    internal string Reason {get;private set;}="";
    internal bool Reached=>path!=null;
    internal float Length=>path==null ? 0 : path[^1].Metres;
    internal int Points=>path?.Length ?? 0;
    internal int TurnsBack {get;private set;}
    internal float Flank=>flank;
    internal float Progress {get;private set;}
    internal bool Contour {get;}
    internal bool Crawl {get;}
    internal float Offset {get;private set;}
    internal bool NoseGuide {get;private set;}
    internal float RearAxle=>tyres!=null ? (tyres[2].Y+tyres[3].Y)*.5f : 0;

    internal TrailAtlas(float distance,float entry,float exit,float flank,bool capture=false,bool contour=false,bool crawl=false)
    {
        if(distance is not (>=24 and <=540) || entry is not (>=-.96f and <=.96f) ||
            exit is not (>=-1.5f and <=1.5f) || flank is not (>=1.15f and <=TrailRoad.Spacing))
            throw new ArgumentOutOfRangeException();
        if(contour && distance>150 || crawl && !contour) throw new ArgumentOutOfRangeException();
        Contour=contour;
        Crawl=crawl;
        this.distance=distance;
        this.entry=entry;
        this.exit=exit;
        this.flank=flank;
        // The first sample must clear the parked nose. Three initial
        // intervals then pairs of intervals allow a straight approach.
        rows=1+2*(int)MathF.Ceiling((distance/Grid-1)*.5f);
        width=Math.Min(96,(int)MathF.Ceiling(.40f*rows));
        spacing=distance/rows;
        nx=(rows+3)/4;
        ny=(width+3)/4;
        stride=ny*2+1;
        dx=distance/nx;
        dy=width*Grid/ny;
        map=new Tile[(nx+1)*stride];
        guide=new float[map.Length];
        goal=new(distance,0);
        if(capture) record=new List<(Vector2,Tile)>();
        float match=float.MaxValue;
        int h=5;
        for(int i=0;i<Directions.Length;i++)
        {
            float error=MathF.Abs(entry-Angle(i));
            if(error<match) {h=i;match=error;}
        }
        first=new Step {Cell=new(0,0,h)};
        Restart();
    }

    private void Restart()
    {
        Plans++;
        proposed=null;
        reroute=false;
        open.Clear();
        closed.Clear();
        best.Clear();
        best[first.Cell]=first;
        open.Enqueue(first,(0,0));
    }

    private float Angle(int h)=>MathF.Atan2(Directions[h].y*Grid,Directions[h].x*spacing);

    // The delegate returns elevations relative to the original vehicle,
    // and no surface for an obstacle, water or an unloaded tile.
    private Tile Read(Func<float,float,Tile> sample,Vector2 p)
    {
        if(cells.TryGetValue(p,out var value)) return value;
        value=sample(p.X,p.Y);
        probes++;
        if(!float.IsFinite(value.Y) || !float.IsFinite(value.Up)) value=default;
        record?.Add((p,value));
        if(value.Up==0) Missing++;
        else if(!Ground(value)) Steep++;
        cells.Add(p,value);
        return value;
    }

    private static bool Ground(Tile p)=>p.Up is >=.805f and <=1.001f;

    // A sparse scan discovers the far side of wide water or cliffs before
    // committing to a descent. Its only purpose is to prioritize the search.
    // The detailed route still has to clear every measured cross section.
    private void Prioritize()
    {
        int end=nx*stride+ny;
        Array.Fill(guide,float.PositiveInfinity);
        guide[end]=0;
        var todo=new PriorityQueue<int,float>();
        todo.Enqueue(end,0);
        while(todo.TryDequeue(out var i,out var cost))
        {
            if(cost>guide[i]) continue;
            for(int a=-1;a<=1;a++)
            for(int b=-1;b<=1;b++)
            {
                int x=i/stride+a,y=i%stride+b;
                if(x<0 || x>nx || y<0 || y>=stride || (a==0 && b==0)) continue;
                int j=x*stride+y;
                float step=MathF.Sqrt(a*a*dx*dx+b*b*dy*dy);
                float elevation=MathF.Abs(map[i].Y-map[j].Y);
                float added=!Ground(map[i]) || !Ground(map[j]) ? step*4 :
                    step+elevation*1.2f+14*(1-map[j].Up)+MathF.Max(0,elevation-.35f*step)*5;
                if(cost+added>=guide[j]) continue;
                guide[j]=cost+added;
                todo.Enqueue(j,guide[j]);
            }
        }
    }

    private float Estimate(Vector2 p)
    {
        float x=Math.Clamp(p.X/dx,0,nx),y=Math.Clamp(ny+p.Y/dy,0,ny*2);
        int a=Math.Min((int)x,nx-1),b=Math.Min((int)y,ny*2-1);
        int index=a*stride+b;
        float At(int i)=>guide[i]+(y-b)*(guide[i+1]-guide[i]);
        return At(index)+(x-a)*(At(index+stride)-At(index));
    }

    // The search tests shared grid positions. Only an independent pass of
    // three actual continuous tracks along every edge may promote a route.
    private void Visit(Func<float,float,Tile> sample,Step source,int h)
    {
        var move=Directions[h];
        int x=source.Cell.X+move.x,y=source.Cell.Y+move.y;
        if(source.From==null && x==2) x=3;
        if(x<2 || x>rows || Math.Abs(y)>width) return;
        // A bank can cross the centre while the next strip lies inside
        // the same gate. Steering may use one adjacent measured lane.
        // TrailLegs still checks distance to the original centre and the
        // game must actually fire the matching trigger and start events.
        bool final=x==rows && Math.Abs(y)<=1;
        if(final && MathF.Abs(Angle(h)-exit)>.54f) return;
        var cell=new Cell(x,y,h);
        if(closed.Contains(cell) || retired.Contains(cell)) return;
        var point=new Vector2(x*spacing,y*Grid);
        var delta=point-source.Position;
        // The last grid direction alone cannot align a rolling truck.
        // Leave roughly one measured turn radius to face the next gate.
        if(Vector2.Distance(point,goal)<14 && MathF.Abs(Angle(h)-exit)>.70f) return;
        float length=delta.Length(),metres=source.Metres+length;
        if(metres>distance*1.55f) return;
        float turn=MathF.Abs(Angle(h)-(source.From==null ? entry : Angle(source.Cell.Heading)));
        if(turn>.50f) return;
        // Shorter edges need a stronger preference for gradual steering.
        float cost=source.Cost+length+11f*turn;
        if(source.From!=null && source.From.Cell.Heading!=source.Cell.Heading && h!=source.Cell.Heading)
            cost+=6;
        if(best.TryGetValue(cell,out var previous) && previous.Cost<=cost) return;
        var center=Read(sample,point);
        if(!Ground(center) || MathF.Abs(center.Y-source.Elevation)>length*.62f) return;
        int sx=Math.Abs(move.y)==2 ? -Math.Sign(move.y) : 0;
        int sy=move.x==2 ? 1 : 0;
        var l=Read(sample,new((x-sx)*spacing,(y-sy)*Grid));
        var r=Read(sample,new((x+sx)*spacing,(y+sy)*Grid));
        float grade=(center.Y-source.Elevation)/length;
        float bank=0;
        if(!Ground(l) || !Ground(r)) cost+=14;
        else
        {
            var edge=new Vector2(sx*spacing,sy*Grid);
            float along=Vector2.Dot(edge,delta)/length;
            float across=MathF.Abs(edge.Y*delta.X-edge.X*delta.Y)/length;
            bank=MathF.Abs((r.Y-l.Y)*.5f-grade*along)/across;
            if(bank>.41f) cost+=15;
        }
        float excess=MathF.Max(0,MathF.Min(bank,.5f)-.17f);
        cost+=14*(1-MathF.Min(center.Up,1))+140*excess*excess+
            MathF.Abs(center.Y-source.Elevation)*1.2f;
        // Prefer room to round a corner beyond the exact tyre clearance.
        if(!Ground(Read(sample,new((x-2*sx)*spacing,(y-2*sy)*Grid))) ||
           !Ground(Read(sample,new((x+2*sx)*spacing,(y+2*sy)*Grid)))) cost+=5;
        if(final) cost+=28*Math.Abs(y)+16*MathF.Abs(Angle(h)-exit);
        if(previous!=null && previous.Cost<=cost) return;
        var target=new Step {Cell=cell,From=source,Position=point,Cost=cost,Metres=metres,
            Elevation=center.Y};
        best[cell]=target;
        float remaining=Vector2.Distance(point,goal);
        float horizon=MathF.Min(remaining,19);
        var beyond=point+delta*(horizon/length);
        float future=Estimate(beyond)+horizon+
            MathF.Max(0,beyond.X-distance)+MathF.Max(0,MathF.Abs(beyond.Y)-width*Grid);
        float estimate=.48f*Estimate(point)+.52f*future;
        open.Enqueue(target,(cost+(retired.Count>=10 ? 2.4f : 1.7f)*estimate,++serial));
    }

    // Measure the real centre and both projected flanks. The first three
    // metres are occupied by the parked vehicle. Every subsequent span is
    // split at most 1.8 m apart, with the same grade limits as the strip.
    private bool Verify(Func<float,float,Tile> sample,Step end)
    {
        if(checkedEdges.TryGetValue(end.Cell,out bool slow)) {end.Slow=slow;return true;}
        var source=end.From;
        var delta=end.Position-source.Position;
        var length=delta.Length();
        var side=new Vector2(-delta.Y,delta.X)*(flank/length);
        int steps=source.From==null ? 1 : (int)MathF.Ceiling(length/1.8f);
        float elevation=source.Elevation;
        for(int i=1;i<=steps;i++)
        {
            var p=i==steps ? end.Position : source.Position+delta*((float)i/steps);
            var center=Read(sample,p);
            if(!Ground(center)) return false;
            float grade=(center.Y-elevation)*steps/length;
            if(MathF.Abs(grade)>.62f) return false;
            var l=Read(sample,p-side);
            if(!Ground(l)) return false;
            var r=Read(sample,p+side);
            if(!Ground(r)) return false;
            float cross=MathF.Max(MathF.Abs(l.Y-center.Y),MathF.Abs(r.Y-center.Y));
            float bank=MathF.Abs(l.Y-r.Y)/(2*flank);
            if(cross>.75f*(flank/TrailRoad.Spacing) || bank>.41f) {Banked++;return false;}
            if(grade<-.285f || bank>.30f && grade<-.19f) end.Slow=true;
            elevation=center.Y;
        }
        checkedEdges.Add(end.Cell,end.Slow);
        return true;
    }

    // Measure alternative cross sections a quarter metre apart inside
    // the original stop window. The controller still uses the real goal.
    private static readonly float[] TerminalOffsets={-.25f,0f,-.5f,.25f,.5f};
    private static readonly float[] CrawlOffsets={.95f,-.7f,.85f,-.8f,1.05f,-.95f,-1.1f,.65f};
    // The previous wheel survey tried an extra transect only on the
    // far side of the gate. A near-side finish with the same extra row
    // moves the half-spans relative to a narrowing shelf. These offsets
    // already fit the terminal circle and keep its original clearance.
    private static readonly float[] NearOffsets={-1.1f,-.8f,-.95f};
    private int stripPhase,priorFailures;

    // A dip under just one corner can unload a pair of tyres even at
    // walking speed and with a nearly level chassis. Rank the measured
    // changes of bank between transects. At an abrupt change, cast at
    // the four installed mounts, facing along the bend's through chord.
    // This is a terrain preference. Only the moving stock truck reports
    // actual suspension load, and its three-loaded-wheel stop stays armed.
    private bool ContactCost(Func<float,float,Tile> sample,Step node,Vector2 prior,
        float tilt,float halfway,bool everyJoin)
    {
        node.EndTilt=tilt;
        node.MidTilt=halfway;
        float change=MathF.Abs(tilt-halfway);
        if(node.From!=null)
        {
            var next=node.From;
            float transition=MathF.Max(MathF.Abs(tilt-next.EndTilt),MathF.Abs(tilt-next.MidTilt));
            change=MathF.Max(change,transition);
            // One fifth of a flank is the steering grid's lateral step.
            if(everyJoin || transition>flank/5)
            {
                trackChecks++;
                var forward=Vector2.Normalize(next.Position-prior);
                var right=new Vector2(-forward.Y,forward.X);
                // Straddle the half-span where the change first occurs.
                // Centring on the grid node can miss a rise between axles.
                var center=Vector2.Lerp(node.Position,next.Position,
                    MathF.Abs(tilt-next.MidTilt)>flank/5 ? .25f : .75f);
                Span<float> height=stackalloc float[4];
                for(int i=0;i<4;i++)
                {
                    var point=center+forward*tyres[i].Y+right*tyres[i].X;
                    var tile=Read(sample,point);
                    if(!Ground(tile)) {trackMisses++;return false;}
                    height[i]=tile.Y;
                }
                node.MeasuredTracks=true;
                node.Diagonal=MathF.Abs((height[0]-height[1])-(height[2]-height[3]));
                node.Cost+=25*node.Diagonal*node.Diagonal;
            }
        }
        node.Cost+=5*change*change;
        return true;
    }

    // The strip survey can run out of cross-slope clearance on a diagonal:
    // the truck's actual flanks are ahead of and behind the centre sample.
    // A final, short-leg-only strip pass works back from the constrained
    // exit. Keep the 3.5 m survey interval, measure both perpendicular
    // flanks directly and resolve steering at one fifth of a flank.
    private void CrossSlope(Func<float,float,Tile> sample,int budget)
    {
        const int fifths=5,reach=2*fifths;
        var offsets=Crawl ? CrawlOffsets : TerminalOffsets;
        // Give a measured wheel pass one intermediate row more than the
        // usual strip. Aim just past the checkpoint, still within the
        // same 1.30 m circle. Retain every previous phase as a fallback.
        int phase=stripPhase-(tyres!=null ? 1 : 0);
        bool near=phase>=offsets.Length;
        int fitted=phase-offsets.Length-NearOffsets.Length;
        // Avoid repeatedly putting the axles on the same diagonal lip.
        // First shift the last section a quarter track short and tighten
        // spacing toward one wheelbase, then try a short lead past the gate.
        float offset=fitted==0 ? -quarterTrack : fitted==1 ? .50f :
            near ? NearOffsets[phase-offsets.Length] : phase<0 ? .90f : offsets[phase];
        float finish=distance+offset;
        int end=fitted==0 ? (int)MathF.Ceiling(distance/Math.Clamp(wheelbase+quarterTrack,2.75f,3.5f)) :
            (int)MathF.Ceiling(finish/3.5f)+(phase<0 || near ? 1 : 0);
        float forward=finish/end,pitch=flank/fifths;
        float Heading(int h)=>MathF.Atan2(h*pitch,forward);
        void Add(int x,int y,int h,Step toward)
        {
            int prior=y-h;
            if(Math.Abs(prior)>Math.Min(32*fifths,(x-1)*reach)) return;
            var key=new Cell(x,y,h);
            if(closed.Contains(key)) return;
            float angle=Heading(h);
            float yaw=MathF.Abs(angle-(toward==null ? exit : Heading(toward.Cell.Heading)));
            if(yaw>(toward==null ? .54f : .5f) || x==1 && MathF.Abs(entry-angle)>.5f ||
                (end-x)*forward<14 && MathF.Abs(angle-exit)>.7f) return;
            float cost=(toward?.Cost ?? 0)+yaw*11+.025f*Math.Abs(y)/fifths;
            if(fitted>=0)
            {
                // Also intersect the checkpoint plane. Prefer bends within
                // measured steering curvature to sharp alternating turns.
                if(toward==null && MathF.Abs(y*pitch-offset*MathF.Tan(angle))>1.20f) return;
                // An extra .10 rad of steering costs two short sections.
                float strain=MathF.Max(0,yaw-.075f*forward);
                if(toward!=null) cost+=600*strain*strain;
            }
            if(best.TryGetValue(key,out var old) && old.Cost<=cost) return;
            var next=new Step {Cell=key,From=toward,Cost=cost,Position=new(x*forward,y*pitch)};
            best[key]=next;
            float remaining=MathF.Sqrt((x-1)*(x-1)*forward*forward+prior*prior*pitch*pitch);
            // Give the extra lateral travel around a wheel trap a chance
            // to beat the near-straight route before closing the section.
            open.Enqueue(next,(cost+(tyres!=null ? 1.5f : 2f)*remaining,++serial));
        }
        void NextPhase()
        {
            if(phase+1==offsets.Length+(wheelFormat>=5 ? NearOffsets.Length : 0)+(wheelFormat>=6 ? 2 : 0))
            {Reason="Disconnected";return;}
            // One parked survey, one probe/time allowance across all
            // cross sections. Reuse ground but remeasure each heading.
            stripPhase++;
            Plans++;
            priorFailures+=retired.Count;
            closed.Clear();
            best.Clear();
            retired.Clear();
            checkedEdges.Clear();
        }
        if(frames==1 || best.Count==0)
        {
            open.Clear();
            best.Clear();
            for(int y=-fifths;y<=fifths;y++)
            for(int h=-reach;h<=reach;h++)
                if(y*y*pitch*pitch+offset*offset<=1.30f*1.30f) Add(end,y,h,null);
        }
        int reserve=tyres!=null ? 11 : Crawl ? 7 : 4;
        for(int i=0;i<480 && probes+reserve<=budget;i++)
        {
            if(probes+reserve>ProbeLimit || Expanded>=ExpansionLimit) {Reason="Budget";return;}
            if(!open.TryDequeue(out var node,out _)) {NextPhase();return;}
            var key=node.Cell;
            if(!ReferenceEquals(best[key],node) || !closed.Add(key)) continue;
            Expanded++;
            var prior=new Vector2((key.X-1)*forward,(key.Y-key.Heading)*pitch);
            var delta=node.Position-prior;
            float length=delta.Length();
            var side=new Vector2(-delta.Y,delta.X)*(flank/length);
            var center=Read(sample,node.Position);
            var previous=key.X==1 ? new Tile(0,1) : Read(sample,prior);
            if(!Ground(center) || !Ground(previous)) {retired.Add(key);continue;}
            var left=Read(sample,node.Position-side);
            var right=Read(sample,node.Position+side);
            if(!Ground(left) || !Ground(right)) {retired.Add(key);continue;}
            float cross=MathF.Max(MathF.Abs(left.Y-center.Y),MathF.Abs(right.Y-center.Y));
            float grade=(center.Y-previous.Y)/length,bank=MathF.Abs(left.Y-right.Y)/(2*flank);
            // This is the planner's estimate of cross slope, not a vehicle
            // limit. Only the separately authorized, instrumented low-speed
            // attempt may try 23.75 degrees after ordinary planning failed.
            if(MathF.Abs(grade)>.62f || cross>.75f*(flank/TrailRoad.Spacing) || bank>(Crawl ? .44f : .41f))
            {Banked++;retired.Add(key);continue;}
            if(Crawl && key.X>1)
            {
                // The parked truck occupies the first half interval. Beyond
                // its nose require a second clear, dry transect per segment.
                var mid=prior+delta*.5f;
                if(tyres==null)
                {
                    if(!Ground(Read(sample,mid)) || !Ground(Read(sample,mid-side)) || !Ground(Read(sample,mid+side)))
                    {retired.Add(key);continue;}
                }
                else
                {
                    var l=Read(sample,mid-side);
                    var r=Read(sample,mid+side);
                    var m=Read(sample,mid);
                    if(!Ground(l) || !Ground(r) || !Ground(m) ||
                        MathF.Abs(l.Y-r.Y)>.44f*2*flank ||
                        2*MathF.Max(MathF.Abs(m.Y-previous.Y),MathF.Abs(center.Y-m.Y))>length*.62f ||
                        !ContactCost(sample,node,prior,left.Y-right.Y,l.Y-r.Y,near))
                    {retired.Add(key);continue;}
                }
            }
            node.Elevation=center.Y;
            node.Slow=grade<-.285f || bank>.30f && grade<-.19f;
            checkedEdges[key]=node.Slow;
            float excess=MathF.Max(0,bank-.19f);
            node.Cost+=length+14*(1-center.Up)+140*excess*excess+1.2f*MathF.Abs(center.Y-previous.Y);
            if(key.X>1)
            {
                for(int h=Math.Max(-reach,key.Heading-fifths);h<=Math.Min(reach,key.Heading+fifths);h++)
                    Add(key.X-1,key.Y-key.Heading,h,node);
                continue;
            }
            path=new Step[end+1];
            path[0]=first;
            for(var step=node;step!=null;step=step.From)
            {
                int x=step.Cell.X;
                var before=path[x-1];
                step.Metres=before.Metres+Vector2.Distance(step.Position,before.Position);
                path[x]=step;
            }
            if(near && (!TracksCrawl(1.55f,.081f,.175f) || !TracksCrawl(1.75f,.070f,.245f)))
            {
                path=null;
                NextPhase();
                return;
            }
            if(fitted>=0)
            {
                // The distant preview can pull a nose across the inside
                // shoulder on a tight shelf. Prefer the actual projection
                // distance only if both prior steering brackets still fit.
                NoseGuide=true;
                if(!TracksCrawl(1.55f,.081f,.175f) || !TracksCrawl(1.75f,.070f,.245f))
                    NoseGuide=false;
            }
            Reason="Measured";
            return;
        }
    }

    // Re-run the same guidance and steering on a disposable projection at
    // both ends of the observed steering response. This can only veto a
    // proposal. It neither drives the car nor predicts traction or roll.
    private bool TracksCrawl(float speed,float curvature,float response)
    {
        const float dt=.05f;
        Span<float> delay=stackalloc float[3]; // .15 s observed input lag
        delay.Clear();
        var p=Vector2.Zero;
        float yaw=entry,steer=0,step=dt*speed,decay=MathF.Exp(-dt/response);
        int limit=(int)MathF.Ceiling(Length*1.5f/step);
        try
        {
            for(int i=0;i<limit;i++)
            {
                if(Vector2.Distance(p,goal)<1.75f) return true;
                if(!Guide(p,speed,out var aim,out _) || Offset>1.2f) return false;
                var forward=new Vector2(MathF.Cos(yaw),MathF.Sin(yaw));
                var direction=Vector2.Normalize(aim-p);
                float error=MathF.Atan2(forward.X*direction.Y-forward.Y*direction.X,Vector2.Dot(forward,direction));
                if(!(MathF.Abs(error)<1.45f)) return false;
                int keys=TrailCrawl.Control(error,steer*curvature*speed,speed,speed);
                int slot=i%delay.Length;
                steer=steer*decay+delay[slot]*(1-decay);
                delay[slot]=(keys&4)!=0 ? 1 : (keys&2)!=0 ? -1 : 0;
                float turn=steer*curvature*step;
                p+=new Vector2(MathF.Cos(yaw+turn*.5f),MathF.Sin(yaw+turn*.5f))*step;
                yaw+=turn;
            }
            return false;
        }
        finally
        {
            // Physical progress starts at the parked pose, always.
            segment=0;
            high=Progress=Offset=0;
        }
    }

    internal void Sample(Func<float,float,Tile> sample)
    {
        if(Done) return;
        frames++;
        int budget=probes+65;
        if(frames==1 && !Ground(Read(sample,goal))) {Reason="Goal";return;}
        if(Contour) {CrossSlope(sample,budget);return;}
        while(mapped<map.Length && probes<budget)
        {
            map[mapped]=Read(sample,new((mapped/stride)*dx,(mapped%stride-ny)*dy));
            if(++mapped==map.Length) Prioritize();
        }
        // At most nine measurements for the incoming edge, then five
        // cells per proposed direction (three choices).
        for(int i=0;i<480 && probes+24<=budget;i++)
        {
            if(probes+24>ProbeLimit || Expanded>=ExpansionLimit) {Reason="Budget";return;}
            if(proposed!=null)
            {
                var end=proposed[checkIndex++];
                if(!Verify(sample,end))
                {
                    retired.Add(end.Cell);
                    reroute=true;
                    for(int x=-1;x<=1;x++)
                    for(int y=-1;y<=1;y++)
                        recheck.Add((end.Cell.X+x,end.Cell.Y+y));
                }
                if(checkIndex<proposed.Length) continue;
                if(reroute) {Restart();continue;}
                path=proposed;
                foreach(var item in path) if(item.From!=null && item.Cell.X<item.From.Cell.X) TurnsBack++;
                Reason="Measured";
                return;
            }
            if(!open.TryDequeue(out var node,out _)) {Reason="Disconnected";return;}
            if(!ReferenceEquals(best[node.Cell],node) || !closed.Add(node.Cell)) continue;
            // Limit early checks to the gate and previously blocked
            // sections. The final pass still checks every edge.
            bool nearGate=node.Cell.X>rows-15 && Math.Abs(node.Cell.Y)<15;
            if(node.From!=null && (nearGate || Plans>1 && retired.Count>=10 &&
                recheck.Contains((node.Cell.X,node.Cell.Y))) && !Verify(sample,node))
            {
                retired.Add(node.Cell);
                continue;
            }
            Expanded++;
            if(node.Cell.X==rows && Math.Abs(node.Cell.Y)<=1)
            {
                var route=new List<Step>();
                for(var item=node;item!=null;item=item.From) route.Add(item);
                route.Reverse();
                proposed=route.ToArray();
                checkIndex=1;
                continue;
            }
            for(int h=Math.Max(0,node.Cell.Heading-1);h<=Math.Min(Directions.Length-1,node.Cell.Heading+1);h++)
                Visit(sample,node,h);
        }
    }

    internal void StopSurvey()
    {
        if(!Done) Reason="SurveyTime";
    }

    // Project movement onto a short continuous portion of the proposed
    // path. Nearby returning legs cannot earn progress or skip a U-turn.
    internal bool Guide(Vector2 position,float speed,out Vector2 aim,out bool descent)
    {
        aim=default;
        descent=false;
        if(!Reached || speed is not (>=0 and <=14) ||
            !float.IsFinite(position.X) || !float.IsFinite(position.Y)) return false;
        int current=segment;
        float bestDistance=float.PositiveInfinity,along=0;
        for(int k=Math.Max(0,segment-1);k<path.Length-1 && path[k].Metres<high+6;k++)
        {
            var a=path[k]; var b=path[k+1];
            var line=b.Position-a.Position;
            float t=Vector2.Dot(position-a.Position,line)/line.LengthSquared();
            if((k==0 && t<0 && t*line.Length()<-3) ||
                (k==path.Length-2 && t>1 && (t-1)*line.Length()>2.5f)) continue;
            t=Math.Clamp(t,0,1);
            float next=a.Metres+t*line.Length();
            if(next<high-3 || next>high+6) continue;
            float distance=Vector2.Distance(position,a.Position+line*t);
            if(distance>=bestDistance) continue;
            current=k;
            along=next;
            bestDistance=distance;
        }
        if(bestDistance>5) return false;
        Offset=bestDistance;
        segment=current;
        high=MathF.Max(high,along);
        Progress=along;
        float target=MathF.Min(Length,along+(NoseGuide ? TrailCrawl.Look : Contour ? Math.Clamp(3.6f+.55f*speed,4,6) :
            Math.Clamp(4.5f+.68f*speed,5,9)));
        for(int k=Math.Max(1,segment);k<path.Length && path[k-1].Metres<along+9;k++)
            if(path[k].Metres>=along-2 && path[k].Slow) descent=true;
        for(int k=current+1;k<path.Length;k++)
        {
            var a=path[k-1]; var b=path[k];
            if(b.Metres<target) continue;
            aim=Vector2.Lerp(a.Position,b.Position,Math.Clamp((target-a.Metres)/(b.Metres-a.Metres),0,1));
            return true;
        }
        return false;
    }

    // Replay only relative terrain readings. No world locations or input
    // commands. The private runner has no reader and never follows a file.
    internal void Write(BinaryWriter output)
    {
        if(!Done || record==null) throw new InvalidOperationException();
        output.Write(wheelFormat==6 ? 0x36414348 : wheelFormat==5 ? 0x35414348 : tyres!=null ? 0x34414348 :
            Crawl ? 0x33414348 : Contour ? 0x32414348 : 0x31414348);
        output.Write(distance);
        output.Write(entry);
        output.Write(exit);
        output.Write(flank);
        if(tyres!=null)
            foreach(var point in tyres) {output.Write(point.X); output.Write(point.Y);}
        output.Write(Reason);
        output.Write(Frames);
        output.Write(Expanded);
        output.Write(Points);
        output.Write(Length);
        output.Write(record.Count);
        foreach(var sample in record)
        {
            output.Write(sample.Point.X);
            output.Write(sample.Point.Y);
            output.Write(sample.Tile.Y);
            output.Write(sample.Tile.Up);
        }
    }
}
