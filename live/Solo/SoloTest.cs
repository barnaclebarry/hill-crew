using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using MelonLoader;

[assembly: MelonInfo(typeof(HillCrew.Lab.SoloTest), "Hill Crew Solo Test", "1.0.0", "Hill Crew")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace HillCrew.Lab;

internal enum Guard { Session, Solo, Profile, Focus, Pause, Motor, Self, Home, Map, Peers, Vehicle, Fresh, Position, Ready, Lobby }

// A private capability for a single run, consumed by atomically creating the
// provenance log. Neither the game nor this assembly ever creates solo.txt.
internal sealed class SoloPermit
{
    private readonly NativePermit native;
    private readonly string marker, progress, result;
    private DateTime issued;
    private readonly Stopwatch elapsed = new();
#if HILLCREW_SOLO_FIXTURE
    // Only the offline runner has a synthetic frame clock. Marker freshness,
    // absolute expiry and revocation still use the real filesystem and UTC.
    internal long? FrameMillis { get; set; }
    internal long Millis => FrameMillis ?? elapsed.ElapsedMilliseconds;
#else
    internal long Millis => elapsed.ElapsedMilliseconds;
#endif
    internal bool Claimed { get; private set; }
    internal SoloPermit(NativePermit native, bool departure=false)
    {
        this.native=native;
        var prefix=departure ? "depart" : "solo";
        marker=Path.Combine(native.Folder,prefix+".txt");
        progress=Path.Combine(native.Folder,prefix+"-progress.txt");
        result=Path.Combine(native.Folder,prefix+"-result.txt");
    }

    internal bool Exists => File.Exists(marker);
    internal bool Available => native.Valid();
    private Guard? previous;
    private int changes;
    internal void Signal(Guard gate)
    {
        if (Claimed || changes>=64 || previous==gate || !native.Valid()) return;
        var path=Path.Combine(native.Folder,"solo-state.txt");
        if (previous.HasValue)
        {
            var info=new FileInfo(path);
            if (!info.Exists || info.Length>1024 || (info.Attributes & FileAttributes.ReparsePoint)!=0) return;
        }
        else if (File.Exists(path)) return;
        using var file=new FileStream(path,previous.HasValue ? FileMode.Open : FileMode.CreateNew,
            FileAccess.Write,FileShare.Read);
        if (!NativePermit.SingleFile(file)) return;
        file.Seek(0,SeekOrigin.End);
        file.Write(Encoding.ASCII.GetBytes(gate.ToString().ToLowerInvariant()+"\n"));
        previous=gate;
        changes++;
    }
    private bool Verify(DateTime time)
    {
        if (!native.Valid() || Millis >= 20000 || time < issued || time-issued >= TimeSpan.FromSeconds(45)) return false;
        var info=new FileInfo(marker);
        if (!info.Exists || info.LastWriteTimeUtc != issued || info.Length!=32 ||
            (info.Attributes & FileAttributes.ReparsePoint)!=0) return false;
        using var input=info.OpenRead();
        Span<byte> bytes=stackalloc byte[32];
        return NativePermit.SingleFile(input) && input.Read(bytes)==32 && input.ReadByte()==-1 &&
            bytes.SequenceEqual(Encoding.ASCII.GetBytes(native.Id));
    }
    internal bool Claim(DateTime ready)
    {
        if (Claimed || !native.Valid() || File.Exists(result) || File.Exists(progress)) return false;
        issued=File.GetLastWriteTimeUtc(marker);
        if (issued < ready || !Verify(DateTime.UtcNow)) return false;
        using var file=new FileStream(progress, FileMode.CreateNew, FileAccess.Write,FileShare.Read);
        file.Write(Encoding.ASCII.GetBytes("scripted-solo\n"));
        Claimed=true;
        elapsed.Start();
        return true;
    }
    internal bool Valid() => Claimed && Verify(DateTime.UtcNow);
    internal void Note(string phase)
    {
        if (!Valid()) return;
        var file=new FileInfo(progress);
        if (!file.Exists || file.Length>1024 || (file.Attributes & FileAttributes.ReparsePoint)!=0) return;
        using var stream=new FileStream(progress,FileMode.Open,FileAccess.Write,FileShare.Read);
        if (!NativePermit.SingleFile(stream)) return;
        stream.Seek(0,SeekOrigin.End);
        stream.Write(Encoding.ASCII.GetBytes($"{Millis} {phase}\n"));
    }
    internal void Finish(string code)
    {
        if (!Claimed || !native.Valid()) return;
        using var file=new FileStream(result,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        file.Write(Encoding.ASCII.GetBytes(code+"\n"));
    }
}

internal enum Step { Park, Exit, Settle, Approach, Pick, Cancel, Door, Outward, Turn, Back, Board, Recover, Confirm }
internal readonly record struct Sample(bool Driver, bool CanExit, bool FreshInput, Pose? Pose,
    Vec Truck, bool Pickup, bool Carrying, Vec? Approach=null);

internal sealed class Recipe
{
    internal Step Phase { get; private set; }
    internal WalkAxes Axes { get; private set; }
    internal string Result { get; private set; }
    private long since;
    private Vec start, goal, socket;
    private bool approached;
    private bool recovered;
    private void Next(Step phase,long now) { Phase=phase; since=now; }
    private static float Distance(Vec a,Vec b) =>
        MathF.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
    private static WalkAxes Toward(Vec from,Vec to) =>
        new(0,.72f,MathF.Atan2(to.X-from.X,to.Z-from.Z)*180/MathF.PI);

    // The route specifies a world heading. The input lease ends in ReadAxes,
    // so the walker can apply the current eye or orbit yaw before moving.
    internal WalkAxes RelativeTo(float yaw)
    {
        float delta=(Axes.CameraYaw-yaw)*MathF.PI/180;
        float s=MathF.Sin(delta), c=MathF.Cos(delta);
        return Axes with { Right=c*Axes.Right+s*Axes.Forward,
            Forward=c*Axes.Forward-s*Axes.Right, CameraYaw=yaw };
    }

    // Approach a nearby socket from outside the truck. Never cross the vehicle
    // centreline or choose a socket belonging to a different truck.
    internal static Vec? StandBySocket(Vec door,Vec truck,Truck home,IReadOnlyList<HookSocket> sockets)
    {
        float d=Distance(door,truck);
        if (!(d>1 && d<3) || sockets==null || sockets.Count>128) return null;
        float x=(door.X-truck.X)/d, z=(door.Z-truck.Z)/d;
        Vec? best=null;
        float nearest=3f;
        foreach (var item in sockets)
        {
            if (item.Truck!=home || !item.Available || !item.CanTake || item.Index<=0 || !(item.MaxRange>0)) continue;
            var p=item.World;
            float side=(p.X-truck.X)*x+(p.Z-truck.Z)*z;
            if (!(side>=-.25f && side<2 && MathF.Abs(p.Y-door.Y)<2f)) continue;
            float offset=MathF.Max(.8f,MathF.Max(d-.2f,1.35f)-side);
            var next=new Vec(p.X+x*offset,door.Y,p.Z+z*offset);
            float length=Distance(next,door);
            if (length>.15f && length<nearest) { nearest=length; best=next; }
        }
        return best;
    }

    // Preview the entire route against the same collision API used by the production
    // walker. Retain per-step production collision and slope checks during movement.
    internal bool ClearPath(IFootGround ground)
    {
        if (ground==null || Phase is not (Step.Outward or Step.Approach)) return false;
        Vec end=Phase==Step.Approach ? socket : goal;
        float height=start.Y;
        for (int i=1;i<=20;i++)
        {
            float t=i/20f;
            var point=new Vec(start.X+(end.X-start.X)*t,height,start.Z+(end.Z-start.Z)*t);
            if (!ground.TryFloor(point,out var floor) || !ExitSolver.Walkable(floor) ||
                MathF.Abs(floor.Height-height)>.20f || MathF.Abs(floor.Height-start.Y)>.50f ||
                !ground.CanStand(point with {Y=floor.Height},ExitSolver.Radius,ExitSolver.Height))
                return false;
            height=floor.Height;
        }
        return true;
    }
    internal void SkipApproach(long now)
    {
        if (Phase!=Step.Approach) throw new InvalidOperationException();
        approached=false;
        Next(Step.Outward,now);
    }

    internal ActionKind? Advance(Sample s,long now)
    {
        Axes=default;
        if (Result!=null) return null;
        long dt=now-since;
        if (now>=19000) { Result="abort-deadline"; return null; }
        if (Phase==Step.Park)
        {
            if (!s.Driver) Result="abort-driver";
            else if (dt>3000) Result="abort-park";
            else if (dt>=450 && s.CanExit && s.FreshInput) { Next(Step.Exit,now); return ActionKind.Exit; }
            return null;
        }
        if (Phase==Step.Exit)
        {
            if (!s.Driver && s.Pose.HasValue) Next(Step.Settle,now);
            else if (dt>1800) Result="abort-exit";
            return null;
        }
        if (Phase==Step.Board || Phase==Step.Recover)
        {
            if (s.Driver) Next(Step.Confirm,now);
            else if (dt>1400 && Phase==Step.Board) return Recover(now);
            else if (dt>2000) Result="abort-return";
            return null;
        }
        if (Phase==Step.Confirm)
        {
            if (!s.Driver) Result="abort-return";
            else if (dt>=650) Result=recovered ? "recovered" : "complete";
            return null;
        }
        if (s.Driver || s.Pose is not Pose p) { Result="abort-pose"; return null; }
        var here=p.Position;
        switch (Phase)
        {
            case Step.Settle:
                if (dt>1800) return Recover(now);
                if (dt<500 || p.SpeedMps>.08f) break;
                start=here;
                float length=Distance(here,s.Truck);
                if (!(length>.65f && length<4.5f)) return Recover(now);
                // PeopleCheck requires at least two metres of net displacement.
                goal=new Vec(here.X+2.1f*(here.X-s.Truck.X)/length, here.Y,
                    here.Z+2.1f*(here.Z-s.Truck.Z)/length);
                if (s.Pickup) { Next(Step.Pick,now); return ActionKind.TakeHook; }
                if (s.Approach is Vec near && Distance(near,here)<3f)
                {
                    socket=near;
                    approached=true;
                    Next(Step.Approach,now);
                    break;
                }
                Next(Step.Outward,now);
                break;
            case Step.Approach:
            case Step.Door:
                if (Distance(here,start)>3.1f || MathF.Abs(here.Y-start.Y)>.55f || dt>3200)
                    return Recover(now);
                if (Phase==Step.Approach)
                {
                    if (s.Pickup) { Next(Step.Pick,now); return ActionKind.TakeHook; }
                    if (Distance(here,socket)>.08f) Axes=Toward(here,socket);
                    else if (dt>2450) Next(Step.Door,now);
                }
                else if (Distance(here,start)<=.105f) Next(Step.Outward,now);
                else Axes=Toward(here,start);
                break;
            case Step.Pick:
                if ((dt>=450 && s.Carrying && p.Carrying) || dt>=1300)
                {
                    Next(Step.Cancel,now);
                    return ActionKind.CancelHook;
                }
                break;
            case Step.Cancel:
                if (dt>=350 && !s.Carrying && !p.Carrying) Next(approached ? Step.Door : Step.Outward,now);
                else if (dt>1500) return Recover(now);
                break;
            case Step.Outward:
                if (Distance(here,start)>2.4f || MathF.Abs(here.Y-start.Y)>.55f) return Recover(now);
                if (Distance(here,goal)<=.085f && Distance(here,start)>=2)
                    Next(Step.Turn,now);
                else if (dt>3200) return Recover(now);
                else Axes=Toward(here,goal);
                break;
            case Step.Turn:
                if (dt>=450) Next(Step.Back,now);
                break;
            case Step.Back:
                if (Distance(here,start)<=.12f)
                {
                    Next(Step.Board,now);
                    return ActionKind.Board;
                }
                if (dt>3200 || Distance(here,start)>2.4f || MathF.Abs(here.Y-start.Y)>.55f)
                    return Recover(now);
                Axes=Toward(here,start);
                break;
        }
        return null;
    }
    internal ActionKind Recover(long now)
    {
        recovered=true;
        Next(Step.Recover,now);
        return ActionKind.ReturnHome;
    }
}

public sealed class SoloTest : MelonMod, IWalkingInput
{
    private readonly Recipe recipe=new();
    private readonly Stopwatch boot=Stopwatch.StartNew();
    private SoloPermit permit;
    private Departure departure;
    private UnityKey.Chord keys;
    private string profile;
    private bool ended;
    private long poll, lastFresh, lastFrame=-1;
    private DateTime? ready;
    private GameSession session;
    private CrewHost host;
    private WalkerModule walker;
    private IWalkingInput prior;
    private object runner, vehicle, player;
    private Guard gate;
    private long warmFrame;
    private CrewState driver;
    private uint epoch;
    private int initialSamples, lastSamples;
    private Vec origin;
    private Pose? pose;
    private long poseFrame;
    private IDisposable poses;
    private LocalView? view;
    private IDisposable views;

    public override void OnInitializeMelon()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("HILLCREW_LAB_RUN") != null ||
                Environment.GetEnvironmentVariable("HILLCREW_LAB_DIR") != null) return;
            var native=NativePermit.Find(Environment.GetEnvironmentVariable("LOCALAPPDATA"),null);
            if (native==null) return;
            profile=Departure.ReadProfile(native);
            if (profile==null) return;
            permit=new SoloPermit(native);
            departure=new Departure(new SoloPermit(native,true),profile);
            if (permit.Exists || departure.Requested) ended=true; // No pre-arming at boot.
        }
        catch (Exception) { ended=true; }
    }

    private static GameSession Current()
    {
        var mod=Melon<CrewMod>.Instance;
        if (mod==null || !mod.Registered || Live.Get(mod,"running") is not true) return null;
        return Live.Get(mod,"session") as GameSession;
    }

    private bool Inspect(out Sample sample)
    {
        sample=default;
        gate=Guard.Session;
        var s=Current();
        if (s==null || s.Host?.Complete!=true) return false;
        gate=Guard.Solo;
        if (!s.Solo || !s.Host.Bus.Current.IsHost) return false;
        gate=Guard.Profile;
        if (!Departure.Loaded(profile)) return false;
        gate=Guard.Focus;
        if (Live.Get(Live.TypeOf("UnityEngine.Application"),"isFocused") is not true) return false;
        gate=Guard.Pause;
        if (s.Paused) return false;
        gate=Guard.Motor;
        if (!s.MotorBound) return false;
        gate=Guard.Self;
        if (Live.Get(s,"self") is not CrewState actor || actor.Player<=0 ||
            Live.Get(s,"game") is not GameWorld game) return false;
        gate=Guard.Home;
        if (actor.Home!=game.LocalTruck || actor.Current!=actor.Home || actor.Home.Generation==0) return false;
        var h=s.Host;
        var f=h.Bus.Current;
        gate=Guard.Map;
        var map=s.InputMap?.Invoke();
        bool driving=actor.Mode==Mode.Driving && actor.Seat==0;
        if (!f.IsHost || actor.Player!=f.Me ||
            (!driving && (actor.Mode!=Mode.Walking || actor.Seat!=-1)) ||
            !(map=="Driving" || (!driving && map=="UIWithCameraZoomAndOrbit"))) return false;
        var r=s.Runner;
        gate=Guard.Solo;
        if (!Live.Alive(r) || Live.Get(r,"IsRunning") is not true || Live.Get(r,"IsShutdown") is true ||
            Live.Get(r,"IsResimulation") is true ||
            Live.Get(r,"IsSinglePlayer") is false ||
            !(Live.Get(r,"IsSinglePlayer") is true || Live.Get(r,"GameMode")?.ToString()=="Single") ||
            GameWorld.Id(Live.Get(r,"LocalPlayer"))!=actor.Player) return false;
        int count=0;
        gate=Guard.Peers;
        if (game.Count!=1 || h.Bus.GetService(typeof(HillCrew.Net.INetworkTransport))!=null) return false;
        foreach (var peer in Live.Elements(Live.Get(r,"ActivePlayers"),2))
            if (++count>1 || GameWorld.Id(peer)!=actor.Player) return false;
        if (count!=1) return false;
        gate=Guard.Vehicle;
        var w=h.Module<WalkerModule>();
        var hooks=h.Module<HookModule>();
        var seat=h.Module<SeatModule>();
        var v=h.Bus.FindTruck(actor.Home);
        if (!Live.Alive(v) || Live.Get(w,"trucks") is not Dictionary<Truck,TruckView> trucks ||
            trucks.Count!=1 || !trucks.TryGetValue(actor.Home,out var truck) || truck.Driver!=actor.Player ||
            Live.Get(Live.Get(game.LocalPlayer,"Object"),"HasInputAuthority") is not true ||
            !Live.Same(Live.Get(game.LocalPlayer,"vehicleBase"),v)) return false;
        gate=Guard.Position;
        if (!(Math.Abs(truck.SpeedMps)<=.1f)) return false;
        bool same=s==session && host==h && w==walker && Live.Same(r,runner) && Live.Same(v,vehicle) &&
            Live.Same(player,game.LocalPlayer) && f.Epoch==epoch && actor.Player==driver.Player &&
            actor.Home==driver.Home && MathF.Abs(truck.Position.X-origin.X)<.18f &&
            MathF.Abs(truck.Position.Y-origin.Y)<.18f && MathF.Abs(truck.Position.Z-origin.Z)<.18f;
        if (!permit.Claimed)
        {
            if (!driving || hooks.Preview.HasValue) return false;
            gate=Guard.Fresh;
            if (!same)
            {
                ready=null;
                session=s; host=h; walker=w; runner=r; vehicle=v; player=game.LocalPlayer;
                driver=actor; epoch=f.Epoch; origin=truck.Position;
                warmFrame=f.NowMs;
                lastSamples=s.Samples;
                return false;
            }
            if (s.Samples<=lastSamples || f.NowMs<=warmFrame) return false;
            warmFrame=f.NowMs;
            lastSamples=s.Samples;
        }
        else if (!same) return false;
        gate=Guard.Ready;
        Vec? approach=null;
        if (recipe.Phase==Step.Settle && pose is Pose atDoor && !hooks.Pickup.HasValue &&
            Live.Get(hooks,"port") is IHookPort port)
            approach=Recipe.StandBySocket(atDoor.Position,truck.Position,driver.Home,port.Sockets(driver.Player));
        sample=new Sample(driving,seat.CanExit==true,s.Samples>initialSamples,
            poseFrame==f.NowMs ? pose : null,truck.Position,hooks.Pickup?.Truck==driver.Home,hooks.Preview.HasValue,approach);
        return true;
    }

    public override void OnUpdate()
    {
        if (ended || permit==null) return;
        try
        {
            // Release Enter on the next Unity update, including after a revoked permit.
            if (departure?.FinishKey()==true) return;
            if (!permit.Claimed)
            {
                if (boot.ElapsedMilliseconds<poll) return;
                poll=boot.ElapsedMilliseconds+250;
                if (!permit.Available) { ended=true; return; }
                if (departure!=null && departure.Poll(Current()))
                {
                    ready=null;
                    session=null;
                    permit.Signal(Guard.Lobby);
                    if (permit.Exists) ended=true;
                    return;
                }
                if (!Inspect(out var initial) || !initial.Driver)
                {
                    ready=null;
                    if (gate!=Guard.Fresh) session=null;
                    permit.Signal(gate);
                    if (permit.Exists) ended=true;
                    return;
                }
                ready ??= DateTime.UtcNow;
                permit.Signal(Guard.Ready);
                if (!permit.Exists) return;
                if (!permit.Claim(ready.Value)) { ended=true; return; }
                initialSamples=lastSamples=session.Samples;
                poses=host.Bus.On<LocalPose>(item =>
                {
                    if (item.Value.Player!=driver.Player) return;
                    pose=item.Value; poseFrame=host.Bus.Current.NowMs;
                });
                views=host.Bus.On<LocalView>(item=>view=item);
                permit.Note("park");
                permit.Note(Departure.Mount(vehicle));
            }
            // Boarding can restore driving in the same tick that sampled the
            // walking map. Only release keys until the next sample. Never
            // require a new input map, focus or permit to release a key.
            if (keys?.Releasing==true)
            {
                if (keys.Tick()) keys=null;
                return;
            }
            if (!permit.Valid() || !Inspect(out var state))
            {
                permit.Note("guard-"+gate.ToString().ToLowerInvariant());
                Stop("abort-guard");
                return;
            }
            if (keys!=null)
            {
                if (keys.Tick()) keys=null;
                return;
            }
            var now=permit.Millis;
            if (recipe.Phase==Step.Pick && !previewChecked &&
                host.Module<HookModule>().Preview is HookLine preview)
            {
                permit.Note(preview.CanClip ? "anchor-near" : "anchor-"+preview.Problem.ToString().ToLowerInvariant());
                previewChecked=true;
            }
            if (session.Samples>lastSamples) { lastSamples=session.Samples; lastFresh=now; }
            if (now-lastFresh>1500) { Stop("abort-stale"); return; }
            if (lastFrame==host.Bus.Current.NowMs) return;
            lastFrame=host.Bus.Current.NowMs;
            var before=recipe.Phase;
            var action=recipe.Advance(state,now);
            if (before!=Step.Approach && recipe.Phase==Step.Approach &&
                !recipe.ClearPath(Live.Get(walker,"ground") as IFootGround))
            {
                permit.Note("socket-path-blocked");
                recipe.SkipApproach(now);
            }
            if (before!=Step.Outward && recipe.Phase==Step.Outward &&
                !recipe.ClearPath(Live.Get(walker,"ground") as IFootGround))
            {
                permit.Note("path-blocked");
                action=recipe.Recover(now);
            }
            if (recipe.Phase!=before) permit.Note(recipe.Phase.ToString().ToLowerInvariant());
            if (recipe.Result!=null) { Stop(recipe.Result); return; }
            if (action.HasValue) Press(action.Value);
            if (recipe.Axes!=default)
            {
                if (state.Driver || prior!=null || Live.Get(walker,"input") is not IWalkingInput input)
                    throw new InvalidOperationException();
                view=null; // Require the heading sampled just before this movement step.
                prior=input;
                if (!Live.Set(walker,"input",this)) throw new InvalidOperationException();
            }
        }
        catch (Exception)
        {
            if (permit.Claimed) Stop("abort-error");
            else
            {
                ready=null;
                session=null;
                try { if (permit.Exists) ended=true; else permit.Signal(gate); }
                catch (Exception) { ended=true; }
            }
        }
    }

    private bool previewChecked;
    private void Press(ActionKind kind)
    {
        if (kind is not (ActionKind.Exit or ActionKind.TakeHook or ActionKind.CancelHook or
            ActionKind.Board or ActionKind.ReturnHome) || !permit.Valid() || !Inspect(out var state) ||
            state.Driver!=(kind==ActionKind.Exit)) throw new InvalidOperationException();
        keys=new UnityKey.Chord(kind);
        keys.Tick();
    }

    // One simulation step per lease. Never retain a private input provider on a
    // mode change, a stalled Unity update or an exception in the observation path.
    public WalkAxes ReadAxes()
    {
        try
        {
            if (!ended && permit.Valid() && permit.Millis-lastFresh<=1500 &&
                Inspect(out var current) && !current.Driver && view is { } camera && float.IsFinite(camera.Yaw))
                return recipe.RelativeTo(camera.Yaw%360);
            Stop("abort-axes");
        }
        catch (Exception) { Stop("abort-axes"); }
        finally { Restore(); }
        return default;
    }

    private void Restore()
    {
        if (prior==null) return;
        if (ReferenceEquals(Live.Get(walker,"input"),this)) Live.Set(walker,"input",prior);
        prior=null;
    }
    private void Stop(string code)
    {
        departure?.Release();
        if (ended) return;
        ended=true;
        try
        {
            try { keys?.Release(); }
            finally { Restore(); poses?.Dispose(); views?.Dispose(); }
        }
        catch (Exception) { code="abort-restore"; }
        finally { try { permit?.Finish(code); } catch (Exception) { } }
    }
    public override void OnApplicationQuit() => Stop("abort-quit");
    public override void OnDeinitializeMelon() => Stop("abort-unload");
}
