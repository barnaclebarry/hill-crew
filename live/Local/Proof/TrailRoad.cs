using System;
using System.IO;

namespace HillCrew.Local;

// Driver guidance for an explicit field experiment. Grid coordinates are
// metres along and across the chord to the real gate. Sampling never moves
// the car. Success is determined separately from the native trail events.
internal sealed partial class TrailRoad
{
    internal readonly record struct Tile(float Y,float Up);
    internal const float Spacing=1.7f;
    internal float Grid {get;}
    internal bool Fitted=>Grid<Spacing;
    private const int Near=32, Wide=96;
    // Subdivide the spacing of candidate centres only. Flanks remain
    // Grid metres away, even in the last pass through a tight turn.
    private readonly int stride;
    private int Turn=>2*stride;
    private int Choices=>2*Turn+1;
    internal float Pitch=>Grid/stride;
    internal bool Refined=>stride>1;
    internal int Width {get;}
    private int Count=>2*Width+1;
    private readonly float[,] cost,next;
    private readonly sbyte[,,] via;
    private readonly bool[,,] slow;
    private bool[] caution;
    private readonly Tile[,] capture;
    private Tile[] row,prior;
    private int columnCursor,lastColumn,lastTurn;
    private readonly int exit;
    private readonly float entry,distance;
    internal int Rows {get;}
    internal int Row {get;private set;}
    internal float Step {get;}
    internal float OriginY {get;}
    internal bool Finished {get;private set;}
    internal bool Reached {get;private set;}
    internal int[] Lane {get;private set;}
    internal int Missing {get;private set;}
    internal int Steep {get;private set;}
    internal int Banked {get;private set;}

    internal TrailRoad(float distance,float y,float lateralPerMetre,int exitTurn=0,bool record=false)
        : this(distance,y,lateralPerMetre,exitTurn,Near,record) {}

    private TrailRoad(float distance,float y,float lateralPerMetre,int exitTurn,int width,bool record,float grid=Spacing,
        bool refine=false)
    {
        if (distance is not (>=10 and <=540) || !float.IsFinite(y) || !float.IsFinite(lateralPerMetre) ||
            exitTurn is <-1 or >1 || grid is not (>=1.15f and <=Spacing))
            throw new ArgumentOutOfRangeException();
        Grid=grid;
        stride=refine ? 3 : 1;
        lastTurn=Turn;
        Width=lastColumn=width;
        this.distance=distance;
        entry=lateralPerMetre;
        exit=exitTurn;
        cost=new float[Count,Choices];
        next=new float[Count,Choices];
        row=new Tile[Count];
        prior=new Tile[Count];
        Rows=(int)MathF.Ceiling(distance/3.5f);
        if (record) capture=new Tile[Rows,Count];
        Step=distance/Rows;
        OriginY=y;
        via=new sbyte[Rows+1,Count,Choices];
        slow=new bool[Rows+1,Count,Choices];
        prior[Width]=new(y,1);
        for(int c=0;c<Count;c++)
            for(int h=0;h<Choices;h++) cost[c,h]=float.PositiveInfinity;
        int start=Turn+(int)MathF.Round(Math.Clamp(lateralPerMetre*Step/Pitch,-Turn,Turn));
        cost[Width,start]=0;
    }

    // Reprobe both flanks before committing to the last surviving lane.
    // Widen only once and only if a truck could reach the added columns.
    internal TrailRoad Wider() => Finished && !Reached && Width==Near && 2*(Row+1)+1>Near
        ? new TrailRoad(distance,OriginY,entry,exit,Wide,capture!=null,Grid) : null;

    // A narrow descent can have two adjacent dry rays between obstructions
    // and no complete three-column strip. Reprobe the actual truck width
    // plus a quarter metre outside each side. Never infer a third sample,
    // steer through a partial strip or decrease the grade requirements.
    internal TrailRoad Fit(float width,float center)
    {
        if(!Finished || Reached || Fitted || Row*Step>=60 || width is not (>=1.5f and <=3) ||
            !float.IsFinite(center)) return null;
        var grid=MathF.Max(1.15f,width*.5f+MathF.Abs(center)+.25f);
        return grid<Spacing ? new TrailRoad(distance,OriginY,entry,exit,Near,capture!=null,grid) : null;
    }
    // The near side can be obstructed in one row while a bank cuts into
    // the opposite side in the next. Survey the space between the rays
    // at the same actual truck width. No estimates from coarser surveys.
    internal TrailRoad Refine()=>Finished && !Reached && Fitted && !Refined && distance<=150
        ? new TrailRoad(distance,OriginY,entry,exit,Wide,capture!=null,Grid,true) : null;
    internal float ResurveyLead=>Math.Clamp(Row*Step*.34f,24,90);
    internal int ClearAtEnd {get;private set;}

    // A three-column strip samples centre and both margins. Reject tall
    // side obstacles, excessive bank, steep ground, water and sharp turns.
    private static bool Ground(Tile t)=>float.IsFinite(t.Y) && t.Up is >=.805f and <=1.001f;
    private bool Clear(Tile[] lane,int x)
    {
        if(x<stride || x>=lane.Length-stride) return false;
        for(int i=x-stride;i<=x+stride;i++) if(!Ground(lane[i])) return false;
        return true;
    }

    // Side slope relative to the truck, not the original survey axes.
    // Use the lane change in height and the two flank heights to resolve
    // the local grade along the perpendicular to the proposed segment.
    internal static float Bank(float along,float across,float length,float rise,float flankSlope)=>
        MathF.Abs((flankSlope*length*length-rise*across)/(along*length));

    internal void Sample(Func<float,float,Tile> probe)
    {
        if (Finished) return;
        int limit=Math.Min(Width,(2*(Row+1)+1)*stride);
        int budget=2*Near+1;
        for(int c=columnCursor;c<Count;c++)
        {
            for(int h=0;h<Choices;h++) next[c,h]=float.PositiveInfinity;
            if (Math.Abs(c-Width)>limit) {row[c]=default;continue;}
            if (budget--==0) {columnCursor=c;return;}
            var tile=row[c]=probe((Row+1)*Step,(c-Width)*Pitch);
            if (capture!=null && tile.Up!=0) capture[Row,c]=new(tile.Y-OriginY,tile.Up);
            if (tile.Up==0) Missing++;
            else if (!Ground(tile)) Steep++;
        }
        columnCursor=0;
        ClearAtEnd=0;
        float best=float.PositiveInfinity;
        int column=0,turn=0;
        bool goal=Row+1==Rows,centered=false;
        for(int c=stride;c<Count-stride;c++)
        {
            var t=row[c];
            if (!Clear(row,c)) continue;
            float cross=0;
            for(int i=c-stride;i<=c+stride;i++) cross=MathF.Max(cross,MathF.Abs(row[i].Y-t.Y));
            if (cross>.75f*(Grid/Spacing)) continue;
            ClearAtEnd++;
            for(int h=0;h<Choices;h++)
            {
                int delta=h-Turn, old=c-delta;
                if (old<stride || old>=Count-stride) continue;
                float dy=t.Y-prior[old].Y;
                float m=MathF.Sqrt(Step*Step+Pitch*Pitch*delta*delta);
                if (MathF.Abs(dy)>m*.62f) continue;
                float slope=(row[c+stride].Y-row[c-stride].Y)/(2*Grid);
                float bank=Bank(Step,delta*Pitch,m,dy,slope);
                // The steep bank on the measured approach reached .59
                // across the turning truck despite a .25 map cross grade.
                if (bank>.41f) {Banked++;continue;}
                slow[Row+1,c,h]=dy<-.285f*m || bank>.30f && dy<-.19f*m;
                // A real truck rounds the corner between rows. Prefer a
                // margin one row before a cliff and keep it past the far
                // edge, without rejecting the only measured narrow pass.
                float excess=MathF.Max(0,bank-.19f);
                float margin=140*excess*excess;
                if (Row>1 && (!Clear(prior,c) || !Clear(row,old))) margin+=6;
                if (!Clear(row,c-stride) || !Clear(row,c+stride)) margin+=2;
                if (Row>1 && (!Clear(prior,c-stride) || !Clear(prior,c+stride) ||
                    !Clear(row,old-stride) || !Clear(row,old+stride))) margin+=2;
                for(int k=Math.Max(h-stride,0);k<=Math.Min(h+stride,Choices-1);k++)
                {
                    float value=cost[old,k]+margin+m+14*(1-t.Up)+cross*cross*6+1.2f*MathF.Abs(dy)
                        +(MathF.Abs(c-Width)*.025f+Math.Abs(h-k)*3.1f)/stride;
                    if (!(value<next[c,h])) continue;
                    next[c,h]=value;
                    via[Row+1,c,h]=(sbyte)k;
                    // Incomplete sectors may only guide a short approach.
                    // They can never be reported as reaching the gate.
                    // Prefer a complete centre lane unconditionally. A
                    // bank on one shoulder can make the adjacent measured
                    // strip the only safe way to enter the marker. Require
                    // the fitted truck survey and at least .45 m of room
                    // inside the 1.75 m approach threshold. The original
                    // marker, physical gap and stock events still govern.
                    if(goal && c!=Width &&
                        (centered || !Fitted || Grid>1.30f || Math.Abs(c-Width)>stride)) continue;
                    if(goal && c==Width && !centered)
                    {
                        centered=true;
                        best=float.PositiveInfinity;
                    }
                    float score=value+MathF.Abs(c-Width)*Pitch;
                    // A bend is easier to negotiate when the last clear
                    // segment approaches the new heading. Never add a lane.
                    if(goal && exit!=0) score+=14*Math.Abs(delta-exit*stride)/stride;
                    if (!(score<best)) continue;
                    best=score;column=c;turn=h;
                }
            }
        }
        if (float.IsFinite(best))
        {
            lastColumn=column;lastTurn=turn;
            Row++;
            Array.Copy(next,cost,next.Length);
            (row,prior)=(prior,row);
            if (!goal) return;
            Reached=true;
        }
        Finished=true;
        Lane=new int[Row+1];
        caution=new bool[Row+1];
        for(int i=Row;i>0;i--)
        {
            Lane[i]=lastColumn-Width;
            caution[i]=slow[i,lastColumn,lastTurn];
            int previous=via[i,lastColumn,lastTurn];
            lastColumn-=lastTurn-Turn;
            lastTurn=previous;
        }
    }

    // A brake pulse on the approach leaves the tyres available to steer
    // on the descent. Keep the lower target until the rear wheels clear.
    internal bool Descending(float along)
    {
        if (!Finished || !float.IsFinite(along)) throw new InvalidOperationException();
        int end=Math.Min(Row,(int)MathF.Ceiling((along+9)/Step));
        for(int i=Math.Max(1,(int)MathF.Ceiling((along-2)/Step));i<=end;i++)
            if (caution[i]) return true;
        return false;
    }

    // A private, origin-free survey for reproducing the exact lane choice
    // in TrailRoadTests. Includes the first impassable row when blocked.
    // No input replay or file reader is part of the in-game pilot.
    internal void Write(BinaryWriter output)
    {
        if (!Finished || capture==null) throw new InvalidOperationException();
        output.Write(Refined ? 0x33524348 : Fitted ? 0x32524348 : 0x31524348);
        output.Write(distance);
        output.Write(entry);
        output.Write(exit);
        output.Write(Width);
        output.Write(Row);
        output.Write(Reached);
        output.Write(Missing);
        output.Write(Steep);
        output.Write(ClearAtEnd);
        if(Fitted) output.Write(Grid);
        foreach (int column in Lane) output.Write((sbyte)column);
        for(int r=0;r<Row+(Reached ? 0 : 1);r++)
            for(int c=0;c<Count;c++)
            {
                output.Write(capture[r,c].Y);
                output.Write(capture[r,c].Up);
            }
    }

    internal float Across(float distance)
    {
        if (!Finished || !float.IsFinite(distance)) throw new InvalidOperationException();
        float i=Math.Clamp(distance/Step,0,Row);
        int a=(int)i;
        return Pitch*(Lane[a]+(Lane[Math.Min(a+1,Row)]-Lane[a])*(i-a));
    }

    // Signed radians toward the aim point, measured yaw rate about world up.
    // Keep steering while coasting. A brake request never reverses a crawl.
    internal static int Controls(float error,float yawRate,float speed,float limit,bool halt)
    {
        if (!float.IsFinite(error) || !float.IsFinite(yawRate) || speed is not (>=0 and <=20) ||
            limit is not (>=1 and <=8)) throw new ArgumentOutOfRangeException();
        if (halt) return speed>1.1f ? 8 : 0;
        float turn=error-.37f*yawRate;
        int steering=turn>.087f ? 4 : turn<-.087f ? 2 : 0;
        return steering | (speed>limit+1.6f ? 8 : speed<limit ? 1 : 0);
    }
}
