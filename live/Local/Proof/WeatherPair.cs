using System;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// A native sky read independent of the mod's interpretation. Select exactly
// once, after both parked clients agree. This probe never changes the sky,
// the clock, a vehicle or a profile.
internal static class WeatherPair
{
    private static string request,dir,choice,selected;
    private static Vector3 origin;
    private static int cursor;
    private static readonly char[] cells=new char[81];
    internal static bool Rain => selected=="Rain";

    internal static void Configure(string file,bool supervise)
    {
        choice=selected=null;
        cursor=0;
        if (!supervise) return;
        request=file;
        dir=Path.GetDirectoryName(file);
        var path=Path.Combine(dir,"weather-case");
        if (File.Exists(path) && new FileInfo(path).Length<=8 &&
            File.ReadAllText(path) is "Rain" or "Spray" or "Auto") choice=File.ReadAllText(path);
    }

    // A single read-only 9 by 9 ground survey around the original parked
    // Host. Neither traversability nor a loaded tyre follows from a cell.
    private static void Survey(ICrew bus,HumanRig rig)
    {
        if (!bus.Current.IsHost || !rig.Seated || cursor==cells.Length ||
            (bus as IServiceProvider)?.GetService(typeof(ISurfaceProbe)) is not ISurfaceProbe probe) return;
        if (cursor==0) origin=RoofTrial.V(rig.Pelvis.World);
        var water=LayerMask.NameToLayer("Water");
        int end=Math.Min(cursor+8,cells.Length);
        for (;cursor<end;cursor++)
        {
            cells[cursor]='?';
            var at=origin+new Vector3((cursor%9-4)*3,4,(cursor/9-4)*3);
            if (!Physics.Raycast(at,Vector3.down,out var hit,10f,~(1<<2),QueryTriggerInteraction.Ignore) ||
                hit.collider==null || hit.rigidbody!=null || hit.normal.y<.72f ||
                hit.collider.gameObject.layer==water || !probe.TrySurface(RoofTrial.World(hit.point),out var s) ||
                s.Support!=default || s.Depth!=0) continue;
            cells[cursor]=s.Kind switch
            {
                GroundKind.Dirt=>'D',GroundKind.Gravel=>'G',GroundKind.Mud=>'M',
                GroundKind.Sand=>'S',GroundKind.Snow=>'N',GroundKind.Grass=>'T',
                GroundKind.Rock=>'R',_=>'?'
            };
        }
    }

    internal static bool InSight(Camera camera,object model)
    {
        if (!Rain || Live.Get(model,"Bones") is not object[] bones ||
            bones.Length!=55 || bones[2] is not Transform chest || chest==null) return false;
        var uv=camera.WorldToViewportPoint(chest.position);
        var from=camera.transform.position;
        var delta=chest.position-from;
        return uv.z>camera.nearClipPlane && uv.z<camera.farClipPlane &&
            uv.x is >.04f and <.96f && uv.y is >.04f and <.96f &&
            delta.magnitude>.1f && !Physics.Raycast(from,delta.normalized,delta.magnitude-.025f,
                ~(1<<2),QueryTriggerInteraction.Ignore);
    }

    internal static object Read(ICrew bus,HumanRig rig)
    {
        if (choice==null) return null;
        try
        {
            if (selected==null)
            {
                bool Flag(string key,string expected)
                {
                    var file=Path.Combine(dir,key);
                    return File.Exists(file) && new FileInfo(file).Length<=8 && File.ReadAllText(file)==expected;
                }
                bool rain=Flag("rain","paired"), spray=Flag("spray","Host");
                if (rain!=spray && (choice=="Auto" || choice==(rain ? "Rain" : "Spray")))
                {
                    selected=rain ? "Rain" : "Spray";
                    if (spray) SprayTrial.Configure(request,true);
                }
                else if (Flag("weather-scan","parked")) Survey(bus,rig);
            }
            var scene=Live.Get(Live.TypeOf("Il2Cpp.SceneReferences"),"Instance");
            var detector=Live.Get(scene,"WeatherDetector");
            object native=Live.Alive(detector) && Live.Get(detector,"IsRaining") is bool rainNow &&
                Live.Get(detector,"IsSnowing") is bool snow && Live.Get(detector,"IsSandy") is bool sand &&
                Live.Get(detector,"IsDusty") is bool dust ?
                new { Rain=rainNow,Snow=snow,Sand=sand,Dust=dust } : null;
            return new { choice,selected,frame=Time.frameCount,native,grid=cursor==cells.Length ? new string(cells) : null };
        }
        catch (Exception) { return null; }
    }
}
