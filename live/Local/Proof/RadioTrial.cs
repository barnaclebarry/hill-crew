using System;
using System.Collections.Generic;
using System.IO;
using HillCrew.Host;
using HillCrew.Lab;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HillCrew.Local;

// Fixed inputs only in the supervised pair. Observe the local catalog by
// numeric positions alone. Never call a deck, selection or UI action setter.
internal sealed partial class RadioTrial
{
    internal static RadioTrial Current { get; private set; }
    private readonly string dir;
    private readonly bool radio,ignition,convoy;
    private readonly string stockDriver;
    private readonly bool delivery;
    private RadioTrial(string dir,bool radio,bool ignition)
    {
        this.dir = dir;
        this.radio = radio;
        this.ignition = ignition;
        convoy=radio && File.Exists(Path.Combine(dir,"fleet-drive")) &&
            File.Exists(Path.Combine(dir,"fleet")) && File.ReadAllText(Path.Combine(dir,"fleet"))=="4";
        string path=Path.Combine(dir,"stock-ignition");
        if(ignition && File.Exists(path)) stockDriver=File.ReadAllText(path).Trim();
        delivery=ignition && File.Exists(Path.Combine(dir,"ignition-delivery"));
    }
    internal static void Arm(string command)
    {
        string dir = Path.GetDirectoryName(command);
        bool music = File.Exists(Path.Combine(dir,"radio")), engine = File.Exists(Path.Combine(dir,"ignition"));
        if (music || engine) Current = new RadioTrial(dir,music,engine);
        else if (File.Exists(Path.Combine(dir,"wheel-screens"))) Current = ArmScreens(command,dir);
    }
    private bool Armed() => (screenRole!=null ? ScreenArmed() : File.Exists(Path.Combine(dir,engineAction ? "ignition" : "radio"))) && File.Exists(Path.Combine(dir,"live")) &&
        File.Exists(Path.Combine(dir,"watch")) && !File.Exists(Path.Combine(dir,"stop")) && FieldSaves.Selected;
    internal static void Disarm()
    {
        var trial = Current;
        Current = null;
        if (trial == null) return;
        trial.Unsubscribe();
        trial.route?.Dispose();
        foreach (var key in trial.down) key.Release();
    }

    private GameSession session;
    private CrewBus bus;
    private readonly List<IDisposable> listeners = new();
    private void Unsubscribe()
    {
        foreach (var entry in listeners) entry.Dispose();
        listeners.Clear();
        traces.Clear();
    }
    private int receipts;
    private RadioState last;
    private long sampled;
    private CrewState actor;
    private object keyboard;
    private long deadline;
    private readonly Stack<UnityKey> down = new();
    private IEnumerator<string> route;
    private string failure;
    private sealed class WheelFailure : Exception
    {
        public WheelFailure(string reason) : base(reason) { }
    }
    internal bool Busy => route != null;
    internal bool InMenu => radio && Busy && !engineAction && failure == null;
    private bool engineAction;
    private Truck requested,aim;
    private IgnitionAccepted accepted;
    private int switches,requests,accepts;
    private long requestedAt,acceptedAt;
    private int nativeDown,nativeActions,nativeUp;
    private bool performed, cancelled, returned;
    private string binding;
    private int menus, changes;
    private int incomplete;
    private SongTrace selection;

    private static TrialShuffle? InspectShuffle()
    {
        var deck=InGameMusicManager.Instance;
        var order=deck.shuffledTracks;
        if (order==null) return null;
        return TrialShuffle.Inspect(order.Count,deck.shuffledTrackIx,i=>order[i]);
    }

    private static TrialStation ReadDeck() => InspectDeck() is { Valid:true } station
        ? station : throw new WheelFailure("unsettled stock deck");

    private static TrialStation? InspectDeck()
    {
        var deck = InGameMusicManager.Instance;
        int album = deck.CurrentAlbumIndex, track = deck.CurrentTrackNumber, index = deck.currentTrackIx;
        var value = deck.GetCurrentAlbum();
        if (value == null || album < 0 || album >= deck.albums.Count || !Live.Same(value,deck.albums[album]))
            return null;
        return new TrialStation(album,track,index,value.TrackNames.Count,deck.IsMusicOn);
    }

    internal object Sample(GameSession active)
    {
        try
        {
            if (!ReferenceEquals(bus,active.Host.Bus))
            {
                if (Busy) return null;
                Unsubscribe();
                bus = active.Host.Bus;
                session = active;
                selection = null;
                receipts = 0;
                last = default;
                if (radio) listeners.Add(bus.On<RadioState>(item => { last = item; receipts++; }));
                if (ignition)
                {
                    listeners.Add(bus.On<IgnitionRequest>(item =>
                    {
                        requested = item.Truck;
                        requestedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        requests++;
                    }));
                    listeners.Add(bus.On<IgnitionAccepted>(item =>
                    {
                        accepted = item;
                        acceptedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        accepts++;
                        ObserveInputs();
                    }));
                    listeners.Add(bus.On<Frame>(_=>ObserveInputs()));
                }
            }
            sampled = Environment.TickCount64;
            if (!radio) return null;
            var choice = last.Value;
            var position=InspectDeck();
            if (position is not { Valid:true } current)
                return new {error=nameof(WheelFailure),partial=position,incomplete,selection,
                    menus,binding,performed,changes,cancelled,returned,busy=Busy};
            return new
            {
                deck=current, receipts, sequenceSeen=last.Sequence, player=last.Player, snapshot=last.Snapshot,
                truck=choice.Truck.NetworkId, incarnation=choice.Truck.Generation, album=choice.Album,
                track=choice.Track, playing=choice.Playing, restart=choice.Restart,
                menus, binding, performed, changes, cancelled, returned, incomplete, busy=Busy, selection
            };
        }
        catch (Exception ex) { return new {error=ex.GetBaseException().GetType().Name}; }
    }

    private Truck Panel => (bus?.GetService(typeof(IVehicleActions)) as IVehicleActions)?.IgnitionTruck ?? default;

    // Diagnostic only. A short input pulse can be between the ordinary
    // field snapshots. Gaps and missed ticks must stay visible; a sampled
    // button is never a substitute for two settled engine observations.
    private readonly Dictionary<uint,MotorTrace> traces=new();
    private void ObserveInputs()
    {
        if(Environment.TickCount64-sampled>350 || session?.Host?.Bus!=bus) return;
        foreach(var entry in traces.Values) entry.Observe(session);
    }

    private sealed class MotorTrace
    {
        private readonly uint id;
        private readonly FusionPlayer player;
        private readonly CarIgnition engine;
        private readonly NetworkedVehicleStatus status;
        private readonly VehicleInput input;
        private readonly int capacity;
        private readonly Queue<object> changes=new();
        private int samples,edges,gap,last;
        private string issue;
        private (bool held,bool pending,bool current,bool confirmed,bool started,bool motor) prior;
        public MotorTrace(FusionPlayer player,CarIgnition engine,NetworkedVehicleStatus status,bool delivery)
        {
            this.player=player;
            this.engine=engine;
            this.status=status;
            id=player.Object.Id.Raw;
            capacity=delivery ? 16 : 5;
            input=(Live.VehicleWinch(player.vehicleBase) as VehicleWinchSystem)?.vehicleInput;
        }
        public bool Matches(FusionPlayer p,CarIgnition e,NetworkedVehicleStatus s) =>
            Live.Same(player,p) && Live.Same(engine,e) && Live.Same(status,s);
        public object Data => new { samples, edges, gap, last, issue, changes=changes.ToArray() };
        public void Observe(GameSession active)
        {
            if(issue!=null) return;
            try
            {
                var obj=player==null ? null : player.Object;
                if(obj==null || !obj.IsValid || obj.Id.Raw!=id || !Live.Same(obj.Runner,active.Runner) ||
                    obj.Runner.IsResimulation || engine==null || !Live.Same(engine.Object,obj) ||
                    status==null || input==null || !Live.Same(input.Object,obj)) return;
                const int button=(int)NetworkInputData.VehicleButtons.Ignition;
                bool local=obj.HasInputAuthority;
                bool held=local && GameInput.PlayerInputActions.m_Driving_Ignition.IsPressed();
                bool pending=local && input.buttons.IsSet(button);
                bool current=player.CurrentFrameInput.Buttons.IsSet(button);
                bool confirmed=player.lastConfirmedInput.Buttons.IsSet(button);
                bool started=engine.IsEngineStarted, motor=status.EngineRunning;
                int tick=obj.Runner.Tick.Raw;
                if(samples>0) gap=Math.Max(gap,tick-last);
                ++samples;
                last=tick;
                var next=(held,pending,current,confirmed,started,motor);
                if(samples>1 && prior==next) return;
                prior=next;
                if(changes.Count==capacity) changes.Dequeue();
                changes.Enqueue(new { edge=++edges,tick,atMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    held,pending,current,confirmed,started,motor,rpm=status.EngineRpm });
            }
            catch(Exception ex) { issue=ex.GetBaseException().GetType().Name; }
        }
    }

    private static object PhysicsReadback(FusionPlayer player)
    {
        var kit=Live.Component(player.vehicleBase,typeof(Il2CppVehiclePhysics.VPVehicleToolkit))
            as Il2CppVehiclePhysics.VPVehicleToolkit;
        return kit==null ? null : new { started=kit.isEngineStarted,cranking=kit.isEngineStarting,
            rpm=kit.engineRpm,stalled=kit.hasEngineStalled };
    }

    internal object Ignition(GameSession active,IReadOnlyList<FusionPlayer> players)
    {
        if (!ignition || !ReferenceEquals(active.Host.Bus,bus)) return null;
        try
        {
            var cars = new List<object>();
            foreach (var player in players)
            {
                var obj = player?.Object;
                if (obj == null || !obj.IsValid || !Live.Same(obj.Runner,active.Runner)) continue;
                var engine = Live.Component(player.vehicleBase,typeof(CarIgnition)) as CarIgnition ??
                    Live.Component(obj,typeof(CarIgnition)) as CarIgnition;
                if (engine == null || !Live.Same(obj,engine.Object)) continue;
                var status=Live.Component(player.vehicleBase,typeof(NetworkedVehicleStatus)) as NetworkedVehicleStatus ??
                    Live.Component(obj,typeof(NetworkedVehicleStatus)) as NetworkedVehicleStatus;
                if(!traces.TryGetValue(obj.Id.Raw,out var trace) || !trace.Matches(player,engine,status))
                {
                    if(traces.Count>=2 && trace==null) traces.Clear();
                    traces[obj.Id.Raw]=trace=new MotorTrace(player,engine,status,delivery);
                }
                cars.Add(new { id=obj.Id.Raw, owner=obj.InputAuthority.RawEncoded, local=obj.HasInputAuthority,
                    observation=trace.Data, display=active.EngineReadback(obj.Id.Raw),
                    physics=delivery ? PhysicsReadback(player) : null,
                    server=obj.HasStateAuthority, motor=status?.EngineRunning, rpm=status?.EngineRpm,
                    gas=status?.ThrottleValue, gear=status?.GearboxGear,
                    running=(bool)engine.EngineRunning, started=engine.IsEngineStarted, cranking=engine.IsEngineStarting,
                    blocked=(bool)engine.EngineStartBlocked });
            }
            var action=GameInput.PlayerInputActions.m_Driving_Ignition;
            return new { cars, panel=Panel, requests, requested, accepts, accepted, switches, busy=Busy,
                delivery,requestedAt,acceptedAt,
                stock=stockDriver!=null,nativeDown,nativeActions,nativeUp,
                bound=StockExercise.Binding(action),held=action?.IsPressed() };
        }
        catch (Exception ex) { return new {error=ex.GetBaseException().GetType().Name}; }
    }

    private bool CurrentActor() =>
        Armed() && session?.Host?.Bus == bus && Environment.TickCount64-sampled <= 350 &&
        Live.Get(session.Runner,"IsRunning") is true && Live.Get(session.Runner,"IsResimulation") is false &&
        Live.Get(session,"self") is CrewState now && now.Player == actor.Player && now.Home == actor.Home &&
        now.Current == actor.Current && now.Seat == actor.Seat && now.Mode == actor.Mode &&
        Live.Same(keyboard,UnityKey.Keyboard);

    internal bool Begin(bool engine)
    {
        if (screenRole != null || Busy || failure != null || session == null || Live.Get(session,"self") is not CrewState state ||
            session.Paused || session.Picker.Open || StockExercise.Top<StateGame>() == null) return false;
        engineAction = engine;
        if (engine)
        {
            if (!ignition) return false;
            if(delivery && (stockDriver!=null || !File.Exists(Path.Combine(dir,"ignition-delivery")))) return false;
            if(stockDriver!=null)
            {
                if(state.Mode!=Mode.Driving || state.Current!=state.Home || state.Seat!=0 ||
                    state.Current.Generation==0 || nativeDown>=2 || nativeUp!=nativeDown || nativeActions!=nativeDown ||
                    !StockDriverReady()) return false;
            }
            else if (state.Mode != Mode.Walking || switches >= 2 || requests != switches ||
                (aim=Panel).Generation == 0 || aim == state.Home || switches > 0 && requested != aim) return false;
        }
        else if (!radio || state.Mode != Mode.Riding || state.Current.Generation == 0 || state.Current == state.Home ||
            returned) return false;
        keyboard = UnityKey.Keyboard;
        actor = state;
        if (!CurrentActor()) return false;
        deadline = Environment.TickCount64+4800;
        route = (engine ? (stockDriver==null ? ToggleIgnition() : DriverKey()) : Run()).GetEnumerator();
        return true;
    }

    // One queued keyboard change per update. Even a failure releases each
    // pending key separately, since each Unity event copies the entire device.
    internal bool Step(bool allowed,Action<string> log)
    {
        if (failure == null)
        {
            try
            {
                if (!allowed || Environment.TickCount64 > deadline || !CurrentActor()) failure = "guard";
                else if (route.MoveNext()) return false;
            }
            catch (WheelFailure blocked) { failure = blocked.Message; }
            catch (Exception ex) { failure = ex.GetBaseException().GetType().Name; }
        }
        if (down.Count != 0) { down.Pop().Release(); return false; }
        log("check " + (screenRole!=null ? "wheel-screens " : engineAction ? "ignition-wheel " : "radio-wheel ") +
            (failure == null ? "released" : "cancelled " + failure + " at " + route.Current));
        route.Dispose();
        route = null;
        // The final invalid frame can fall between two journal samples.
        if (failure!=null && !engineAction && screenRole==null && selection!=null)
            log("radio selection " + System.Text.Json.JsonSerializer.Serialize(selection));
        return true;
    }

    private void Press(UnityKey key)
    {
        key.Press();
        down.Push(key);
    }
    private UnityKey Release()
    {
        var key = down.Pop();
        key.Release();
        return key;
    }

    private IEnumerable<string> Wheel(WheelItem item,bool linger=false)
    {
        var q = new UnityKey(keyboard,"qKey");
        var cancel = new UnityKey(keyboard,"xKey");
        var arrows = new[] {new UnityKey(keyboard,"upArrowKey"),new UnityKey(keyboard,"rightArrowKey"),
            new UnityKey(keyboard,"downArrowKey"),new UnityKey(keyboard,"leftArrowKey")};
        Press(q);
        while (!q.Down || session.Picker.Page != PickerPage.Radial) yield return "opening wheel";
        var picker = session.Picker;
        int octant = -1;
        for (int i=0;i<picker.Order.Count;i++) if (picker.Order[i] == item) octant=i;
        if (octant < 0 || picker.Order.Count != 8) throw new WheelFailure("layout");
        if (picker.Sector != WheelItem.Neutral) throw new WheelFailure("non-neutral open");
        if (Live.Call(session,"WheelAvailable",item) is not true) throw new WheelFailure("unavailable");
        // The Q event can reach Update before the first RenderView. Keep the
        // neutral frame until that opening is actually observed on screen.
        long openBy=Environment.TickCount64+450;
        while (!NavigationTrial.Observed(session,WheelItem.Neutral))
        {
            if (!q.Down || picker.Page!=PickerPage.Radial || picker.Sector!=WheelItem.Neutral ||
                Environment.TickCount64>openBy) throw new WheelFailure("neutral unobserved");
            yield return "neutral frame";
        }
        if (Live.Get(session,"StockWheelVisible") is not true)
            throw new WheelFailure("missing surface "+(Live.Get(Live.Get(session,"installed"),"SurfaceIssue")??"unbound"));
        if (linger)
            foreach (var phase in ReadWheel(q,cancel,WheelItem.Neutral)) yield return phase;
        // Installed wheel order is measured clockwise from up. A diagonal
        // requires two arrow downs. Aim stays selected on arrow key-up.
        for (int i=0;i<=octant%2;i++)
        {
            var arrow = arrows[(octant/2+i)%4];
            Press(arrow);
            do { yield return "arrow"; } while (!arrow.Down);
        }
        // Q-up is a commit, even when the observation failed. Cancel first
        // while the same supervised wheel is still open, then drain the keys.
        long paintBy=Environment.TickCount64+900;
        while (picker.Sector != item || !NavigationTrial.Observed(session,item))
        {
            if (Environment.TickCount64>paintBy)
            {
                if (q.Down && picker.Page==PickerPage.Radial && !session.Paused &&
                    StockExercise.Top<StateGame>()!=null && session.Control(LocalButton.Cancel)=="X")
                {
                    Press(cancel);
                    do { yield return "cancel highlight"; } while (!cancel.Down);
                }
                throw new WheelFailure("highlight unobserved");
            }
            yield return "highlight";
        }
        if (linger)
            foreach (var phase in ReadWheel(q,cancel,item)) yield return phase;
        while (down.Count > 1)
        {
            var arrow = Release();
            do { yield return "arrow up"; } while (!arrow.Up);
        }
        if (!q.Down || picker.Sector != item) throw new WheelFailure("selection changed");
        if (Live.Call(session,"WheelAvailable",item) is not true || StockExercise.Top<StateGame>() == null)
            throw new WheelFailure("state changed");
        if (engineAction && Panel != aim) throw new WheelFailure("panel changed");
        Release();
        do { yield return "wheel up"; } while (!q.Up || picker.Open);
    }

    private IEnumerable<string> ToggleIgnition()
    {
        foreach (var name in Wheel(WheelItem.Ignition)) yield return name;
        if (requests != switches+1 || requested != aim || session.Paused ||
            StockExercise.Top<StateGame>() == null) throw new InvalidOperationException();
        switches++;
    }

    // Separate experiment on the same paired approach. No mod request and
    // no direct vehicle method. Only the independently observed stock I key.
    private bool StockDriverReady() => ignition && stockDriver==(bus.Current.IsHost ? "Host" : "Guest") &&
        File.Exists(Path.Combine(dir,"stock-ignition")) &&
        File.ReadAllText(Path.Combine(dir,"stock-ignition")).Trim()==stockDriver &&
        StockExercise.Top<StateGame>()!=null && !session.Paused && !session.Picker.Open &&
        GameInput.IsMapActive(GameInput.Map.Driving) && requests==0 && accepts==0 && switches==0;

    private IEnumerable<string> DriverKey()
    {
        var actions=GameInput.PlayerInputActions;
        var action=actions.m_Driving_Ignition;
        if(!StockDriverReady() || StockExercise.Binding(action)!="iKey" || action.IsPressed())
            throw new WheelFailure("stock ignition unavailable");
        foreach(var property in typeof(PlayerInputActions).GetProperties())
        {
            if(!property.Name.StartsWith("m_",StringComparison.Ordinal) || property.PropertyType!=typeof(InputAction) ||
                property.GetIndexParameters().Length!=0 || property.GetValue(actions) is not InputAction other ||
                !other.enabled || Live.Same(action,other)) continue;
            var controls=other.controls;
            for(int i=0;i<controls.Count;i++)
                if(Live.Same(controls[i],Live.Get(keyboard,"iKey"))) throw new WheelFailure("stock key conflict");
        }
        var key=new UnityKey(keyboard,"iKey");
        Press(key);
        do { yield return "driver ignition down"; } while(!key.Down);
        if(!action.IsPressed() || !StockDriverReady()) throw new WheelFailure("stock key not received");
        ++nativeDown;
        long releaseBy=Environment.TickCount64+130;
        while(true)
        {
            if(action.WasPerformedThisFrame()) ++nativeActions;
            if(!StockDriverReady() || StockExercise.Binding(action)!="iKey")
                throw new WheelFailure("stock input changed");
            if(Environment.TickCount64>=releaseBy) break;
            yield return "driver ignition held";
        }
        Release();
        do { yield return "driver ignition up"; } while(!key.Up);
        if(action.WasPerformedThisFrame()) ++nativeActions;
        if(!StockDriverReady() || action.IsPressed() || nativeActions!=nativeDown)
            throw new WheelFailure("stock press not performed exactly once");
        ++nativeUp;
    }

    private static bool Music(StateMusicMenu menu) => Live.Same(menu,StockExercise.Top<StateMusicMenu>()) &&
        menu.contextMusicMenu != null && GameInput.IsMapActive(GameInput.Map.MusicMenu);

    private IEnumerable<string> Run()
    {
        var initial = ReadDeck();
        foreach (var name in Wheel(WheelItem.Music)) yield return name;
        StateMusicMenu menu;
        while ((menu = StockExercise.Top<StateMusicMenu>()) == null || !Music(menu)) yield return "music menu";
        menus++;
        var input = GameInput.PlayerInputActions;
        var song = input.m_MusicMenu_SelectSong;
        // The menu binds its stick after it has observed neutral input.
        long ready = Environment.TickCount64+250;
        while (!song.enabled || menu.isChangingSongs || Environment.TickCount64 < ready) yield return "arming song";
        binding = StockExercise.Binding(song);
        if (!Music(menu) || !session.Paused || binding == null || initial.count < 2 || ReadDeck() != initial)
            throw new InvalidOperationException();
        var choose = new UnityKey(keyboard,binding);
        selection=new SongTrace(initial,Environment.TickCount64,InspectShuffle);
        Press(choose);
        do { yield return "song press"; } while (!choose.Down);
        performed = Music(menu) && song.enabled && song.WasPerformedThisFrame();
        Release();
        do { yield return "song up"; } while (!choose.Up);
        if (!performed) throw new WheelFailure("native song action missing");
        var observed=new SongWindow(initial,Environment.TickCount64,convoy);
        while (true)
        {
            if (!Music(menu) || !session.Paused) throw new WheelFailure("music menu lost");
            bool changing=menu.isChangingSongs;
            bool settled;
            try { settled=selection.Read(observed,changing ? null : InspectDeck(),changing,Environment.TickCount64); }
            catch (InvalidOperationException ex) { throw new WheelFailure(ex.Message); }
            incomplete=observed.Incomplete;
            if (settled && input.m_MusicMenu_Cancel.enabled) break;
            yield return "confirming selection";
        }
        var picked=observed.Selected.Value;
        changes++;
        var cancel = new UnityKey(keyboard,StockExercise.Binding(input.m_MusicMenu_Cancel) ??
            throw new MissingMemberException());
        Press(cancel);
        do { yield return "cancel"; } while (!cancel.Down);
        Release();
        do { yield return "cancel up"; } while (!cancel.Up);
        cancelled = true;
        while (StockExercise.Top<StateGame>() == null || session.Paused ||
            GameInput.IsMapActive(GameInput.Map.MusicMenu)) yield return "resume";
        if (ReadDeck() != picked || session.Picker.Open) throw new InvalidOperationException();
        returned = true;
    }
}
