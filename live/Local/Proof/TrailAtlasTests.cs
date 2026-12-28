using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Tile = HillCrew.Local.TrailRoad.Tile;

namespace HillCrew.Local;

internal sealed partial class TrailAtlas
{
    // Only compiled in the offline runner. Do not load routes in the game.
    internal static TrailAtlas Replay(byte[] data)
    {
        if(data==null || data.Length>ProbeLimit*16+96) throw new InvalidDataException();
        using var input=new BinaryReader(new MemoryStream(data));
        int version=input.ReadInt32();
        if(version is not (0x31414348 or 0x32414348 or 0x33414348 or 0x34414348 or 0x35414348 or 0x36414348)) throw new InvalidDataException();
        var atlas=new TrailAtlas(input.ReadSingle(),input.ReadSingle(),input.ReadSingle(),input.ReadSingle(),
            contour:version!=0x31414348,crawl:version is 0x33414348 or 0x34414348 or 0x35414348 or 0x36414348);
        if(version is 0x34414348 or 0x35414348 or 0x36414348)
        {
            var wheels=new Vector2[4];
            for(int i=0;i<4;i++) wheels[i]=new(input.ReadSingle(),input.ReadSingle());
            if(!atlas.FitWheels(wheels,(version>>24)-'0')) throw new InvalidDataException("Unusable wheel geometry.");
        }
        string reason=input.ReadString();
        int frames=input.ReadInt32(),expanded=input.ReadInt32(),points=input.ReadInt32();
        float length=input.ReadSingle();
        int count=input.ReadInt32();
        if(frames is <0 or >4096 || count is <0 or >ProbeLimit || !float.IsFinite(length) ||
            input.BaseStream.Length-input.BaseStream.Position!=count*16) throw new InvalidDataException();
        for(int i=0;i<frames && !atlas.Done;i++)
            atlas.Sample((x,y)=>
            {
                var sample=new Vector2(input.ReadSingle(),input.ReadSingle());
                if(!(Vector2.Distance(sample,new(x,y))<.001f)) throw new InvalidDataException("Different survey.");
                return new Tile(input.ReadSingle(),input.ReadSingle());
            });
        if(reason=="SurveyTime") atlas.StopSurvey();
        if(!atlas.Done || atlas.Reason!=reason || atlas.Frames!=frames || atlas.Expanded!=expanded ||
            atlas.Points!=points || !(MathF.Abs(atlas.Length-length)<.001f) ||
            atlas.Probes!=count || input.BaseStream.Position!=data.Length) throw new InvalidDataException("Different route.");
        return atlas;
    }

    internal void CheckPath(Action<bool> check,int? gateColumn=0)
    {
        check(Reached && path.Length>1 && path[0].Metres==0 &&
            (Contour ? Vector2.Distance(path[^1].Position,goal)<=1.301f : path[^1].Position.X>=distance-.01f) &&
            (gateColumn==null || path[^1].Cell.Y==gateColumn) && Vector2.Distance(path[^1].Position,goal)<2.25f &&
            path[^1].Metres<=distance*1.55f);
        check(!Guide(path[^1].Position,3,out _,out _));
        check(!Guide(new(-5,0),0,out _,out _));
        check(!Guide(default,15,out _,out _) && !Guide(default,float.NaN,out _,out _));
        float previous=0;
        for(int i=1;i<path.Length;i++)
        {
            var a=path[i-1];var b=path[i];
            if(!checkedEdges.ContainsKey(b.Cell) || retired.Contains(b.Cell) ||
                (Contour ? i>1 && Math.Abs(a.Cell.Heading-b.Cell.Heading)>5 :
                    Math.Abs(a.Cell.Heading-b.Cell.Heading)>1)) throw new InvalidOperationException("Unverified turn.");
            foreach(float amount in new[]{0f,.25f,.5f,.75f,1})
            {
                var p=Vector2.Lerp(a.Position,b.Position,amount);
                if(!Guide(p,3,out var aim,out _) || Progress<previous-.001f || Progress-previous>1.75f ||
                    !float.IsFinite(aim.X) || !float.IsFinite(aim.Y) || Vector2.Distance(p,aim)>9.01f)
                    throw new InvalidOperationException("Path skipped a turn.");
                previous=Progress;
            }
        }
        check(MathF.Abs(previous-Length)<.01f && !Guide(path[0].Position,1,out _,out _));
    }

    internal void CheckShelf(Action<bool> check,bool fitted=false)
    {
        check(wheelFormat>=5 && Reached && stripPhase>CrawlOffsets.Length);
        if(fitted)
        {
            check(stripPhase==CrawlOffsets.Length+NearOffsets.Length+1);
            check(NoseGuide && MathF.Abs(RearAxle+1.13f)<.001f);
            check(Guide(Vector2.Zero,1.75f,out var aim,out _) && aim.Length()<=TrailCrawl.Look+.001f);
            check(path.Length==22 && MathF.Abs(path[^1].Position.X-distance+quarterTrack)<.001f);
        }
        else check(!NoseGuide);
        for(int i=2;i<path.Length-1;i++) check(path[i].MeasuredTracks);
        check(segment==0 && high==0 && Progress==0 && Offset==0);
        check(TracksCrawl(1.55f,.081f,.175f) && TracksCrawl(1.75f,.070f,.245f));
        check(!TracksCrawl(1.75f,0,.245f)); // A locked steering rack misses this bend.
        check(segment==0 && high==0 && Progress==0 && Offset==0);
        CheckPath(check,null);
    }

    internal void CheckTracks(Action<bool> check,bool gap,bool open)
    {
        check(tyres!=null && trackChecks>0 && WheelSurvey()!=null);
        if(gap) { check(!Reached && trackMisses>0); return; }
        check(Reached);
        if(open)
        {
            // Either side of the uneven patch is open. Prefer a level
            // support rectangle to driving straight over the high corner.
            check(Array.Exists(path,p=>MathF.Abs(p.Position.Y)>.4f));
            check(!Array.Exists(path,p=>p.Diagonal>.15f));
        }
        else check(Array.Exists(path,p=>p.MeasuredTracks && p.Diagonal>.15f));
        CheckPath(check,null);
    }
}

public static class TrailAtlasTests
{
    // Steering-only regression. The three observed approaches yielded
    // ~.15 s lag, .175-.245 s response and .070-.081 rad/m curvature.
    // Prescribe speeds, not tyre forces. The real drive and stock events
    // remain mandatory; this only catches bad guidance before a field trip.
    private static bool Follow(TrailAtlas route,Func<float,float,Tile> ground,int sign,int hz)
    {
        var delay=new Queue<float>(new float[(int)MathF.Round(.15f*hz)]);
        var p=Vector2.Zero;
        float speed=5.75f,steer=0,heading=sign*.19f,decay=MathF.Exp(-1/(.21f*hz));
        static Vector2 Facing(float a)=>new(MathF.Cos(a),MathF.Sin(a));
        for(int i=0;i<hz*190;i++)
        {
            var forward=Facing(heading);
            var side=new Vector2(-forward.Y,forward.X)*.9f;
            bool Clear(Vector2 q)=>ground(q.X,q.Y).Up is >=.805f and <=1;
            if(!Clear(p) || !Clear(p+side) || !Clear(p-side)) return false;
            float remaining=Vector2.Distance(p,new(422.77f,0));
            if(remaining<2.25f) return Vector2.Dot(forward,Facing(-.055f*sign))>.58f;
            if(!route.Guide(p,speed,out var aim,out var descent)) return false;
            var f=Vector2.Normalize(aim-p);
            float error=MathF.Atan2(f.Y*forward.X-f.X*forward.Y,Vector2.Dot(forward,f));
            if(!(MathF.Abs(error)<1.45f)) return false;
            speed=remaining<10 || descent ? 2.25f : MathF.Abs(error)>.27f ? 3.7f : 5.75f;
            int keys=TrailRoad.Controls(error,steer*.0752f*speed,speed,speed,false);
            delay.Enqueue((keys&4)>0 ? 1 : (keys&2)>0 ? -1 : 0);
            steer=steer*decay+delay.Dequeue()*(1-decay);
            float step=speed/hz,turn=steer*.0752f*step;
            p+=Facing(heading+.5f*turn)*step;
            heading+=turn;
        }
        return false;
    }

    public static string Replay(byte[] data)
    {
        var p=TrailAtlas.Replay(data);
        return $"{p.Reason}, {p.Probes} measurements, {p.Frames} updates, {p.Expanded} nodes, " +
            $"{p.Points} positions, {p.Plans} plans, {p.FailedEdges} blocked sections, {p.Length:F2} m";
    }

    public static int Check()
    {
        int count=0;
        void Check(bool valid)
        {
            if(!valid) throw new InvalidOperationException("Trail atlas check "+count);
            count++;
        }
        void Run(TrailAtlas atlas,Func<float,float,Tile> probe)
        {
            int peak=0;
            while(!atlas.Done && atlas.Frames<4096)
            {
                int prior=atlas.Probes;
                atlas.Sample(probe);
                peak=Math.Max(peak,atlas.Probes-prior);
            }
            Check(peak<=65 && atlas.Probes<=45000 && atlas.Expanded<=180000 && atlas.Done);
        }
        void RoundTrip(TrailAtlas atlas)
        {
            using var stream=new MemoryStream();
            using(var writer=new BinaryWriter(stream)) atlas.Write(writer);
            var bytes=stream.ToArray();
            var copy=TrailAtlas.Replay(bytes);
            Check(copy.Points==atlas.Points && copy.FailedEdges==atlas.FailedEdges &&
                copy.Reached==atlas.Reached && copy.NoseGuide==atlas.NoseGuide && copy.Flank==atlas.Flank);
            try { TrailAtlas.Replay(bytes[..^1]);Check(false); } catch(InvalidDataException){Check(true);}
            if(atlas.Probes>0)
            {
                bytes[^13]^=0x40;
                try { TrailAtlas.Replay(bytes);Check(false); } catch(InvalidDataException){Check(true);}
            }
        }
        foreach(var sign in new[]{1,-1})
        {
            Tile Open(float x,float y)=>new(-.131f*x,.9915f);
            // A short leg can also need a pass beside a bank. Require
            // measured flanks at right angles to the curves and a true
            // return into the original checkpoint's 1.75 m window.
            foreach(bool wet in new[]{false,true})
            {
                var bend=new TrailAtlas(58.6f,-.144f*sign,.073f*sign,1.15f,true);
                Run(bend,(x,y)=>x>34 && x<42 && (wet || y*sign> -3.2f) ? default : Open(x,y));
                Check(bend.Reached!=wet);
                if(!wet)
                {
                    Check(bend.Length>58.6f && bend.Flank==1.15f);
                    bend.CheckPath(Check,null);
                }
                RoundTrip(bend);
            }
            // Across a diagonal shelf, a straight arrival would exceed
            // the bank limit. A turn can align both tyres with the slope.
            Tile Shelf(float x,float y)=>new(.04f*x-.44f*y*sign*Math.Clamp((x-42)/9,0,1),.91f);
            var shelf=new TrailAtlas(58.83f,-.137f*sign,.0956f*sign,1.15f,true,true);
            Run(shelf,Shelf);
            Check(shelf.Reached && shelf.Banked>0 && shelf.Length>58.83f);
            shelf.CheckPath(Check,null);
            RoundTrip(shelf);
            var shifted=new TrailAtlas(58.83f,-.137f*sign,.0956f*sign,1.15f,true,true);
            Run(shifted,(x,y)=>x is >58.48f and <58.70f ? default : Open(x,y));
            Check(shifted.Reached && shifted.Plans>1 && shifted.FailedEdges>0);
            shifted.CheckPath(Check,null);
            RoundTrip(shifted);
            // One truck-width, constant 23.27 degree shelf. The ordinary
            // pass must still reject it. The opt-in pass must reject a
            // missing tyre track between rows, or a slope above its cap.
            foreach(int variant in new[]{0,1,2,3})
            {
                var crawl=new TrailAtlas(58.83f,0,0,1.15f,true,true,variant!=0);
                Tile Narrow(float x,float y)
                {
                    if(Math.Abs(y)>1.151f || variant==2 && y*sign>1 && x is >8 and <8.8f) return default;
                    return new((variant==3 ? .4409f : .43f)*y*sign,.91f);
                }
                Run(crawl,Narrow);
                Check(crawl.Reached==(variant==1));
                if(crawl.Reached) crawl.CheckPath(Check);
                RoundTrip(crawl);
            }
            // Both directions of twist on a strip that is dry and clear
            // at the centre and outer flanks. A void exactly under a wheel
            // must not be certified from its neighbours. A wider strip
            // offers the same measured ridge with room to go around it.
            Vector2[] tyres={new(.78f,-1.2f),new(-.78f,1.3f),new(.78f,1.3f),new(-.78f,-1.2f)};
            foreach(int variant in new[]{0,1,2})
            {
                var route=new TrailAtlas(58.6f,0,0,1.15f,true,true,true);
                Check(!route.FitWheels(tyres.AsSpan(1)));
                Check(!route.FitWheels(tyres,3) && !route.FitWheels(tyres,7));
                foreach(var invalid in new[]{tyres[1],new Vector2(1.18f,-1.2f),
                    new Vector2(.78f,-2),new Vector2(float.NaN,-1.2f)})
                {
                    var bad=(Vector2[])tyres.Clone();
                    bad[0]=invalid;
                    Check(!route.FitWheels(bad));
                }
                Check(route.FitWheels(tyres) && !route.FitWheels(tyres));
                Tile Twist(float x,float y)
                {
                    float side=y*sign;
                    if(variant!=2 && MathF.Abs(y)>1.151f) return default;
                    if(variant==1 && x is >9 and <21 && side is >.5f and <.95f) return default;
                    return new(x is >12 and <18 && side is >.5f and <1.3f ? .34f : 0,1);
                }
                Run(route,Twist);
                route.CheckTracks(Check,variant==1,variant==2);
                RoundTrip(route);
            }
            // The measured leg was 58.78 m, with entry/exit yaw -7/+5.5
            // degrees, 1.51 m track and 2.53 m wheelbase. Exercise both
            // directions on an invented shelf, never a copied height map.
            Vector2[] mounts={new(-.75f,1.40f),new(.76f,1.40f),new(-.75f,-1.13f),new(.76f,-1.13f)};
            Tile NarrowShelf(float x,float y)
            {
                float bend=-4.5f*MathF.Sin(x*MathF.PI/58.78f)+.95f*MathF.Sin(.4f*(x-30));
                float half=x<24 || x>43 ? 2.15f : 1.34f;
                return MathF.Abs(y*sign-bend)>half ? default : new Tile(-y*sign*.20f,.98f);
            }
            foreach(int format in new[]{4,5,6})
            {
                var narrowRoute=new TrailAtlas(58.78f,-.123f*sign,.096f*sign,1.15f,true,true,true);
                Check(narrowRoute.FitWheels(mounts,format));
                Run(narrowRoute,NarrowShelf);
                if(format>=5) narrowRoute.CheckShelf(Check);
                else Check(!narrowRoute.Reached && narrowRoute.Reason=="Disconnected");
                RoundTrip(narrowRoute);
            }
            // An offset bend leaves a contact gap on every fixed strip.
            // Changing the section spacing should resolve it without moving
            // a wheel or accepting any invalid height.
            Tile OffsetShelf(float x,float y)
            {
                float bend=-4.5f*MathF.Sin(x*MathF.PI/58.78f)+.85f*MathF.Sin(.4f*(x-30));
                float half=x<24 || x>43 ? 2.15f : 1.30f;
                return MathF.Abs(y*sign-bend)>half ? default : new Tile(-y*sign*.20f,.98f);
            }
            foreach(int format in new[]{5,6})
            {
                var fittedRoute=new TrailAtlas(58.78f,-.123f*sign,.096f*sign,1.15f,true,true,true);
                Check(fittedRoute.FitWheels(mounts,format));
                Run(fittedRoute,OffsetShelf);
                if(format==6) fittedRoute.CheckShelf(Check,true);
                else Check(!fittedRoute.Reached && fittedRoute.Reason=="Disconnected");
                RoundTrip(fittedRoute);
            }
            var cut=new TrailAtlas(58.78f,-.123f*sign,.096f*sign,1.15f,true,true,true);
            Check(cut.FitWheels(mounts));
            Run(cut,(x,y)=>x is >28 and <33 ? default : NarrowShelf(x,y));
            Check(!cut.Reached && cut.Reason is "Disconnected" or "Budget" && !cut.Guide(default,1,out _,out _));
            RoundTrip(cut);
            foreach(var hazard in new[]{default(Tile),new Tile(0,.8049f),new Tile(40,1)})
            {
                var split=new TrailAtlas(58.83f,-.137f*sign,.0956f*sign,1.15f,true,true);
                Run(split,(x,y)=>x>31 && x<47 ? hazard : Open(x,y));
                Check(!split.Reached && split.Reason is "Disconnected" or "Budget" &&
                    !split.Guide(default,0,out _,out _));
                RoundTrip(split);
            }
            var straight=new TrailAtlas(422.77f,.19f*sign,0,1.15f,true);
            Run(straight,Open);
            Check(straight.Reached && straight.Length<424 && straight.FailedEdges==0);
            straight.CheckPath(Check);
            RoundTrip(straight);

            // The gate itself is clear, but even a straight final edge
            // would place the left or right tyres on the steep bank.
            Tile Bank(float x,float y)=>x>405 && y*sign<-.25f ? new Tile(0,.74f) : Open(x,y);
            var edge=new TrailAtlas(422.77f,.19f*sign,-.055f*sign,1.15f,true);
            Run(edge,Bank);
            Check(edge.Reached && edge.FailedEdges>0);
            edge.CheckPath(Check,sign);
            RoundTrip(edge);
            var steering=new TrailAtlas(422.77f,.19f*sign,-.055f*sign,1.15f);
            Run(steering,Bank);
            Check(Follow(steering,Bank,sign,60));

            // Repeated narrow obstructions between observations on the
            // coarse scan need early neighbor checks during replanning.
            Tile Posts(float x,float y)=>x>35 && x<345 && MathF.Abs(y*sign-1.15f)<.01f &&
                (int)x%15<8 ? default : Open(x,y);
            var posts=new TrailAtlas(422.77f,0,0,1.15f,true);
            Run(posts,Posts);
            Check(posts.Reached && posts.FailedEdges>=10 && posts.Plans>1);
            posts.CheckPath(Check,null);
            RoundTrip(posts);

            // A narrow strip between the former candidate centres.
            // Both flanks of the measured truck have to fit it. A
            // wider truck or a tall lip on just one edge must fail.
            Tile Cut(float x,float right,bool ledge)
            {
                if(x<3) return default;
                if(x<48 || x>83) return Open(x,right);
                float y=right*sign;
                if(y<0 || y>2.55f) return default;
                var t=Open(x,right);
                return ledge && y>2 ? new Tile(t.Y+.58f,t.Up) : t;
            }
            var through=new TrailAtlas(136,0,0,1.15f,true);
            Run(through,(x,y)=>Cut(x,y,false));
            Check(through.Reached && through.Length>136);
            through.CheckPath(Check);
            RoundTrip(through);
            foreach(bool lip in new[]{false,true})
            {
                var closed=new TrailAtlas(136,0,0,lip ? 1.15f : 1.5f,true);
                Run(closed,(x,y)=>Cut(x,y,lip));
                Check(!closed.Reached && (!lip || closed.Banked>0));
                RoundTrip(closed);
            }

            // The measured approach reached a blockage after about 210 m.
            // These long barriers and their far-side openings are synthetic.
            foreach(var width in new[]{6,19,42,70})
            {
                var detour=new TrailAtlas(422.77f,.19f*sign,0,1.15f,true);
                Run(detour,(x,y)=>x>195 && x<253 && y*sign<width ? default : Open(x,y));
                Check(detour.Reached && detour.Length>424 && detour.Length<500);
                detour.CheckPath(Check);
                RoundTrip(detour);
            }

            var sweep=new TrailAtlas(422.77f,.19f*sign,0,1.15f,true);
            Run(sweep,(x,y)=>x>200 && x<236 && y*sign<60 || x>280 && x<320 && y*sign>0
                ? new Tile(0,.55f) : Open(x,y));
            Check(sweep.Reached && sweep.Length>460);
            sweep.CheckPath(Check);
            RoundTrip(sweep);
            // A tightly spaced second bend used to face the truck away
            // from the next leg. The separate bluff clipped an inside tyre
            // despite a clear centre and a navigable outside verge.
            foreach(var hz in new[]{30,60})
            foreach(var bluff in new[]{false,true})
            {
                Tile Turns(float x,float right)
                {
                    float y=right*sign;
                    bool blocked=bluff ? x>196 && x<253 && y<67 && y>-51 :
                        x>200 && x<236 && y<60 || x>280 && x<320 && y>0;
                    return blocked ? default : Open(x,right);
                }
                var truck=new TrailAtlas(422.77f,.19f*sign,-.055f*sign,1.15f);
                Run(truck,Turns);
                Check(truck.Reached && Follow(truck,Turns,sign,hz));
            }

            // An obstruction invisible to a centre-only coarse plan must
            // invalidate that edge during the physical flank inspection.
            var flank=new TrailAtlas(140,0,0,1.15f,true);
            Run(flank,(x,y)=>x>65 && x<71 && MathF.Abs(y*sign-1.15f)<.01f ? default : Open(x,y));
            Check(flank.Reached && flank.FailedEdges>0 && flank.Plans>1 && flank.Length>140);
            flank.CheckPath(Check);
            RoundTrip(flank);
        }
        // Farther strips are easy to reach but lie outside the stop
        // radius. A clear centre alone cannot authorize that diversion.
        var blocked=new TrailAtlas(96,0,0,1.15f,true);
        Run(blocked,(x,y)=>x>90 && MathF.Abs(y) is >.05f and <2.9f ? default : new Tile(0,1));
        Check(!blocked.Reached && !blocked.Guide(default,0,out _,out _));
        RoundTrip(blocked);
        var missing=new TrailAtlas(110,0,0,1.15f,true);
        Run(missing,(x,y)=>default);
        Check(!missing.Reached && missing.Reason=="Goal" && missing.Probes==1 &&
            !missing.Guide(default,0,out _,out _));
        RoundTrip(missing);
        var slow=new TrailAtlas(200,0,0,1.15f,true);
        slow.Sample((x,y)=>new Tile(0,1));
        slow.StopSurvey();
        Check(slow.Done && !slow.Reached && slow.Reason=="SurveyTime");
        RoundTrip(slow);
        foreach(var hazard in new[]{default(Tile),new Tile(0,.8049f),new Tile(40,1),new Tile(float.NaN,1)})
        {
            var barrier=new TrailAtlas(104,0,0,1.15f,true);
            Run(barrier,(x,y)=>x>18 && x<44 ? hazard : new Tile(0,1));
            Check(!barrier.Reached && barrier.Reason is "Disconnected" or "Budget");
            RoundTrip(barrier);
        }
        return count;
    }
}
