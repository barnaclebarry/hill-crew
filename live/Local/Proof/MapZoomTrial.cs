using System;
using System.IO;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.V1;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

// One supervised, parked interval. Both games monitor their own controls.
// Only the seated passenger can queue the four fixed Unity scroll deltas.
internal static class MapZoomTrial
{
    private static readonly int[] Scale={4,8,4,2,4};
    private static string token,driver,fault;
    private static GameSession session;
    private static object inset;
    private static Mouse mouse;
    private static int frames,issued,pressed,reset,sign,atPress,atReset;
    private static float impulse;
    private static long started,queued;
    private static bool done;

    internal static object Sample() => (fault==null && token==null) || done ? null :
        new { fault,frames,issued,pressed,reset,sign,impulse,atPress,atReset };

    internal static void Tick(string file,bool allowed)
    {
        if(done || fault!=null || token==null && !File.Exists(file)) return;
        try { Observe(file,allowed); }
        catch(Exception e) { fault=e.GetBaseException().GetType().Name; }
    }

    private static void Observe(string file,bool allowed)
    {
        string path=Path.GetDirectoryName(file);
        string Read(string marker)=>File.ReadAllText(Path.Combine(path,marker)).Trim();
        string run=Path.GetFileName(path);
        string role=Path.GetFileNameWithoutExtension(file);
        bool opening=token==null;
        if(!File.Exists(Path.Combine(path,"zoom-period")))
        {
            if(!opening) done=true;
            else fault="markers";
            return;
        }
        long now=Environment.TickCount64;
        if(opening)
        {
            started=now;
            driver=Read("zoom-map");
            if(!Guid.TryParseExact(run,"N",out _) || Environment.GetEnvironmentVariable("HILL_FIELD_RUN")!=run ||
                role is not ("Host" or "Guest") || Environment.GetEnvironmentVariable("HILL_FIELD_ROLE")!=role ||
                driver is not ("Host" or "Guest")) { fault="identity"; return; }
            session=Live.Get(Melon<CrewMod>.Instance,"session") as GameSession;
            inset=Live.Get(session,"Inset");
            mouse=Mouse.current;
        }
        bool requested=File.Exists(file);
        var watch=File.GetLastWriteTimeUtc(Path.Combine(path,"watch"));
        if(!allowed || !FieldSaves.Selected || now-started>25000 ||
            !File.Exists(Path.Combine(path,"live")) || File.Exists(Path.Combine(path,"stop")) ||
            (DateTime.UtcNow-watch).TotalSeconds is <0 or >60 ||
            requested && (Read("mode.txt")!="Controls" || Read("zoom-period")!=run ||
                Read("zoom-map")!=driver || Read("map-drive")!=driver))
        { fault="supervision"; return; }

        bool passenger=role!=driver;
        if(session==null || !ReferenceEquals(session,Live.Get(Melon<CrewMod>.Instance,"session")) ||
            session.Host==null || session.Paused || session.Solo || session.Picker.Open ||
            session.MapOpen!=passenger || !ReferenceEquals(inset,Live.Get(session,"Inset")) ||
            Live.Get(session,"self") is not CrewState actor || actor.Player!=session.Host.Bus.Current.Me ||
            actor.Mode!=(passenger ? Mode.Riding : Mode.Driving) || actor.Seat!=(passenger ? 1 : 0) ||
            (actor.Home==actor.Current)==passenger || actor.Current.Generation==0 ||
            Live.Get(session.Host.Bus.FindTruck(actor.Current),"cachedRigidbody") is not Rigidbody body ||
            body==null || !(body.linearVelocity.magnitude<=.12f) || !GameInput.IsReady ||
            StockExercise.Top<StateGame>()==null || StateMapScreen.IsOpen)
        { fault="seat"; return; }
        var maps=GameInput.GetActiveMaps();
        var top=passenger ? GameInput.Map.UIWithCameraZoomAndOrbit : GameInput.Map.Driving;
        if(maps==null || maps.Length==0 || maps[0]!=top || !GameInput.IsMapActive(top) ||
            !passenger && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed() ||
            mouse==null || !mouse.added || !Live.Same(mouse,Mouse.current) || passenger && !mouse.enabled)
        { fault="controls"; return; }

        string tag=$"{run}|{role}|{Environment.ProcessId}|{actor.Player}|{actor.Current.NetworkId}|{actor.Current.Generation}|";
        if(opening) token=tag;
        if(tag!=token) { fault="changed"; return; }
        frames++;
        Vector2 delta=mouse.scroll.ReadValue();
        if(!float.IsFinite(delta.x+delta.y) || MathF.Abs(delta.x)>.001f ||
            issued!=reset && now-queued>1800) { fault="delta"; return; }
        if(MathF.Abs(delta.y)>.001f)
        {
            impulse=delta.y;
            if(!passenger || pressed==issued || MathF.Abs(delta.y-sign*120)>.05f)
            { fault="unexpected-wheel"; return; }
            atPress=frames;
            pressed++;
        }
        else if(reset<pressed)
        {
            // The Input System clears a DeltaControl at the next update.
            atReset=frames;
            reset++;
        }
        if(!requested) return;
        var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(file);
        int step=opening ? 0 : issued+1;
        if(age.TotalSeconds is <0 or >2 || new FileInfo(file).Length is <1 or >150 ||
            File.ReadAllText(file)!=token+step || step>=Scale.Length || !opening && !passenger)
        { fault="request"; return; }
        File.Delete(file);
        if(opening) return;
        if(issued!=reset || delta.sqrMagnitude>.001f || mouse.delta.ReadValue().sqrMagnitude>.001f ||
            mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed ||
            Live.Get(Live.Get(UnityKey.Keyboard,"anyKey"),"isPressed") is not false ||
            Live.Get(Live.Get(inset,"Window"),"Width") is not float before || before!=1f/Scale[issued])
        { fault="busy"; return; }

        sign=Math.Sign(Scale[step]-Scale[issued]);
        queued=now;
        issued=step;
        InputControlExtensions.QueueValueChange<Vector2>(mouse.scroll,new Vector2(0,120*sign),-1d);
    }
}
