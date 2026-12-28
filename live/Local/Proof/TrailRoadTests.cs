using System;
using System.IO;

namespace HillCrew.Local;

internal sealed partial class TrailRoad
{
    internal static TrailRoad Replay(byte[] data)
    {
        if(data==null || data.Length>250000) throw new InvalidDataException();
        using var input=new BinaryReader(new MemoryStream(data));
        int version=input.ReadInt32();
        if(version is not (0x31524348 or 0x32524348 or 0x33524348)) throw new InvalidDataException();
        float length=input.ReadSingle(), heading=input.ReadSingle();
        int bend=input.ReadInt32(), width=input.ReadInt32(), rows=input.ReadInt32();
        bool reached=input.ReadBoolean();
        int missing=input.ReadInt32(), steep=input.ReadInt32(), clear=input.ReadInt32();
        if(width!=Near && width!=Wide) throw new InvalidDataException();
        bool refined=version==0x33524348;
        float grid=version!=0x31524348 ? input.ReadSingle() : Spacing;
        if(version!=0x31524348 && grid is not (>=1.15f and <Spacing) ||
            refined && (width!=Wide || length>150)) throw new InvalidDataException();
        var road=new TrailRoad(length,0,heading,bend,width,false,grid,refined);
        if(rows<0 || rows>road.Rows || reached!=(rows==road.Rows)) throw new InvalidDataException();
        var lane=new int[rows+1];
        for(int i=0;i<=rows;i++) lane[i]=input.ReadSByte();
        var tiles=new Tile[rows+(reached ? 0 : 1),road.Count];
        for(int r=0;r<tiles.GetLength(0);r++)
            for(int c=0;c<road.Count;c++)
                tiles[r,c]=new(input.ReadSingle(),input.ReadSingle());
        if(input.BaseStream.Position!=data.Length) throw new InvalidDataException();
        while(!road.Finished)
        {
            if(road.Row>=tiles.GetLength(0)) throw new InvalidDataException("Route exceeded measured rows.");
            road.Sample((_,across)=>tiles[road.Row,width+(int)MathF.Round(across/road.Pitch)]);
        }
        if(road.Missing!=missing || road.Steep!=steep || road.ClearAtEnd!=clear ||
            road.Row!=rows || road.Reached!=reached || !lane.AsSpan().SequenceEqual(road.Lane))
            throw new InvalidDataException("Different terrain classification or lane.");
        return road;
    }
}

public static class TrailRoadTests
{
    // Only compiled by the offline checks. Use a closed private survey.
    public static string Replay(byte[] survey)
    {
        var road=TrailRoad.Replay(survey);
        return $"Rows {road.Row}/{road.Rows}, reached {road.Reached}, clear {road.ClearAtEnd}, " +
            $"missing {road.Missing}, steep {road.Steep}, lateral {road.Across(road.Row*road.Step):F1} m";
    }

    public static int Check()
    {
        int checks=0;
        void Check(bool valid)
        {
            if(!valid) throw new InvalidOperationException("Trail road check "+checks);
            checks++;
        }
        void RoundTrip(TrailRoad original)
        {
            using var stream=new MemoryStream();
            using(var writer=new BinaryWriter(stream)) original.Write(writer);
            var bytes=stream.ToArray();
            var replay=TrailRoad.Replay(bytes);
            Check(replay.OriginY==0 && replay.Width==original.Width && replay.Row==original.Row &&
                replay.Grid==original.Grid && replay.Pitch==original.Pitch);
            foreach(int i in new[]{0,25,original.Fitted ? 41 : 37})
            {
                bytes[i]^=1;
                try {TrailRoad.Replay(bytes);Check(false);} catch(InvalidDataException){Check(true);}
                bytes[i]^=1;
            }
            try {TrailRoad.Replay(bytes[..^1]);Check(false);} catch(EndOfStreamException){Check(true);}
        }
        // First signed attempt ran out of lanes at row 66 of 121. Waiting
        // until 24 m before the break left a 43-degree entry and just six
        // rows before another stop. The extended ground here is synthetic.
        foreach(int side in new[]{1,-1})
        {
            // Measured descent. At the start of the turn velocity and
            // heading diverged by roughly 50 degrees. Map cross grade
            // alone looked acceptable for a truck turning across it.
            const float run=3.486f;
            var bank=TrailRoad.Bank(run,-side*3.4f,MathF.Sqrt(run*run+3.4f*3.4f),-1.14f,-side*.25f);
            Check(bank>.56f && bank<.60f);
            Check(MathF.Abs(TrailRoad.Bank(run,0,run,-1.14f,-side*.25f)-.25f)<.001f);
            // Project the bank onto synthetic ground. A diagonal launch
            // cuts across it, but a straight descent is feasible slowly.
            TrailRoad.Tile Downhill(float along,float cross)=>new(-.54f*along-.25f*side*cross,.86f);
            var diagonal=new TrailRoad(140,0,-1f*side);
            while(!diagonal.Finished) diagonal.Sample(Downhill);
            Check(!diagonal.Reached && diagonal.Row==0 && diagonal.Banked>0);
            var straight=new TrailRoad(140,0,0);
            while(!straight.Finished) straight.Sample(Downhill);
            Check(straight.Reached && straight.Descending(3) && straight.Descending(130));
            var shoulder=new TrailRoad(140,0,0);
            while(!shoulder.Finished) shoulder.Sample((along,cross)=>
                new(-.37f*Math.Clamp(along-35,0,14),along>35 && along<=49 ? .938f : 1));
            Check(shoulder.Reached && !shoulder.Descending(24) && shoulder.Descending(27) &&
                shoulder.Descending(50) && !shoulder.Descending(52));
            int calls=0;
            bool blocked=false;
            TrailRoad.Tile Survey(float along,float cross)
            {
                calls++;
                if (along>106 && along<120 && side*cross<38) return new(0,.675f);
                if (along>233 && along<246 && (blocked || side*cross<70)) return default;
                return new(0,1);
            }
            var sector=new TrailRoad(422.77f,0,.194f*side,record:true);
            while(!sector.Finished) sector.Sample(Survey);
            RoundTrip(sector);
            Check(!sector.Reached && sector.Row==66 && sector.ClearAtEnd==0 &&
                sector.ResurveyLead>72 && sector.ResurveyLead<90);
            foreach(bool barrier in new[]{false,true})
            {
                blocked=barrier;
                var wide=sector.Wider();
                Check(wide!=null && wide.Width>sector.Width);
                int frames=0,peak=0;
                while(!wide.Finished && ++frames<500)
                {
                    calls=0;
                    wide.Sample(Survey);
                    peak=Math.Max(peak,calls);
                }
                Check(wide.Finished && wide.Wider()==null && peak==65);
                RoundTrip(wide);
                if (barrier) Check(!wide.Reached && wide.Row==66 && wide.ClearAtEnd==0);
                else Check(wide.Reached && wide.Across(235)*side>70 && wide.Across(430)==0);
            }
            var trapped=new TrailRoad(216.29f,0,.93f*side);
            while(!trapped.Finished) trapped.Sample((p,q)=>p<24 ? new(0,1) : default);
            Check(trapped.Row==6 && !trapped.Reached && trapped.Wider()==null);

            // Two adjacent dry samples at row 8 of a 208 m approach. The
            // unobserved space is synthetic. Reprobe both shoulders at the
            // measured width, retaining the same grade and obstruction gates.
            bool blockedFlank=false;
            TrailRoad.Tile Slot(float along,float cross)
            {
                float x=cross*side;
                if(along>26 && along<30 && (x>-.75f || x<(blockedFlank ? -3.2f : -4.2f))) return default;
                return new(-.2f*along, .98f);
            }
            var descentLane=new TrailRoad(208.316f,0,.52f*side,record:true);
            while(!descentLane.Finished) descentLane.Sample(Slot);
            Check(!descentLane.Reached && descentLane.Row==7 && !descentLane.Fitted);
            Check(descentLane.Fit(0,0)==null && descentLane.Fit(1.8f,float.NaN)==null && descentLane.Fit(2.9f,0)==null &&
                descentLane.Fit(1.8f,.6f)==null && descentLane.Fit(float.NaN,0)==null && straight.Fit(1.8f,0)==null);
            foreach(bool flankBlocked in new[]{false,true})
            {
                blockedFlank=flankBlocked;
                var fit=descentLane.Fit(1.9f,.05f*side);
                Check(fit.Fitted && fit.Grid==1.25f);
                while(!fit.Finished) fit.Sample(Slot);
                Check(fit.Fit(1.7f,0)==null && fit.Reached!=flankBlocked);
                if(!flankBlocked) Check(MathF.Abs(fit.Across(8*fit.Step)+2.5f*side)<.01f);
                RoundTrip(fit);
            }

            // The first checkpoint sits on a final bank. The measured
            // centre step is .55 m at 1.15 m spacing. The same probe
            // from the next lane measures .41 m and .27 m on its flanks.
            TrailRoad.Tile Shoulder(float along,float across)
            {
                float y=across*side;
                float z=along<49 ? -.074f*along : -3.68f-(y<0 ? .48f*y :
                    .356f*Math.Min(y,1.15f)+.235f*Math.Max(y-1.15f,0));
                return new(z,.93f);
            }
            var marker=new TrailRoad(49.92f,0,-.27f*side,record:true);
            while(!marker.Finished) marker.Sample(Shoulder);
            Check(!marker.Reached && marker.Row==14 && marker.ClearAtEnd>0);
            foreach(string scenario in new[]{"offset","blocked","wide","center"})
            {
                var fit=marker.Fit(scenario=="wide" ? 2.4f : 1.79f,0);
                while(!fit.Finished) fit.Sample((x,y)=>
                    scenario=="blocked" && x>49 && y*side>2 ? default :
                    scenario=="center" ? new(-.074f*x,.99f) : Shoulder(x,y));
                Check(fit.Reached==(scenario is "offset" or "center"));
                if(fit.Reached) Check(fit.Across(50)==(scenario=="offset" ? side*1.15f : 0));
                RoundTrip(fit);
            }

            // A 58.6 m leg ran out of strips at 41.4 m. The preceding
            // flank was obstructed at -5.75 m. Model the narrow channel
            // on each side. Each pass must check both 1.15 m shoulders
            // independently, including any obstacle between the tracks.
            const float length=58.6f;
            TrailRoad.Tile Chicane(float x,float y)
            {
                float r=side*y;
                if(x>14 && x<23 && (r< -6.1f || r> -2.05f)) return default;
                if(x>30 && x<33 && r> -4.17f || x>33 && x<36 && r< -6.1f) return default;
                if(x>36 && x<40 && r< -5.60f) return default;
                if(x>40 && x<42 && r> -3.86f) return new(1,.78f);
                return new(0,1);
            }
            var bend=new TrailRoad(length,0,-.145f*side,record:true);
            while(!bend.Finished) bend.Sample(Chicane);
            Check(!bend.Reached && bend.Refine()==null);
            var blockedLane=bend.Fit(1.79f,0);
            Check(blockedLane.Refine()==null);
            while(!blockedLane.Finished) blockedLane.Sample(Chicane);
            Check(!blockedLane.Reached && blockedLane.Row==11 && blockedLane.Grid==1.15f);
            foreach(var hazard in new[]{"none","wet","inside","bank","wide","grade"})
            {
                var dense=blockedLane.Refine();
                Check(dense.Fitted && dense.Refined && dense.Grid==1.15f && dense.Pitch>.38f && dense.Pitch<.39f);
                int count=0;
                while(!dense.Finished)
                {
                    count=0;
                    dense.Sample((x,y)=>
                    {
                        count++;
                        float r=side*y;
                        if(x>40 && x<42)
                        {
                            if(hazard=="wet" || hazard=="wide" && r< -5.99f ||
                                hazard=="inside" && r> -5.62f && r< -4.16f) return default;
                            if(hazard=="grade") return new(2.9f,1);
                            if(hazard=="bank") return new(.45f*r,.91f);
                        }
                        return Chicane(x,y);
                    });
                    if(count>65) throw new InvalidOperationException("Probe budget.");
                }
                Check(dense.Refine()==null && dense.Wider()==null && dense.Reached==(hazard=="none"));
                if(dense.Reached)
                {
                    Check(side*dense.Across(11*dense.Step)>=-4.45f &&
                        side*dense.Across(12*dense.Step)<=-5.01f);
                    for(int row=1;row<=dense.Row;row++)
                    {
                        float x=row*dense.Step,y=dense.Across(x);
                        Check(Chicane(x,y).Up>=.805f && Chicane(x,y-1.15f).Up>=.805f &&
                            Chicane(x,y+1.15f).Up>=.805f);
                    }
                }
                RoundTrip(dense);
            }
        }
        // The signed survey found 47.55 degrees at 112.5 m on the direct
        // 422.77 m chord. Only the added side lanes are synthetic here.
        foreach(int side in new[]{1,-1})
        {
            var road=new TrailRoad(422.77283f,162.07637f,.194f*side,record:true);
            for(int i=0;i<160 && !road.Finished;i++) road.Sample((along,cross)=>
            {
                bool cliff=along>106 && along<120 && cross*side<5;
                return new TrailRoad.Tile(162.07637f-along*.132f,cliff ? .675f : .99f);
            });
            Check(road.Reached && road.Finished && road.Row==road.Rows && road.Steep>0);
            RoundTrip(road);
            Check(road.Across(0)==0 && road.Across(430)==0);
            Check(road.Across(112.5f)*side>=6.69f);
            // The old corner began its turn at 94 m and cut inside the
            // measured strip at the last row. Retain the extra row at both
            // ends when there is clear ground for an earlier approach.
            Check(road.Across(105)*side>=8.4f && road.Across(122)*side>=8.4f);
            for(int i=2;i<road.Lane.Length;i++)
                Check(Math.Abs(road.Lane[i]-road.Lane[i-1])<=2 &&
                    Math.Abs(road.Lane[i]-2*road.Lane[i-1]+road.Lane[i-2])<=1);

            var bend=new TrailRoad(66,2,0,side);
            while(!bend.Finished) bend.Sample((a,b)=>new(2,1));
            Check(bend.Reached && bend.Lane[^1]==0 && bend.Lane[^2]==-side);
            var edge=new TrailRoad(66,2,0,side);
            while(!edge.Finished)
                edge.Sample((a,b)=>Math.Abs(b)<=TrailRoad.Spacing ? new(2,1) : default);
            Check(edge.Reached && edge.Lane[^1]==0 && edge.Lane[^2]==0);
        }
        // Same number of gates as the measured course. Vary the relative
        // ordering of initial activation and the first actual checkpoint.
        var triggers=new TrailLegs(11,5,0);
        triggers.Witness("start",5,48);
        triggers.Observe("Start",3,11,1,0,5,5);
        triggers.Witness("reached",5,48);
        Check(!triggers.Trigger("activate",100,1,5,48) && !triggers.Trigger("reached",100,1,5,48));
        Check(triggers.Next(1000,2,.9f)==TrailLegs.Command.Advance);
        triggers.Observe("Waypoint",3,11,2,1020,46,2);
        Check(!triggers.Trigger("reached",300,2,5.34f,44));
        Check(!triggers.Trigger("activate",300,2,5.34f,44));
        Check(!triggers.Trigger("reached",301,2,5.34f,44));
        Check(!triggers.Trigger("reached",300,3,5.34f,44));
        Check(!triggers.Trigger("reached",300,2,8.1f,44) && !triggers.Trigger("reached",300,2,2,7));
        Check(!triggers.Trigger("reached",300,2,float.NaN,44) && triggers.FirstMarker==null);
        for(int leg=1;leg<=9;leg++)
        {
            int tick=900*leg;
            Check(!triggers.Trigger("activate",tick,leg+1,5.34f,44));
            Check(triggers.Trigger("reached",tick,leg+1,5.34f,44));
            Check(!triggers.Trigger("reached",tick,leg+1,5.34f,44) && triggers.FirstMarker==5.34f);
            Check(triggers.Confirmed==leg-1 && triggers.Next(17000*leg,4,2)==TrailLegs.Command.Drive);
            triggers.Observe("Waypoint",3,11,leg+2,17000*leg,4,44);
            Check(triggers.Next(17000*leg+900,1,.7f)==TrailLegs.Command.Advance && triggers.Confirmed==leg);
        }
        Check(!triggers.Trigger("activate",9900,11,5.34f,44) && !triggers.Trigger("reached",9900,11,5.34f,44));
        Check(!triggers.Finished && triggers.Next(182000,1,.3f)==TrailLegs.Command.Hold);
        foreach(int initial in new[]{0,1,2})
        {
            var checkOnly=new TrailLegs(11,5,0,true);
            checkOnly.Witness("reached",13,54);
            checkOnly.Witness("start",11,52);
            checkOnly.Witness("checkpoint",2,44);
            Check(!checkOnly.Reached && !checkOnly.Started && checkOnly.FirstMarker==null);
            checkOnly.Witness("start",6,48);
            checkOnly.Observe("Start",3,11,initial,0,6,6);
            checkOnly.Witness("reached",6,48);
            Check(checkOnly.Reached && checkOnly.Started);
            Check(checkOnly.Next(1000,1,.7f)==TrailLegs.Command.Advance && checkOnly.Leg==1);
            if(initial<2) checkOnly.Observe("Waypoint",3,11,2,1100,47,1);
            checkOnly.Witness("checkpoint",1,47);
            Check(checkOnly.Next(1200,47,1)==TrailLegs.Command.Drive && checkOnly.FirstMarker==null &&
                checkOnly.Confirmed==0 && checkOnly.FirstIndex==0);
            checkOnly.Witness("checkpoint",40,9);
            checkOnly.Witness("checkpoint",6,7);
            checkOnly.Witness("activate",42,7);
            Check(checkOnly.FirstMarker==null);
            checkOnly.Witness("checkpoint",44,6);
            checkOnly.Observe("Waypoint",3,11,3,8300,6,44);
            Check(checkOnly.FirstMarker==6 && checkOnly.FirstIndex==3 && checkOnly.Confirmed==1 &&
                checkOnly.Next(8400,5,1)==TrailLegs.Command.Stop && !checkOnly.Finished && checkOnly.Issue=="");
            var route=new TrailLegs(11,5,0);
            route.Observe("Start",10,11,initial,0,5,5);
            Check(route.Next(2000,3,1)==TrailLegs.Command.Drive);
            Check(route.Next(3000,1,2)==TrailLegs.Command.Hold);
            Check(route.Next(3100,1,.5f)==TrailLegs.Command.Advance && route.Leg==1);
            if(initial<2) route.Observe("Waypoint",10,11,2,1000,42,3);
            Check(route.Confirmed==0 && route.Next(3500,40,3)==TrailLegs.Command.Drive);
            for(int i=1;i<=9;i++)
            {
                route.Observe("Waypoint",10,11,i+2,16000*i,4,46);
                Check(route.Next(20000*i,4,2)==TrailLegs.Command.Drive);
                Check(route.Next(20000*i+900,1,.9f)==TrailLegs.Command.Advance &&
                    route.Confirmed==i && route.Leg==i+1);
            }
            Check(route.Next(201000,1,1)==TrailLegs.Command.Hold && !route.Finished);
            route.Observe("Finish",10,11,11,180000,2,40);
            Check(route.Next(201100,1,.3f)==TrailLegs.Command.Stop && route.Finished && route.Issue=="");
            route.Observe(new[]{"Abandon","Finish","Start"}[initial],10,11,11,180001,2,40);
            Check(route.Next(201200,1,.3f)==TrailLegs.Command.Stop && route.Issue=="AfterFinish");
        }
        foreach(string fault in new[]{"object","attempt","identity","distant","skip","duplicate","abort",
            "regression","stuck","overrun","late","finish","other start","expired"})
        {
            var route=new TrailLegs(3,5,0);
            route.Observe("Start",5,3,1,0,5,5);
            Check(route.Next(50,1,1)==TrailLegs.Command.Advance);
            switch(fault)
            {
                case "object": route.Observe("Waypoint",5,4,3,900,1,40); break;
                case "attempt": route.Observe("Waypoint",2,3,3,900,1,40); break;
                case "identity": route.Observe("Waypoint",0,3,3,900,1,40); break;
                case "distant": route.Observe("Waypoint",5,3,3,900,11,40); break;
                case "skip": route.Observe("Waypoint",5,3,4,900,1,40); break;
                case "duplicate": route.Observe("Waypoint",5,3,1,900,1,40); break;
                case "abort": route.Observe("Abandon",5,3,1,900,1,40); break;
                case "regression": route.Observe("Waypoint",5,3,0,900,1,40); break;
                case "stuck": route.Next(90051,45,0); break;
                case "overrun": route.Next(100,1,1); route.Next(500,10,4); break;
                case "late": route.Next(100,1,1); route.Next(4601,1,0); break;
                case "finish": route.Observe("Finish",5,3,1,900,1,40); break;
                case "other start": route.Observe("Start",6,3,1,0,1,40); break;
                case "expired": route.Next(49,1,1); break;
            }
            Check(route.Issue!="" && route.Next(600,1,.7f)==TrailLegs.Command.Stop && !route.Finished);
        }
        var absent=new TrailLegs(3,5,0);
        Check(absent.Next(50,1,0)==TrailLegs.Command.Hold && absent.Next(4551,1,0)==TrailLegs.Command.Stop &&
            absent.Issue=="MissingStart");
        var stalled=new TrailLegs(3,5,0);
        stalled.Observe("Start",4,3,1,0,2,2);
        stalled.Next(50,1,.5f);
        stalled.Observe("Waypoint",4,3,3,17000,3,42);
        stalled.Next(18000,1,.5f);
        Check(stalled.Next(26000,1,.5f)==TrailLegs.Command.Hold &&
            stalled.Next(30501,1,0)==TrailLegs.Command.Stop && stalled.Issue=="MissingFinish" && !stalled.Finished);
        foreach(var failure in new[]{new TrailRoad.Tile(1,.5f),new TrailRoad.Tile(1,float.NaN),
            new TrailRoad.Tile(float.NaN,1),new TrailRoad.Tile(5,1),default})
        {
            var road=new TrailRoad(140,1,0);
            while(!road.Finished) road.Sample((along,cross)=>along>=70 ? failure : new(1,1));
            Check(!road.Reached && road.Row==19);
        }
        // A narrow gap visible only on the centre ray must be rejected.
        var slot=new TrailRoad(105,5,0);
        while(!slot.Finished) slot.Sample((a,d)=>a<41 || d==0 ? new(5,1) : default);
        Check(!slot.Reached && slot.Row<13);
        var narrow=new TrailRoad(105,5,0);
        while(!narrow.Finished) narrow.Sample((a,d)=>Math.Abs(d)<=TrailRoad.Spacing ? new(5,1) : default);
        Check(narrow.Reached && narrow.Across(47)==0);
        Check(TrailRoad.Controls(.2f,0,3,5,false)==5);
        Check(TrailRoad.Controls(-.2f,0,3,5,false)==3);
        Check(TrailRoad.Controls(.2f,.5f,3,5,false)==1);
        Check(TrailRoad.Controls(.2f,0,5,5,false)==4);
        Check(TrailRoad.Controls(-.2f,0,8,5,false)==10);
        Check(TrailRoad.Controls(.2f,0,3,5,true)==8);
        Check(TrailRoad.Controls(.2f,0,.4f,5,true)==0);
        foreach(var speed in new[]{-1f,float.NaN,21f})
        {
            bool threw=false;
            try {TrailRoad.Controls(0,0,speed,5,false);} catch(ArgumentOutOfRangeException){threw=true;}
            Check(threw);
        }
        return checks;
    }
}
