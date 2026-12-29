using System;
using System.IO;
using System.Text.Json;

namespace HillCrew.Local;

public static class TrailCrawlTests
{
    public static int Check()
    {
        int count=0;
        void Test(bool ok)
        {
            if(!ok) throw new InvalidOperationException("Low-speed drive check "+count);
            count++;
        }
        var role=new TrailCrawl.Source(3,28,1);
        var good=new TrailCrawl.Reading(3,28,1,true,-24.73f,19,1.76f,.38f,3,true,true,true);
        var live=new TrailCrawl(role);
        Test(!live.Active);
        live.Read(good,1000);
        Test(live.Active && live.Failure=="" && !live.Braking(1005,3));
        live.End();
        Test(!live.Active);
        void Reject(TrailCrawl.Reading value,string reason)
        {
            var trip=new TrailCrawl(role);
            trip.Read(good,1000);
            trip.Read(value,1016);
            Test(trip.Failure=="Crawl"+reason);
            Test(trip.Braking(1016,2)==(reason!="Source"));
            Test(!trip.Braking(1016,-2) && !trip.Braking(1050,1.1f) && !trip.Braking(2316,1.9f));
            trip.Read(good with {Authority=false},1100);
            Test(!trip.Braking(1110,2) && trip.Failure=="Crawl"+reason);
        }
        Reject(good with {Driver=2},"Source");
        Reject(good with {Truck=29},"Source");
        Reject(good with {Generation=2},"Source");
        Reject(good with {Authority=false},"Source");
        Reject(good with {Clear=false},"Blocked");
        Reject(good with {Loaded=2},"Load");
        Reject(good with {Pitch=25.01f},"Pitch");
        Reject(good with {Roll=-25.01f},"Roll");
        Reject(good with {Speed=3.51f},"Speed");
        Reject(good with {Offset=1.21f},"Drift");
        Reject(good with {Roll=float.NaN},"Invalid");
        Reject(good with {Pitch=float.PositiveInfinity},"Invalid");
        Reject(good with {Offset=-1},"Invalid");
        Reject(good with {Speed=-1},"Invalid");
        Reject(good with {Progress=float.NaN},"Invalid");
        Reject(good with {Progress=201},"Invalid");
        var trip=new TrailCrawl(role);
        Test(trip.BonusMs==0);
        trip.Read(good with {Progress=25.75f},10);
        Test(trip.BonusMs==10000);
        trip.Read(good with {Progress=8},20);
        trip.Read(good with {Progress=25.75f},30);
        trip.Read(good with {Speed=0,Progress=27},40);
        Test(trip.BonusMs==10000);
        trip.End();
        trip.Read(good with {Progress=2.5f},50);
        Test(trip.BonusMs==11200);
        for(int i=1;i<=6;i++) {trip.Read(good with {Progress=130},50+i);trip.End();}
        Test(trip.BonusMs==240000);
        Test(TrailCrawl.Control(0,0,1.5f,1.5f)==1);
        Test(TrailCrawl.Control(0,0,1.8f,1.8f)==0);
        Test(TrailCrawl.Control(.22f,0,2.3f,2.3f)==12);
        Test(TrailCrawl.Control(-.6f,0,1.7f,1.69f)==10);
        Test(TrailCrawl.Control(.22f,0,3.45f,-2)==4);
        // The same bend in either direction. The rear contact slides
        // toward the low shoulder as the old pilot keeps steering into it.
        // Keep the sight correction inside the nose probe and keep brakes.
        foreach(int sign in new[]{1,-1})
        {
            float slip=TrailCrawl.Drift(-sign*.24f,sign*.38f,1.06f);
            Test(sign*slip>.13f && MathF.Abs(MathF.Tan(slip)*TrailCrawl.Look-TrailCrawl.Radius*sign)<.0001f);
            Test(TrailCrawl.Drift(sign*.24f,sign*.38f,1.06f)==0);
            Test(TrailCrawl.Drift(0,sign*.38f,1.06f)==0);
            Test(TrailCrawl.Drift(-sign*.24f,0,1.06f)==0);
            Test(TrailCrawl.Drift(-sign*.24f,sign*.38f,0)==0);
            Test(TrailCrawl.Drift(-sign*.24f,sign*.38f,-.2f)==0);
            Test(TrailCrawl.Drift(-sign*.24f,float.NaN,1.06f)==0);
            Test(TrailCrawl.Drift(-sign*.02f,sign*.38f,1.06f)==sign*.02f);
            Test(sign*TrailCrawl.Drift(-sign*.24f,sign*.05f,2.6f) is >0 and <.02f);
            // A small roll is no reason to change an existing brake.
            Test(TrailCrawl.Control(sign*.1f,0,1.06f,1)==(sign>0 ? 5 : 3));
            Test(TrailCrawl.Control(sign*.1f,0,1.06f,1,slip)==1);
            Test(TrailCrawl.Control(sign*.1f,0,2.57f,2.55f,slip)==8);
            Test((TrailCrawl.Control(sign*.6f,0,1.7f,1.68f,slip)&8)!=0);
            Test((TrailCrawl.Control(sign*.45f,0,1.7f,1.68f,-slip)&8)!=0);
        }
        // A short rise under the advance probe while the bumper itself
        // remains clear. Values relative to the ground at the near end.
        float[] ramp={0,.03f,.06f,.09f,.12f,.15f,.18f,.21f,.25f};
        bool Valid(float near=.67f,float far=.56f,float hit=.25f,float up=.95f,float span=.94f)=>
            TrailCrawl.Profile(span,near,far,hit,up,ramp);
        Test(Valid() && Valid(.51f,.37f));
        Test(!Valid(near:.40f) && !Valid(far:.2f) && !Valid(far:2f));
        Test(!Valid(up:.80f) && !Valid(up:float.NaN));
        Test(!Valid(hit:.4f) && !Valid(hit:float.NaN)); // shared collider above turf
        Test(!Valid(span:.34f) && !Valid(span:2) && !Valid(span:.54f));
        Test(!TrailCrawl.Profile(.94f,.67f,.56f,.25f,.95f,ramp.AsSpan(0,8)));
        foreach(float obstacle in new[] { .25f,-.1f,float.NaN })
        {
            ramp[4]=obstacle;
            Test(!Valid());
        }
        ramp[4]=.12f;
        Array.Reverse(ramp);
        Test(!Valid(hit:0));
        var scan=new TrailForecast(new[]{new TrailForecast.Segment(12,-52.2f)},1.15f);
        scan.Sample((i,u,s)=>new(TrailForecast.Surface.Missing,0));
        Test(!scan.Complete);
        while(!scan.Complete)
            scan.Sample((i,u,s)=>new(TrailForecast.Surface.Clear,u*16f+s*.5f));
        using var report=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(scan.Summary()));
        var row=report.RootElement.GetProperty("legs")[0];
        Test(row.GetProperty("missing").GetInt32()==6 && row.GetProperty("dry").GetInt32()==6);
        Test(row.GetProperty("bank").GetInt32()==6 && row.GetProperty("grade").GetInt32()==5);
        var longCourse=new TrailForecast.Segment[47];
        Array.Fill(longCourse,new(150,0));
        var budget=new TrailForecast(longCourse,1.15f);
        int pulses=0,queries=0;
        while(!budget.Complete && ++pulses<=400)
        {
            int start=queries;
            budget.Sample((i,u,s)=>{queries++;return new(TrailForecast.Surface.Water,0);});
            if(queries-start>6) throw new InvalidOperationException("Preview exceeded its update cap.");
        }
        Test(budget.Complete && queries<=2400 && queries>=2300);
        budget.Sample((i,u,s)=>throw new InvalidOperationException("Repeated passive survey."));
        CheckStrips(Test);
        CheckSurfaces(Test);
        return count;
    }

    private static void CheckSurfaces(Action<bool> test)
    {
        var log=new TrailSurfaces();
        var hit=new TrailSurfaces.Contact(3,"Gravel",new(0,1,0),.94f,2200,4.3f);
        var drop=new TrailSurfaces.Drop(3,"Gravel","Terrain",hit.Site,new(0,1,.25f),
            new(0,0,5),hit.Rim,.3f,.05f,8);
        test(!log.Mark(default,hit) && log.Begin(1000) && !log.Begin(1249));
        test(!log.Mark(default,hit with {Load=0}) && !log.Mark(default,hit with {Rim=.64f}));
        test(!log.Mark(default,hit with {Site=new(0,0,9)}) && !log.Mark(default,hit with {Up=float.NaN}));
        test(log.Mark(default,hit) && !log.Mark(default,hit));
        log.Sent(3);
        test(!log.Observe(drop)); // retained before the trail, not an event
        test(log.Begin(1250) && !log.Mark(default,hit with {Site=new(5.9f,1,0)}));
        test(log.Mark(default,hit with {Site=new(1,1,0),Label="DeepSnow"}));
        test(log.Mark(default,hit with {Slot=0,Label="untrusted-scene-label"}));
        log.Sent(4);
        test(!log.Observe(drop) && !log.Observe(drop with {Age=.26f}));
        test(!log.Observe(drop with {Source="untrusted-emitter"}));
        test(!log.Observe(drop with {Origin=new(0,1,2)}));
        test(log.Observe(drop with {Seed=9}) && !log.Observe(drop with {Seed=9}));
        string run=Guid.NewGuid().ToString("N"),dir=Path.Combine(Path.GetTempPath(),run);
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"Guest.surfaces.json");
        try
        {
            void Write(string key,string text)=>File.WriteAllText(Path.Combine(dir,key),text);
            Write("mode.txt","Controls");Write("live","");Write("watch","");
            Write("trailcrawl","Host");Write("trailfinish","Guest");Write("traildrive","Guest");
            log.Save(dir,run,"Guest",7,9,1,true);
            Write("trailcrawl","Guest");
            log.Save(dir,run,"Guest",7,9,1,false);
            test(!File.Exists(file));
            Write("stop","");
            log.Save(dir,run,"Guest",7,9,1,true);
            test(!File.Exists(file));
            File.Delete(Path.Combine(dir,"stop"));
            log.Save(dir,run,"Guest",7,9,1,true);
            string json=File.ReadAllText(file);
            using var receipt=JsonDocument.Parse(json);
            var data=receipt.RootElement;
            test(data.GetProperty("contacts").GetArrayLength()==3 && data.GetProperty("drops").GetArrayLength()==1);
            test(json.Contains("DeepSnow") && json.Contains("Unknown") && !json.Contains("untrusted"));
            bool blocked=false;
            try {log.Save(dir,run,"Guest",7,9,1,true);} catch(IOException) {blocked=true;}
            test(blocked && File.ReadAllText(file)==json);
        }
        finally
        {
            foreach(string name in new[]{"mode.txt","live","watch","stop","trailcrawl","trailfinish","traildrive","Guest.surfaces.json"})
                File.Delete(Path.Combine(dir,name));
            Directory.Delete(dir);
        }
        var full=new TrailSurfaces();
        var kinds=new[]{"Mud","Dirt","Snow","Sand","ShallowWater"};
        for(int n=0;n<TrailSurfaces.MaxContacts+1;n++)
        {
            var p=new TrailSurfaces.Point(7*n,0,0);
            full.Begin(1000+250*n);
            full.Sent(n);
            string kind=n>=100 && n<140 ? kinds[(n-100)/8] : "Gravel";
            bool saved=n is >0 and <=88 or >=100 and <140;
            if(full.Mark(p,hit with {Site=p})!=(n<TrailSurfaces.MaxContacts) ||
                full.Observe(drop with {Seed=(uint)n,Kind=kind})!=saved)
                throw new InvalidOperationException("Unexpected survey size.");
        }
        test(full.Full && !full.Begin(900000));
        var entire=new TrailSurfaces();
        for(int n=0;n<=1200;n++)
        {
            var p=new TrailSurfaces.Point(n,0,0);
            entire.Begin(1000+250*n);
            for(int i=0;i<4;i++)
            {
                if(!entire.Mark(p,hit with {Slot=i,Site=p,Label=n==1200 ? "Mud" : "Grass"}) && n==1200)
                    throw new InvalidOperationException("Missing last-leg wheel material.");
            }
        }
        test(!entire.Full);
        var idle=new TrailSurfaces();
        for(int n=0;n<TrailSurfaces.MaxPolls;n++) idle.Begin(1000+250*n);
        test(idle.Full && !idle.Begin(900000));
    }

    private static void CheckStrips(Action<bool> check)
    {
        var scan=new TrailStripSurvey(84,2);
        int reads=0;
        TrailStripSurvey.Surface Read(float u,float side)
        {
            int i=reads++%325;
            if(u!=i/65*.25f || side!=(i%65-32)*TrailRoad.Spacing)
                throw new InvalidOperationException("Off-strip reading.");
            return i switch
            {
                0 => new(TrailForecast.Surface.Water,-5,1),
                1 => new(TrailForecast.Surface.Blocked,5,1),
                2 => new(TrailForecast.Surface.Clear,float.NaN,1),
                3 => new(TrailForecast.Surface.Clear,3,.804f),
                4 => new(TrailForecast.Surface.Steep,2,.7f),
                _ => new(TrailForecast.Surface.Clear,u,1)
            };
        }
        check(scan.Sample(1,.051f,200,1,12,Read)==null);
        check(scan.Sample(2,.03f,110,1,12,Read)==null);
        check(scan.Sample(3,.03f,200,.49f,12,Read)==null && reads==0);
        int frame=4;
        for(int leg=2;leg>0;leg--)
        {
            check(scan.Leg==leg);
            for(int i=0;i<54;i++)
            {
                if(scan.Sample(frame,.02f,200,1,12,Read)!=null ||
                    scan.Sample(frame++,.02f,200,1,12,Read)!=null)
                    throw new InvalidOperationException("Partial strip emitted.");
            }
            check(reads==325*(3-leg)-1);
            var data=scan.Sample(frame++,.02f,200,1,12,Read);
            check(data.Length==24+9*325 && reads==325*(3-leg));
            using var file=new System.IO.BinaryReader(new System.IO.MemoryStream(data));
            check(file.ReadInt32()==0x31584348 && file.ReadUInt32()==84 && file.ReadInt32()==leg &&
                file.ReadSingle()==12 && file.ReadSingle()==1.7f && file.ReadInt32()==5);
            foreach(byte k in new byte[]{4,5,1,1})
                check(file.ReadByte()==k && file.ReadSingle()==0 && file.ReadSingle()==0);
            check(file.ReadByte()==3 && file.ReadSingle()==2 && file.ReadSingle()==.7f);
            file.BaseStream.Position=file.BaseStream.Length-9;
            check(file.ReadByte()==0 && file.ReadSingle()==1 && file.ReadSingle()==1);
        }
        check(scan.Leg==0 && scan.Sample(frame,.02f,200,1,12,Read)==null && reads==650);
        var longCourse=new TrailStripSurvey(85,47);
        reads=0;
        for(int i=0;i<3000;i++)
        {
            int before=reads;
            longCourse.Sample(i,.02f,350,1,150,(u,x)=>{reads++;return new(TrailForecast.Surface.Missing,0,0);});
            if(reads-before>6) throw new InvalidOperationException("Side survey exceeded its frame budget.");
        }
        check(longCourse.Leg==0 && reads==5*44*65);
    }
}
