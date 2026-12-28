using System;
using System.IO;
using HillCrew.Foot;
using HillCrew.V1;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// Only the two walkers may ask for the existing high-grip key. Their
// different hold durations leave time to measure both individual releases.
internal static class FleetHangTrial
{
    private static string directory,role,kind;
    private static bool loaded;
    internal static bool Enabled => directory!=null;
    private static bool moving,third;
    private static string Second => third ? "Host" : "Third";
    internal static bool Walker => Enabled && (role=="Guest" || role==Second);
    internal static bool Driving => Enabled && moving && role=="Host";
    internal static int Side { get; private set; }
    internal static int HoldMs => role=="Guest" ? 35000 : moving ? 10000 : 4500;
    internal static bool Release => Walker && role=="Guest" && File.Exists(Path.Combine(directory,"Guest.hang-up"));
    // Try the two extremes first. A short roof can end before the previous
    // half-metre front cutoff, leaving a usable lip near its middle.
    internal static bool FromFront => Enabled && kind=="Stack" && role=="Guest";

    internal static void Configure(string run,string name,bool allowed)
    {
        directory=null;
        role=null;
        Side=0;
        loaded=false;
        moving=false;
        third=false;
        FleetCreep.Clear();
        if (!allowed || name is not ("Host" or "Guest" or "Third") ||
            !File.Exists(Path.Combine(run,"fleet-hang"))) return;
        directory=run;
        role=name;
        kind=File.ReadAllText(Path.Combine(directory,"fleet-hang"));
        moving=File.Exists(Path.Combine(directory,"fleet-creep"));
        third=File.Exists(Path.Combine(directory,"fleet-third"));
        if (!Markers()) throw new InvalidOperationException("Invalid three-person grip controls.");
    }

    private static bool Markers()
    {
        string Read(string file) => File.ReadAllText(Path.Combine(directory,file));
        return kind is "Parked" or "Stack" && Read("fleet-hang")==kind && Read("fleet")=="3" &&
            moving==File.Exists(Path.Combine(directory,"fleet-creep")) && (!moving || Read("fleet-creep")=="Host") &&
            third==File.Exists(Path.Combine(directory,"fleet-third")) &&
            (!third || !moving && kind=="Parked" && Read("fleet-third")=="Third") &&
            Read("mode.txt").Trim()=="Controls" && Read("load")=="observe" &&
            !File.Exists(Path.Combine(directory,"grip-hang")) && !File.Exists(Path.Combine(directory,"fleet-drive"));
    }

    private static int ReadSide()
    {
        var file=Path.Combine(directory,role+".hang-side");
        if (!File.Exists(file)) return 0;
        return File.ReadAllText(file) switch {"1"=>1,"-1"=>-1,_=>0};
    }

    internal static bool SelectSide()
    {
        if (!Walker) return false;
        if (Side==0) Side=ReadSide();
        // Suspension deflection can move the second launch point farther
        // than the actual reach allowance. Survey again with one hanging.
        if (role==Second && !loaded && File.Exists(Path.Combine(directory,role+".hang-loaded")))
        {
            GripHangSurvey.Clear();
            loaded=true;
        }
        return Side!=0;
    }

    internal static bool Loaded => loaded;

    private static bool Active(string command) => Enabled && command==Path.Combine(directory,role+".request") &&
        FieldSaves.Selected && ModeName==null && Markers() &&
        File.Exists(Path.Combine(directory,"live")) && !File.Exists(Path.Combine(directory,"stop")) &&
        (DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(directory,"watch"))).TotalSeconds is >=0 and <=6;

    internal static bool Permit(string command) => Walker && Side!=0 && Side==ReadSide() && Active(command);
    internal static bool Driver(string command) => Driving && Active(command) &&
        File.Exists(Path.Combine(directory,"fleet-hang-second.json"));

    // The same identity, surface and two actual palm targets are read from
    // every observer's displayed actor, including the non-owning passenger.
    internal static object Hold(WalkerModule walker,Pose pose)
    {
        if (!pose.Hanging || pose.Grip==default || !walker.TryGetHuman(pose.Player,out var rig) ||
            !walker.ResolveGrip(pose.Grip,out var point,out var normal,out _)) return null;
        var actor=new GripTrial.Actor(walker,rig,pose,false,pose.Position);
        return new { grip=GripTrial.Contact(pose.Grip), point=P(point), normal=P(normal), feet=P(pose.Position),
            palmError=GripTrial.PalmError(actor,point,normal) };
    }
}
