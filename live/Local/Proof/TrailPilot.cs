using System;
using System.Collections.Generic;
using System.IO;
using HillCrew.Challenges;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;

namespace HillCrew.Local;

// Private paired Controls only. The launcher may authorize a single course
// and revoke it. It cannot supply keys, arbitrary destinations or outcomes.
internal static class TrailPilot
{
    private static TrailCourse course;
    private static UnityKey[] keys;
    private static object keyboard;
    private static string permit,driver,reason="";
    private static int held,edges;
    private static bool stopping,released,full,crawl,skipStrips;
    private static long start;
    private static Truck truck,riderHome;
    internal static object Sample()=>course==null && !stopping ? null :
        new { held,edges,released,reason,course=course?.Sample() };
    internal static object Witness(Il2Cpp.ChallengeTrail trail,string action,int tick)=>
        stopping ? null : course?.Witness(trail,action,tick);
    internal static void Heard(TrailSignal signal)
    {
        if (signal.Truck==truck && !stopping) course?.Heard(signal);
    }

    private static bool Fresh(string file,DateTime now,int seconds)=>
        File.Exists(file) && (now-File.GetLastWriteTimeUtc(file)).TotalSeconds is double age &&
        age>=-1 && age<=seconds;

    internal static void Tick(string path,bool allowed)
    {
        if (released) return;
        if (stopping) {Stop();return;}
        if (course==null && !File.Exists(path)) return;
        try
        {
            string dir=Path.GetDirectoryName(path);
            var now=DateTime.UtcNow;
            long time=Environment.TickCount64;
            string run=Path.GetFileName(dir);
            driver??=Environment.GetEnvironmentVariable("HILL_FIELD_ROLE");
            var session=Live.Get(Melon<CrewMod>.Instance,"session") as GameSession;
            if (!allowed || !FieldSaves.Selected || !Guid.TryParseExact(run,"N",out _) ||
                run!=Environment.GetEnvironmentVariable("HILL_FIELD_RUN") ||
                driver is not ("Host" or "Guest") || Path.GetFileName(path)!=driver+".traildrive" ||
                !Fresh(path,now,1) || !Fresh(Path.Combine(dir,"watch"),now,3) ||
                !File.Exists(Path.Combine(dir,"live")) || File.Exists(Path.Combine(dir,"stop")) ||
                !File.Exists(Path.Combine(dir,"trail")) || !File.Exists(Path.Combine(dir,"traildrive")) ||
                session?.Host?.Complete!=true || session.Paused || session.Solo ||
                Live.Get(session,"self") is not CrewState own || own.Player!=session.Host.Bus.Current.Me ||
                own.Mode!=Mode.Driving || own.Seat!=0 || own.Current!=own.Home ||
                session.Host.Bus.FindTruck(own.Current) is not VehicleBase car || car==null ||
                car.cachedRigidbody==null || car.CachedFusionPlayer?.Object==null ||
                !car.CachedFusionPlayer.Object.IsValid || !car.CachedFusionPlayer.Object.HasInputAuthority ||
                car.CachedFusionPlayer.Object.Id.Raw!=own.Home.NetworkId ||
                session.Host.Bus.GetService(typeof(ChallengeModule)) is not ChallengeModule module ||
                !module.Watching || Live.Get(module,"actors") is not Dictionary<int,CrewState> states ||
                states.Count!=2 || !states.TryGetValue(own.Player,out var local) || local.Mode!=Mode.Driving ||
                local.Current!=own.Current || local.Home!=own.Home)
            {Fail("Guard");return;}
            var maps=GameInput.GetActiveMaps();
            if(!GameInput.IsReady || maps==null || maps.Length==0 || maps[0]!=GameInput.Map.Driving ||
                !GameInput.IsMapActive(GameInput.Map.Driving) ||
                GameInput.IsMapActive(GameInput.Map.UIWithCameraZoomAndOrbit) ||
                StateMapScreen.IsOpen || session.MapOpen || session.Picker.Open)
            {Fail("DriverInput");return;}
            CrewState passenger=default;
            foreach(var s in states.Values) if (s.Player!=own.Player) passenger=s;
            if (passenger.Mode!=Mode.Riding || passenger.Seat!=1 || passenger.Current!=own.Home ||
                passenger.Player<=0 || passenger.Home.Generation==0 || passenger.Home==own.Home)
            {Fail("Passenger");return;}
            string finish=Path.Combine(dir,"trailfinish");
            string slow=Path.Combine(dir,"trailcrawl");
            bool selected=File.Exists(finish);
            bool optional=File.Exists(slow);
            if(selected && File.ReadAllText(finish)!=driver) {Fail("FinishMarker");return;}
            if(optional && (!selected || File.ReadAllText(slow)!=driver)) {Fail("CrawlMarker");return;}
            if (course==null)
            {
                if (new FileInfo(path).Length is <32 or >160 ||
                    File.ReadAllText(Path.Combine(dir,"mode.txt")).Trim()!="Controls" ||
                    File.ReadAllText(Path.Combine(dir,"traildrive")).Trim()!=driver)
                {Fail("Marker");return;}
                permit=File.ReadAllText(path);
                full=selected;
                crawl=optional;
                riderHome=passenger.Home;
                if (!uint.TryParse(permit.Split('|')[^1],out uint id) || id==0)
                {Fail("ID");return;}
                keyboard=UnityKey.Keyboard;
                keys=new[]{new UnityKey(keyboard,"wKey"),new UnityKey(keyboard,"aKey"),
                    new UnityKey(keyboard,"dKey"),new UnityKey(keyboard,"sKey")};
                truck=own.Home;
                start=time;
                course=new(session.Host.Module<WalkerModule>(),car.cachedRigidbody,id,full,(survey,road)=>
                {
                    string extra=road.Refined ? "-fine" : road.Fitted ? "-fit" : "";
                    string output=Path.Combine(dir,$"{driver}.road-{survey}-{road.Width}{extra}.bin");
                    using var writer=new BinaryWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None));
                    road.Write(writer);
                },(survey,atlas,surfaces)=>
                {
                    if(surfaces.Length!=atlas.Probes) throw new InvalidDataException();
                    string name=survey==1 ? "approach" : atlas.Crawl ? $"crawl-{survey}" :
                        atlas.Contour ? $"contour-{survey}" : $"bend-{survey}";
                    string output=Path.Combine(dir,$"{driver}.{name}.bin");
                    using var writer=new BinaryWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None));
                    atlas.Write(writer);
                    using var mask=new FileStream(Path.ChangeExtension(output,"mask"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    mask.Write(surfaces,0,surfaces.Length);
                },crawl ? new TrailCrawl(new(own.Player,truck.NetworkId,truck.Generation)) : null);
            }
            string scope=crawl ? "finish|crawl|" : full ? "finish|" : "";
            if (time-start>(full ? 480000+course.BonusMs : 200000) || own.Home!=truck || !Live.Same(keyboard,UnityKey.Keyboard) ||
                selected!=full || crawl!=optional || full && (riderHome!=passenger.Home || File.ReadAllText(path)!=permit) ||
                permit!=$"{run}|{driver}|{own.Player}|{passenger.Player}|{truck.NetworkId}|{truck.Generation}|{scope}{course.Id}")
            {Fail("Identity");return;}
            int mask=course.Read(car,own);
            if (course.Issue.Length>0) {Fail(course.Issue);return;}
            if (course.Done) {Stop();return;}
            if(crawl && course.Preview() is object preview)
            {
                // Best-effort, private survey only. An incomplete forecast
                // cannot influence the next control or the proof result.
                try
                {
                    using var stream=new FileStream(Path.Combine(dir,$"{driver}.forecast.json"),
                        FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    System.Text.Json.JsonSerializer.Serialize(stream,new {run,driver,trail=course.Id,preview});
                }
                catch(Exception) {}
            }
            for(int i=0;i<keys.Length;i++)
                if (((held&(1<<i))==0 ? !keys[i].Up : !keys[i].Down)) {Fail("Input");return;}
            // Unity copies the entire keyboard with each event. Queue only
            // one edge per frame, always release before changing direction.
            for(int i=0;i<keys.Length;i++)
                if ((held&~mask&(1<<i))!=0) {keys[i].Release();held^=1<<i;edges++;return;}
            for(int i=0;i<keys.Length;i++)
                if ((mask&~held&(1<<i))!=0) {keys[i].Press();held^=1<<i;edges++;return;}
            // Only after satisfying every input edge. Missing terrain,
            // storage or a failed optional observation never affects play.
            if(crawl && !skipStrips)
            {
                try
                {
                    if(course.SurveySides(out int leg) is byte[] rows)
                    {
                        using var stream=new FileStream(Path.Combine(dir,$"{driver}.strip-{leg}.bin"),
                            FileMode.CreateNew,FileAccess.Write,FileShare.None);
                        stream.Write(rows);
                    }
                }
                catch(Exception) {skipStrips=true;}
            }
        }
        catch(Exception e) {Fail(e.GetBaseException().GetType().Name);}
    }

    private static void Fail(string issue) {reason=issue;Stop();}
    internal static void Stop()
    {
        if (released) return;
        stopping=true;
        if (keys!=null)
        {
            for(int i=0;i<keys.Length;i++)
            {
                if ((held&(1<<i))==0) continue;
                try {keys[i].Release();} catch(Exception) {reason="Release";}
                held^=1<<i;
                return;
            }
            foreach(var key in keys) if (!key.Up) {reason="Held";return;}
        }
        released=true;
    }
}
