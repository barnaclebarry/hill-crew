using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using HillCrew.Lab;
using HillCrew.Host;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppFusion;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityEngine.InputSystem
{
    public static class InputControlExtensions
    {
        public static int Presses, Releases;
        public static void QueueValueChange<T>(Button button,T value,double time)
        {
            if (time!=-1d || value is not float v || (v!=1f && v!=0f))
                throw new InvalidOperationException();
            button.isPressed=v==1f;
            if (button.isPressed) Presses++; else Releases++;
        }
    }
}

namespace Il2Cpp
{
    public static class StateLobbyMenu { public static bool IsInLobby; }
    public static class OverlandSaver
    {
        public static object ProfileMetadata=new { LastSelectedProfile="Player5" };
        public static object CurrentProfileSave=new { Header=new { Name="Player5" } };
    }
}

// Only the test runner uses this registry. The payload builds against MelonLoader.
namespace MelonLoader
{
    public sealed class Registration
    {
        public bool Registered=true, running=true;
        public GameSession session;
    }
    public static class Melon<T> { public static Registration Instance=new(); }
}

internal static class Program
{
    private const string Id="ab129988ab129988ab129988ab129988";
    private static int count;
    private static void Test(bool value,string name)
    {
        if (!value) throw new InvalidOperationException(name);
        count++;
    }

    private static void Stamp(string path,string token,DateTime issued)
    {
        File.WriteAllText(path,token);
        File.SetLastWriteTimeUtc(path,issued);
    }

    // Automatic file timestamps can lag the high-resolution UTC read used by
    // Departure and SoloTest. Wait for a representable instant after readiness,
    // before the next synthetic frame. Never change the production clock or gate.
    private static void RequestAfterReady(string folder,string marker)
    {
        var path=Path.Combine(folder,marker);
        var ready=DateTime.UtcNow;
        File.WriteAllText(path,Id);
        var budget=Stopwatch.StartNew();
        do
        {
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow);
            var stored=File.GetLastWriteTimeUtc(path);
            if (stored>=ready)
            {
                while (DateTime.UtcNow<stored && budget.ElapsedMilliseconds<3000) Thread.Sleep(5);
                if (stored<=DateTime.UtcNow) return;
            }
            Thread.Sleep(5);
        } while (budget.ElapsedMilliseconds<3000);
        throw new InvalidOperationException("Synthetic request timestamp outside readiness window");
    }

    private static SoloPermit New(string dir,out string folder)
    {
        string root=Path.Combine(dir,"HillCrew","Lab","native");
        folder=Path.Combine(root,Id);
        Directory.CreateDirectory(folder);
        // Both supervisor markers predate the session, as they do on a real launch.
        var issued=DateTime.UtcNow.AddSeconds(-10);
        Stamp(Path.Combine(root,"active.txt"),Id,issued);
        Stamp(Path.Combine(folder,"armed.txt"),Id,issued);
        var native=NativePermit.Find(dir,null);
        Test(native!=null,"synthetic native permit unavailable");
        return new SoloPermit(native);
    }

    private sealed class Ground : IFootGround
    {
        public bool Obstacle;
        public float Drop;
        public bool TryFloor(Vec p,out Floor floor)
        {
            floor=new Floor(p.X>2 ? -Drop : 0,1);
            return true;
        }
        public bool CanStand(Vec point,float radius,float height) => !Obstacle || point.X<3;
    }

    private static void Policy(string dir)
    {
        var gate=New(dir,out var folder);
        var native=NativePermit.Find(dir,null);
        var scripted=Path.Combine(folder,"scripted-slot.txt");
        foreach (string invalid in new[]{"Player6","player5","Player5\n","Player0","Player12","5"})
        {
            File.WriteAllText(scripted,invalid);
            Test(Departure.ReadProfile(native)==null,"bad slot refused");
        }
        File.WriteAllText(scripted,"Player5");
        Test(Departure.ReadProfile(native)=="Player5" && Departure.Loaded("Player5"),"active profile");
        Test(!Departure.Loaded("Player1"),"wrong profile");
        OverlandSaver.CurrentProfileSave=new { Header=new {Name="Player1"} };
        Test(!Departure.Loaded("Player5"),"wrong in-memory profile");
        OverlandSaver.CurrentProfileSave=new { Header=new {Name="Player5"} };
        Keyboard.current.anyKey.isPressed=true;
        bool heldRejected=false;
        try { new UnityKey(Keyboard.current); }
        catch (InvalidOperationException) { heldRejected=true; }
        finally { Keyboard.current.anyKey.isPressed=false; }
        Test(heldRejected,"held key refused");
        try { new UnityKey.Chord(ActionKind.ReelIn); Test(false,"motor chord"); }
        catch (ArgumentOutOfRangeException) { Test(true,"motor key refused"); }
        var partial=new UnityKey.Chord(ActionKind.Exit);
        partial.Tick(); partial.Tick();
        Test(Keyboard.current.eKey.isPressed && Keyboard.current.leftCtrlKey.isPressed,"chord pressed");
        partial.Release();
        Test(!Keyboard.current.eKey.isPressed && !Keyboard.current.leftCtrlKey.isPressed,"interrupted chord released");
        var path=Path.Combine(folder,"solo.txt");
        var issued=DateTime.UtcNow.AddSeconds(-3);
        var ready=issued.AddSeconds(-3);
        Test(!gate.Exists && !gate.Claim(ready),"default inert");
        foreach (string bad in new[]{Id.ToUpperInvariant(),Id+"\n",Id[..31],new string('0',32)})
        {
            Stamp(path,bad,issued);
            Test(!gate.Claim(ready),"exact one-use token");
        }
        Stamp(path,Id,ready.AddSeconds(-3));
        Test(!gate.Claim(ready),"prearmed");
        Stamp(path,Id,issued);
        var coarse=File.GetLastWriteTimeUtc(path);
        Test(!gate.Claim(coarse.AddMilliseconds(16)),"one coarse clock tick before ready refused");
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(1));
        Test(!gate.Claim(ready),"future request refused");
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddSeconds(-60));
        Test(!gate.Claim(ready.AddMinutes(-5)),"expired");
        for (int i=0;i<100;i++) gate.Signal(i%2==0 ? Guard.Session : Guard.Ready);
        string[] transitions=File.ReadAllLines(Path.Combine(folder,"solo-state.txt"));
        Test(transitions.Length==64 && transitions.All(t=>t=="session" || t=="ready"),"bounded fixed diagnostics");
        Stamp(path,Id,issued);
        Test(gate.Claim(File.GetLastWriteTimeUtc(path)) && gate.Valid(),"fresh explicit arm at readiness boundary");
        var second=new SoloPermit(NativePermit.Find(dir,null));
        Test(!second.Claim(ready),"one claim across instances");
        File.WriteAllText(path,"off");
        Test(!gate.Valid(),"revoke");
        var recipe=new Recipe();
        var park=new Sample(true,true,false,null,default,false,false);
        Test(recipe.Advance(park,500)==null && recipe.Phase==Step.Park,"stale input cannot exit");
        Test(recipe.Advance(park with { FreshInput=true, CanExit=false },1000)==null,"unsafe exit gate");
        Test(recipe.Advance(park,20000)==null && recipe.Result=="abort-deadline","deadline");
        recipe=new Recipe();
        var walk=park with { Driver=false, Pose=new Pose(1,new Vec(1.5f,0,0),0,0,false) };
        Test(recipe.Advance(park with {FreshInput=true},500)==ActionKind.Exit,"exit");
        recipe.Advance(walk,600);
        recipe.Advance(walk,1200);
        Test(recipe.ClearPath(new Ground()),"whole path passable");
        Test(!recipe.ClearPath(new Ground{Obstacle=true}),"obstacle along route");
        Test(!recipe.ClearPath(new Ground{Drop=.4f}),"unsafe drop along route");
        Test(!recipe.ClearPath(null),"missing ground provider");
        Test(recipe.Advance(walk,4600)==ActionKind.ReturnHome && recipe.Axes==default,"stuck walker recovery");
        recipe.Advance(park,4700);
        recipe.Advance(park,5500);
        Test(recipe.Result=="recovered","recovery is distinct");
        var home=new Truck(7,1);
        var candidate=new HookSocket(home,1,new Vec(.8f,.5f,1.8f),12);
        var door=walk.Pose.Value.Position;
        Test(Recipe.StandBySocket(door,default,home,new[]{candidate with {CanTake=false}})==null,"busy");
        Test(Recipe.StandBySocket(door,default,home,new[]{candidate with {Truck=new Truck(7,2)}})==null,"foreign");
        Test(Recipe.StandBySocket(door,default,home,new[]{candidate with {World=new Vec(-1,0,0)}})==null,"far side");
        Test(Recipe.StandBySocket(door,default,home,new[]{candidate with {World=new Vec(1,0,5)}})==null,"too far");
        var near=Recipe.StandBySocket(door,default,home,new[]{candidate});
        Test(near.HasValue && near.Value.X>1 && near.Value.Z>1,"same side approach");
        recipe=new Recipe();
        recipe.Advance(park with {FreshInput=true},500);
        recipe.Advance(walk,600);
        recipe.Advance(walk with {Approach=near},1200);
        Test(recipe.Phase==Step.Approach && recipe.ClearPath(new Ground()),"socket route checked");
        recipe.Advance(walk,1250);
        Test(recipe.Axes.Forward>0,"walk to socket");
        Test(recipe.Advance(walk with {Pickup=true},1500)==ActionKind.TakeHook,"pick after approach");
        Test(recipe.Advance(walk,2900)==ActionKind.CancelHook,"cancel even after missing preview");
        recipe.Advance(walk,3300);
        Test(recipe.Phase==Step.Door,"return to door after pickup");
        recipe.Advance(walk,3400);
        Test(recipe.Phase==Step.Outward,"regular trip follows socket");
        recipe=new Recipe();
        recipe.Advance(park with {FreshInput=true},500);
        recipe.Advance(walk,600);
        recipe.Advance(walk with {Approach=near},1200);
        recipe.SkipApproach(1250);
        Test(recipe.Phase==Step.Outward && recipe.Axes==default,"blocked path skipped");
    }

    private enum Route { Normal, Turning, Revoked, MissingView, InvalidView }
    private static void Trial(string dir,Route route)
    {
        var arm=New(dir,out string folder);
        var trial=new SoloTest();
        Test(Live.Set(trial,"permit",arm),"inject synthetic permit only");
        Test(Live.Set(trial,"profile","Player5"),"confirm synthetic slot");
        var depart=new Departure(new SoloPermit(NativePermit.Find(dir,null),true),"Player5");
        Test(Live.Set(trial,"departure",depart),"install supervised departure");
        var runner=OverlandNetworkRunner.Instance.NetworkRunner;
        runner.ActivePlayers=new PlayerRef[]{runner.LocalPlayer};
        var player=new FusionPlayer{ Object=new() };
        player.Object.Player=player;
        OverlandNetworkRunner.Instance.SpawnedCharacters[runner.LocalPlayer]=player.Object;
        using var session=new GameSession(new CrewSettings{Multiplayer=false}, new GameWorld(),
            _=>Application.isFocused && !GameInput.Covered,
            key=>Live.Get(Live.Get(Keyboard.current,key),"isPressed") is true,_=>{});
        var sampledMap=GameInput.CurrentMap;
        session.InputMap=()=>sampledMap.ToString();
        MelonLoader.Melon<CrewMod>.Instance.session=session;
        long now=0;
        using var people=new PeopleCheck();
        using var rigging=new Rigging();
        var evidence=new HashSet<string>();
        var actions=new List<ActionKind>();
        void Report(string id,bool pass,string detail)
        {
            if (pass) evidence.Add(id); else throw new InvalidOperationException(id);
        }
        void Frame()
        {
            now+=40;
            // Production UnityKeys samples this before dispatching seat changes.
            sampledMap=GameInput.CurrentMap;
            session.Tick(now);
            if(!session.Filter(player,NetworkInputData.Standard,now)) throw new Exception("fixture sample");
            session.MotorBound=true;
            if (now==40)
            {
                people.Bind(session,session.Host.Bus,Report);
                rigging.Bind(session,session.Host.Bus,Report);
                session.Host.Bus.On<HillCrew.V1.Input>(i=>{ if(i.Held) actions.Add(i.Kind); });
            }
            people.Tick(now); rigging.Tick(now);
            Live.Set(trial,"poll",0L); // advance pre-arm polling in the synthetic test only
            trial.OnUpdate();
        }
        string Status() => File.ReadAllLines(Path.Combine(folder,"solo-state.txt")).Last();
        Frame(); Frame();
        Test(Status()=="ready" && !arm.Exists,"parked without automatic arm");
        Application.isFocused=false;
        Frame();
        Test(Status()=="focus" && actions.Count==0,"no action out of focus");
        Application.isFocused=true;
        runner.ActivePlayers=new PlayerRef[]{runner.LocalPlayer,new PlayerRef(2)};
        Frame();
        Test(Status()=="peers","another peer refuses arming");
        runner.ActivePlayers=new PlayerRef[]{runner.LocalPlayer};
        GameInput.Covered=true; Frame();
        Test(Status()=="pause","pause gate");
        StateLobbyMenu.IsInLobby=true;
        GameInput.CurrentMap=GameInput.Map.LoadingScreen;
        Frame(); Frame();
        Test(Status()=="pause","a loading screen cannot be armed");
        GameInput.CurrentMap=GameInput.Map.UIWithCameraZoomAndOrbit;
        int keys=InputControlExtensions.Presses;
        Frame(); Frame();
        Test(Status()=="lobby" && !depart.Requested && InputControlExtensions.Presses==keys,"depart is opt in");
        RequestAfterReady(folder,"depart.txt");
        Frame();
        Test(Keyboard.current.enterKey.isPressed && InputControlExtensions.Presses==keys+1,"one focused enter");
        Application.isFocused=false;
        Frame(); Frame();
        Test(!Keyboard.current.enterKey.isPressed && InputControlExtensions.Releases==keys+1,"release on blur");
        Application.isFocused=true; Frame(); Frame();
        Test(InputControlExtensions.Presses==keys+1,"departure cannot rearm");
        StateLobbyMenu.IsInLobby=false;
        GameInput.CurrentMap=GameInput.Map.Driving;
        GameInput.Covered=false;
        Frame(); Frame();
        Test(Status()=="ready" && actions.Count==0,"reacquire after transitions");
        var walker=session.Host.Module<WalkerModule>();
        object original=Live.Get(walker,"input");
        // Supply the same heading update as a moving mouse after the projection's
        // fixed camera has sampled input and before the walker consumes its lease.
        int turns=0;
        using var views=session.Host.Bus.On<ViewInput>(_=>
        {
            if (!ReferenceEquals(Live.Get(walker,"input"),trial)) return;
            if (route==Route.Turning)
            {
                bool eye=turns<24;
                session.Host.Bus.Emit(new LocalView((turns++*17)%360-180,eye,eye));
            }
            if (route==Route.InvalidView)
                session.Host.Bus.Emit(new LocalView(float.NaN,true,true));
        });
        RequestAfterReady(folder,"solo.txt");
        string result=Path.Combine(folder,"solo-result.txt");
        bool lease=false;
        for(int i=0;i<500 && !File.Exists(result);i++)
        {
            // Advance both the physics replay and the recipe by the same 40 ms.
            // Real file creation time remains independent of simulated motion.
            arm.FrameMillis=i*40L;
            Frame();
            if (i==0) Test(arm.Claimed,"fresh solo marker must be claimed on the next frame");
            if (ReferenceEquals(Live.Get(walker,"input"),trial))
            {
                lease=true;
                Test(Live.Get(session,"self") is CrewState { Mode:Mode.Walking },"lease is on-foot only");
                if (route==Route.Revoked) { File.WriteAllText(Path.Combine(folder,"solo.txt"),"off"); Frame(); break; }
                if (route==Route.MissingView)
                {
                    Test(trial.ReadAxes()==default,"no step before a new heading arrives");
                    break;
                }
            }
        }
        Test(File.Exists(result),"terminal result");
        string outcome=File.ReadAllText(result).Trim();
        Console.WriteLine($"Synthetic {route} outcome {outcome}. Actions {string.Join(',',actions)}. Checks {string.Join(',',evidence)}");
        Test(lease && ReferenceEquals(original,Live.Get(walker,"input")),"input restored");
        Test(!Keyboard.current.leftCtrlKey.isPressed && InputControlExtensions.Presses==InputControlExtensions.Releases,
            "all scripted keys released");
        Test(actions.All(a=>a is ActionKind.Exit or ActionKind.Board or ActionKind.ReturnHome or
            ActionKind.TakeHook or ActionKind.CancelHook),"strict action list");
        if (route is Route.Revoked or Route.MissingView or Route.InvalidView)
        {
            Test(outcome=="abort-axes" && !actions.Contains(ActionKind.Board) &&
                !actions.Contains(ActionKind.ReturnHome),"unsafe lease stops without boarding or recovery");
        }
        else
        {
            Test(outcome=="complete" && actions[0]==ActionKind.Exit && actions[^1]==ActionKind.Board,"home by normal boarding");
            if (route==Route.Turning) Test(turns>24,"eye and orbit both changed during motion");
            Test(actions.SequenceEqual(new[]{ActionKind.Exit,ActionKind.TakeHook,ActionKind.CancelHook,ActionKind.Board}),
                "free socket route has one pickup, one cancellation and no recovery");
            foreach (var key in new[]{"people-exit","people-walk","people-return","people-avatar-hand"})
                Test(evidence.Contains(key),"passive " + key);
            Test(evidence.Contains("rig-pickup") && evidence.Contains("rig-cancel"),"matching pickup and cancel");
        }
        trial.OnDeinitializeMelon();
    }

    public static void Main(string[] args)
    {
        var dir=Path.GetFullPath(args.Single());
        Test(typeof(ILiveCheck).Assembly==typeof(GameSession).Assembly &&
            typeof(PeopleCheck).Assembly==typeof(GameSession).Assembly &&
            typeof(Rigging).Assembly==typeof(GameSession).Assembly,"use the runtime assembly's live checks");
        Policy(Path.Combine(dir,"policy"));
        Trial(Path.Combine(dir,"complete"),Route.Normal);
        Trial(Path.Combine(dir,"turning"),Route.Turning);
        Trial(Path.Combine(dir,"interrupt"),Route.Revoked);
        Trial(Path.Combine(dir,"missing-view"),Route.MissingView);
        Trial(Path.Combine(dir,"bad-view"),Route.InvalidView);
        Console.WriteLine($"PASS {count} offline SoloTest assertions");
    }
}
