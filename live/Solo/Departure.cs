using System;
using System.IO;
using System.Text;
using HillCrew.Host;
using HillCrew.Net;

namespace HillCrew.Lab;

// Single-use Depart for an operator-selected, visible solo staging screen.
// No profile selection, level selection, UI traversal, save or networking calls.
internal sealed class Departure
{
    private readonly SoloPermit permit;
    private readonly string profile;
    private DateTime? first;
    private GameSession candidate;
    private object runner;
    private int samples;
    private bool closed, released, down;
    private UnityKey enter;

    internal Departure(SoloPermit permit,string profile)
    {
        this.permit=permit;
        this.profile=profile;
    }

    internal bool Requested => permit.Exists;

    internal static string ReadProfile(NativePermit native)
    {
        if (!native.Valid()) return null;
        var info=new FileInfo(Path.Combine(native.Folder,"scripted-slot.txt"));
        if (!info.Exists || info.Length!=7 || (info.Attributes & FileAttributes.ReparsePoint)!=0) return null;
        using var input=info.OpenRead();
        Span<byte> bytes=stackalloc byte[7];
        if (!NativePermit.SingleFile(input) || input.Read(bytes)!=7 || input.ReadByte()!=-1) return null;
        var value=Encoding.ASCII.GetString(bytes);
        return Valid(value) ? value : null;
    }

    private static bool Valid(string s) => s?.Length==7 && s.StartsWith("Player",StringComparison.Ordinal) &&
        s[6] is >= '1' and <= '5';

    internal static bool Loaded(string expected)
    {
        var saver=Live.TypeOf("Il2Cpp.OverlandSaver");
        return Valid(expected) &&
            Live.Get(Live.Get(saver,"ProfileMetadata"),"LastSelectedProfile") as string==expected &&
            Live.Get(Live.Get(Live.Get(saver,"CurrentProfileSave"),"Header"),"Name") as string==expected;
    }

    internal static string Mount(object vehicle)
    {
        // Diagnose a transient unavailable readback without writing a truck, player or location.
        try
        {
            if (!Live.Alive(vehicle)) return "mount-no-truck";
            var type=Live.TypeOf("Il2Cpp.VehicleWinchSystem");
            if (type==null) return "mount-no-binding";
            var winch=Live.VehicleWinch(vehicle);
            if (!Live.Alive(winch))
            {
                var t=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type) ?? type;
                if (Live.Alive(Live.Project(Live.Call(vehicle,"GetComponentInChildren",t),type))) return "mount-child";
                if (Live.Alive(Live.Project(Live.Call(vehicle,"GetComponentInParent",t),type))) return "mount-parent";
                return "mount-absent";
            }
            var state=Live.Get(winch,"WinchIsAttached");
            if (state is not bool busy) return "mount-unknown";
            if (busy) return "mount-attached";
            if (!(Live.FreeWinchRange(winch)>0)) return "mount-no-range";
            var points=Live.Get(winch,"CarWinchPoints");
            return Live.Get(points,"Length") is >0 or >0L ? "mount-free" : "mount-no-sockets";
        }
        catch (Exception) { return "mount-unavailable"; }
    }

    private bool Staging(GameSession s)
    {
        if (s?.Host?.Complete!=true || !s.Solo || !s.Paused || !s.MotorBound || s.Samples<=0 ||
            !s.Host.Bus.Current.IsHost || s.Host.Bus.GetService(typeof(INetworkTransport))!=null ||
            Live.Get(s,"game") is not GameWorld game || game.Count!=1 ||
            Live.Get(Live.TypeOf("UnityEngine.Application"),"isFocused") is not true ||
            Live.Get(Live.TypeOf("Il2Cpp.StateLobbyMenu"),"IsInLobby") is not true || !Loaded(profile) ||
            s.InputMap?.Invoke() is not ("UIWithCameraZoomOrbitAndMouse" or "UIWithCameraZoomAndOrbit" or "UI"))
            return false;
        var r=s.Runner;
        int actor=s.Host.Bus.Current.Me;
        if (!Live.Alive(r) || actor<=0 || Live.Get(r,"IsRunning") is not true ||
            Live.Get(r,"IsShutdown") is true || Live.Get(r,"IsResimulation") is true ||
            Live.Get(r,"IsSinglePlayer") is false ||
            !(Live.Get(r,"IsSinglePlayer") is true || Live.Get(r,"GameMode")?.ToString()=="Single") ||
            GameWorld.Id(Live.Get(r,"LocalPlayer"))!=actor ||
            Live.Get(Live.Get(game.LocalPlayer,"Object"),"HasInputAuthority") is not true) return false;
        int count=0;
        foreach (var peer in Live.Elements(Live.Get(r,"ActivePlayers"),2))
            if (++count>1 || GameWorld.Id(peer)!=actor) return false;
        return count==1;
    }

    internal bool Poll(GameSession s)
    {
        if (closed) return false;
        if (!Staging(s))
        {
            first=null;
            if (Requested) closed=true;
            return false;
        }
        if (first==null || candidate!=s || !Live.Same(runner,s.Runner))
        {
            first=DateTime.UtcNow;
            candidate=s;
            runner=s.Runner;
            samples=s.Samples;
            if (Requested) closed=true;
            return false;
        }
        if (s.Samples<=samples)
        {
            if (Requested) closed=true;
            return false;
        }
        samples=s.Samples;
        if (!Requested) return true;
        closed=true;
        if (!permit.Claim(first.Value)) return false;
        try
        {
            enter=new UnityKey(UnityKey.Keyboard);
            if (!permit.Valid() || !Staging(s)) { permit.Finish("abort-guard"); enter=null; return false; }
            enter.Press();
            permit.Note("pressed");
        }
        catch (Exception) { Release(); permit.Finish("abort-enter"); }
        return true;
    }

    internal bool FinishKey()
    {
        if (enter==null) return false;
        try
        {
            if (!released)
            {
                down=enter.Down;
                enter.Release();
                released=true;
                return true;
            }
            if (!enter.Up && permit.Millis<1200) return true;
            permit.Finish(permit.Valid() && down && enter.Up ? "released" : "abort-key");
            enter=null;
        }
        catch (Exception) { Release(); }
        return true;
    }

    internal void Release()
    {
        try { enter?.Release(); }
        finally { enter=null; }
    }
}
