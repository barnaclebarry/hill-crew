using System;
using System.Collections.Generic;
using System.IO;

namespace HillCrew.Local;

// Private review only. Selecting a frame proves neither visibility through
// scenery nor that Unity finished writing the PNG at the end of the frame.
public sealed class TerrainPictures
{
    public readonly record struct Flight(int Frame,int Player,uint Id,uint Step,bool Falling,bool Supported,float Rise);

    public sealed class Frame
    {
        public bool Local, Eye, Framed, Tracking, Supported, Falling, Released, Recovered, Moving, Treading;
        public bool Spray, Driving, Stopped, Sight, Rain;
        public float Rise, Immersion, FloatWeight;
        public float? HipAboveRelease;
        public string Water,Bank;
        public int BootDeposit, CoatWet;

        public bool Match(Flight pose,int frame,int player,uint id,int launches,int ends)
        {
            if (pose.Frame!=frame || pose.Player!=player || pose.Rise is not (>=0 and <=1) ||
                launches is <0 or >1 || ends<0 || ends>launches || (launches==0)!=(id==0)) return false;
            if (launches>ends)
            {
                if (!pose.Falling || pose.Id!=id || pose.Step<3 || pose.Rise!=0) return false;
            }
            else if (pose.Falling || pose.Id!=0 || pose.Step!=0) return false;
            Released=launches==1;
            Recovered=ends==1;
            Rise=pose.Rise;
            Falling=pose.Falling;
            Supported=pose.Supported;
            return true;
        }
    }

    private readonly string request,terrain;
    private readonly bool impact,exposure;
    private readonly HashSet<string> requested=new(StringComparer.Ordinal);
    internal bool Taken => requested.Count!=0;
    private long next, outsideSince;
    private bool swam;
    private int initial=-1;
    public TerrainPictures(string request,string terrain,bool impact,bool exposure)
    {
        this.request=request;
        this.terrain=terrain;
        this.impact=impact;
        this.exposure=exposure;
    }

    private string Choose(Frame f,long now)
    {
        if (f.Eye && !f.Local) return null;
        if (!f.Tracking)
        {
            // Exterior comparison is deliberately outside the timed track.
            if (!exposure || terrain!="Swim" || !f.Local || f.Eye || f.Water!="Dry" || !f.Framed)
            {
                outsideSince=0;
                return null;
            }
            if (outsideSince==0) outsideSince=now;
            return now-outsideSince<225 ? null : swam ? "After" : "Before";
        }
        outsideSince=0;
        if (f.Bank!=null)
        {
            if (terrain!="Roof" || impact || exposure || f.Spray || f.Local || f.Eye || !f.Framed ||
                f.Water!="Dry" || !f.Supported || !f.Stopped || !f.Sight ||
                f.Bank is not ("Center" or "Uphill" or "Downhill")) return null;
            return "Bank"+f.Bank;
        }
        if (f.Rain)
        {
            if (impact || !exposure || terrain!="Roof" || f.Spray || f.Water!="Dry" || f.Eye ||
                !f.Framed || !f.Sight || f.BootDeposit!=0) return null;
            var side=f.Local ? "Local" : "Peer";
            return f.CoatWet is >=1 and <=144 ? side+"Damp" : f.CoatWet>=210 ? side+"Wet" : null;
        }
        if (f.Spray)
        {
            if (impact || !exposure || terrain!="Roof" || f.Water!="Dry" || f.Local || !f.Framed || !f.Sight) return null;
            return !f.Driving ? "BeforeDrive" : f.Stopped ? "AfterDrive" : null;
        }
        if (initial<0) initial=f.BootDeposit;
        if (impact && f.Released)
        {
            if (!f.Framed || !f.Sight || f.Eye) return null;
            if (f.Falling && !f.Recovered)
            {
                // Support can flicker on and off while both boots are
                // still crossing the cab. Wait for the hips to descend
                // halfway to the old deck for Flight, past it for Contact.
                if (f.HipAboveRelease is not float h || !float.IsFinite(h)) return null;
                if (f.Supported) return h<=0 ? "Contact" : null;
                return h<=.50f ? "Flight" : null;
            }
            if (f.Recovered && !f.Falling && f.Rise is >.15f and <.85f) return "Rising";
            if (f.Recovered && !f.Falling && f.Rise==0) return "Recovered";
            return null;
        }
        if (terrain=="Swim")
        {
            if (f.Water=="Swimming" && f.FloatWeight>=.92f)
            {
                swam=true;
                if (f.CoatWet<180 || (!f.Eye && !f.Framed)) return null;
                if (f.Moving && !f.Treading) return "Stroke";
                if (f.Treading) return f.Eye ? "Surface" : "Treading";
            }
            if (f.Water=="Wading" && f.Immersion is >.42f and <1.2f && !swam && (f.Eye || f.Framed))
                return "Wading";
        }
        if (exposure && !f.Eye && f.Framed && f.Water=="Dry")
            return f.BootDeposit>initial && f.BootDeposit>=32 ? "Deposit" : terrain=="Roof" ? "Deck" : null;
        return null;
    }

    public string Observe(Frame f,long now,Action<string> capture)
    {
        try
        {
            if (now<next || f==null || terrain is not ("Roof" or "Swim") ||
                (impact && terrain!="Roof") || (terrain=="Roof" && !impact && !exposure && f.Bank==null)) return null;
            string stage=Choose(f,now);
            if (stage==null || requested.Contains(stage) || requested.Count>=7 ||
                Path.GetFileName(request) is not ("Host.view" or "Guest.view")) return null;
            var run=Path.GetDirectoryName(request);
            string At(string file)=>Path.Combine(run,file);
            bool Mark(string key,string value)=>File.Exists(At(key)) && new FileInfo(At(key)).Length<=24 &&
                File.ReadAllText(At(key))==value;
            var watch=At("watch");
            if (!File.Exists(At("live")) || File.Exists(At("stop")) || File.Exists(Path.ChangeExtension(request,".stop")) ||
                !File.Exists(watch) || (DateTime.UtcNow-File.GetLastWriteTimeUtc(watch)).TotalSeconds is <0 or >60 ||
                !Mark("mode.txt","Controls") || !Mark("terrain",terrain) ||
                (impact && (!Mark("impact","brake") || !Mark("load","observe"))) ||
                (exposure && !Mark("exposure","observe")) ||
                (f.Bank!=null && (Path.GetFileName(request)!="Host.view" || !Mark("bank-load",f.Bank) ||
                    !Mark("load","observe") || File.Exists(At("impact")) || File.Exists(At("exposure")) ||
                    File.Exists(At("bank-stop")) || File.Exists(At("spray")))) ||
                (f.Rain && (!Mark("rain","paired") || !(Mark("weather-case","Rain") || Mark("weather-case","Auto")) ||
                    File.Exists(At("spray")) || File.Exists(At("load")) || File.Exists(At("impact")))) ||
                (f.Spray && (!Mark("spray","Host") || Path.GetFileName(request)!="Host.view")) ||
                f.Tracking!=File.Exists(Path.ChangeExtension(request,".track"))) return null;
            var file=Path.ChangeExtension(request,".terrain."+stage+".png");
            requested.Add(stage);
            next=now+120;
            if (File.Exists(file)) return null;
            capture(file);
            return stage;
        }
        catch (Exception) { return null; }
    }
}
