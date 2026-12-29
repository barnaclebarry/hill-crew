using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HillCrew.Local;

// Private route reconnaissance. A loaded stock tyre says where to look.
// A changed emitter entry says what left that tyre, never who received it.
internal sealed class TrailSurfaces
{
    internal const int MaxContacts=1024,MaxDrops=128,MaxPolls=1800;
    // 423 m approach plus 764 m of gates on the signed course. At 6 m
    // spacing four wheels leave ~230 slots for material changes and bends.
    private const float Spacing=6f;
    private const int Reserve=8;
    internal readonly record struct Point(float X,float Y,float Z)
    {
        internal float Square => X*X+Y*Y+Z*Z;
        internal bool Near(Point p,float metres) =>
            new Point(X-p.X,Y-p.Y,Z-p.Z).Square<=metres*metres;
    }
    internal readonly record struct Contact(int Slot,string Label,Point Site,float Up,float Load,float Rim);
    internal readonly record struct Drop(int Slot,string Kind,string Source,Point Site,Point Origin,
        Point Velocity,float Rim,float Strength,float Age,uint Seed);

    private readonly List<object> contacts=new(),drops=new();
    private readonly Contact?[] previous=new Contact?[8];
    private readonly Drop?[] last=new Drop?[8];
    private readonly int[] retained=new int[6];
    private int reservedSkips;
    private long start,stamp;
    private int polls,seen=-1;
    private bool changed;
    internal bool Full => polls>=MaxPolls || contacts.Count==MaxContacts && drops.Count==MaxDrops;
    internal bool Begin(long now)
    {
        if(Full || now<=0 || now-stamp<250 && polls>0) return false;
        if(polls++==0) start=now;
        stamp=now;
        changed=false;
        return true;
    }
    internal bool Mark(Point truck,Contact hit)
    {
        if(polls==0 || contacts.Count>=MaxContacts || hit.Slot is <0 or >=8 ||
            !hit.Site.Near(truck,8) || !(hit.Up is >0 and <=1.01f) ||
            !(hit.Load>0 && float.IsFinite(hit.Load) && hit.Rim>=.65f && float.IsFinite(hit.Rim))) return false;
        hit=hit with {Label=hit.Label switch
        {
            "Grass" or "Gravel" or "Dirt" or "Water" or "Rock" or "LooseRock" or
            "WoodPlank" or "WoodTrunk" or "Mud" or "DeepMud" or "Snow" or "ShallowSnow" or
            "DeepSnow" or "Sand" or "DeepSand" or "QuickSand" => hit.Label,
            _ => "Unknown"
        }};
        if(previous[hit.Slot] is Contact p && hit.Site.Near(p.Site,hit.Label==p.Label ? Spacing : .1f))
            return false;
        contacts.Add(new {ms=stamp-start,hit});
        previous[hit.Slot]=hit;
        return true;
    }
    // LastEmissions is retained per wheel. Prime the buffer before reporting
    // any entries. A skipped poll can lose an event, never invent another.
    internal void Sent(int count)
    {
        changed=seen>=0 && count>seen;
        seen=count;
    }
    internal bool Observe(Drop d)
    {
        int kind=d.Kind switch
        {
            "Gravel"=>0, "Mud"=>1, "Dirt"=>2, "Snow"=>3, "Sand"=>4, "ShallowWater"=>5, _=>-1
        };
        if(polls==0 || drops.Count>=MaxDrops || d.Slot is <0 or >=8 || kind<0 ||
            d.Source is not ("Terrain" or "Material" or "Composed" or "Water") ||
            !(d.Rim>=.65f && float.IsFinite(d.Rim) && d.Age is >=0 and <=.25f &&
              d.Strength is >0 and <=1 && d.Velocity.Square is >0 and <=5625)) return false;
        var birth=new Point(d.Origin.X-d.Age*d.Velocity.X,d.Origin.Y-d.Age*d.Velocity.Y,
            d.Origin.Z-d.Age*d.Velocity.Z);
        if(!d.Site.Near(birth,.65f) || last[d.Slot]==d) return false;
        last[d.Slot]=d;
        if(!changed) return false;
        // Common gravel can fill the buffer before the first gate. Keep
        // eight places per other material, even when another one is noisy.
        int held=0;
        for(int i=1;i<retained.Length;i++)
            if(i!=kind) held+=Math.Max(0,Reserve-retained[i]);
        if(drops.Count+held>=MaxDrops) {reservedSkips++;return false;}
        ++retained[kind];
        drops.Add(new {ms=stamp-start,drop=d});
        return true;
    }
    internal void Save(string dir,string run,string driver,uint trail,uint vehicle,uint generation,bool released)
    {
        if(!released || polls==0 || driver is not ("Host" or "Guest") ||
            !Guid.TryParseExact(run,"N",out _) || Path.GetFileName(dir)!=run ||
            trail==0 || vehicle==0 || generation==0 || File.Exists(Path.Combine(dir,"stop")) ||
            !File.Exists(Path.Combine(dir,"live")) || File.ReadAllText(Path.Combine(dir,"trailcrawl"))!=driver ||
            File.ReadAllText(Path.Combine(dir,"trailfinish"))!=driver ||
            File.ReadAllText(Path.Combine(dir,"traildrive")).Trim()!=driver ||
            File.ReadAllText(Path.Combine(dir,"mode.txt")).Trim()!="Controls" ||
            (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(dir,"watch"))).TotalSeconds is <-1 or >3) return;
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(new
            {run,driver,trail,vehicle,generation,polls,contacts,drops,spacing=Spacing,reservedSkips,
                contactLimit=contacts.Count==MaxContacts,
                dropLimit=drops.Count==MaxDrops,pollLimit=polls==MaxPolls});
        if(data.Length>384*1024) return;
        using var file=new FileStream(Path.Combine(dir,$"{driver}.surfaces.json"),
            FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(data);
    }
}
