using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using HillCrew.Challenges;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using MelonLoader;

namespace HillCrew.Local;

// Opt-in, read-only. Observe the installed game's own mission calls and
// separately observe what the seated passenger actually receives and displays.
internal static class ChallengeTrial
{
    private const int Limit = 512;
    private static readonly ConditionalWeakTable<CrewBus, Listener> listening = new();
    private static Action<string> write,departures;
    private static string run, role;
    private static int count, thread;

    internal static void Watch(HarmonyLib.Harmony harmony, Action<string> append, bool finish=false,
        Action<string> archive=null)
    {
        if (write != null || count != 0 || append == null) return;
        run = Environment.GetEnvironmentVariable("HILL_FIELD_RUN");
        role = Environment.GetEnvironmentVariable("HILL_FIELD_ROLE");
        if (!Guid.TryParseExact(run,"N",out _) || role is not ("Host" or "Guest")) return;
        thread = Environment.CurrentManagedThreadId;
        write = append;
        departures=archive;
        Observe(typeof(ChallengeTrail),"OnReached",nameof(Reached));
        Observe(typeof(ChallengeTrail),"ActivateWaypoint",nameof(Waypoint));
        Observe(typeof(ChallengeTrail),"ResetTrail",nameof(ResetTrail));
        Observe(typeof(MissionPointOfInterest),"InvokeMissionStarted",nameof(Started));
        Observe(typeof(MissionPointOfInterest),"InvokeMissionCheckpointReached",nameof(Checkpoint));
        Observe(typeof(MissionPointOfInterest),"InvokeMissionAbandoned",nameof(Abandoned));
        Observe(typeof(MissionPointOfInterest),"InvokeMissionCompleted",nameof(Completed));
        Observe(typeof(PointOfInterest),"CompleteObjective",nameof(Objective));
        if (finish) Observe(typeof(GameSession).Assembly.GetType("HillCrew.Host.UnityOverlay"),"Write",nameof(Painted));
        Row("watch",null);

        void Observe(Type type,string name,string handler)
        {
            try
            {
                if (type==null) throw new MissingMethodException();
                var method=AccessTools.DeclaredMethod(type,name) ?? throw new MissingMethodException();
                harmony.Patch(method,postfix:new HarmonyMethod(typeof(ChallengeTrial),handler));
            }
            catch (Exception) { Row("unsupported",new { method=name }); }
        }
    }

    private static bool Enabled => write != null && Environment.CurrentManagedThreadId == thread;
    internal static void Departures(object data)
    {
        if (!Enabled || departures==null) return;
        var send=departures;
        departures=null;
        try {send(JsonSerializer.Serialize(new {run,role,pid=Environment.ProcessId,data}));}
        catch(Exception) {Row("fault",new {action="departures"});}
    }
    private static void Row(string action,object data)
    {
        if (!Enabled || count >= Limit) return;
        try
        {
            if (++count == Limit) { action="truncated"; data=null; }
            var runner=action is "watch" or "unsupported" or "fault" or "truncated"
                ? null : OverlandNetworkRunner.Instance?.NetworkRunner;
            int me=0, tick=0;
            if (runner!=null && runner.IsRunning) { me=runner.LocalPlayer.RawEncoded; tick=runner.Tick.Raw; }
            write(JsonSerializer.Serialize(new
            {
                run,role,pid=Environment.ProcessId,sequence=count,me,tick,
                atMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),action,data
            }));
            if (count==Limit) write=null;
        }
        catch (Exception) { write=null; }
    }

    private static void Reached(ChallengeTrail __instance) => Native(__instance,"reached");
    private static void Waypoint(ChallengeTrail __instance) => Native(__instance,"activate");
    private static void ResetTrail(ChallengeTrail __instance,bool __0) => Native(__instance,"reset",__0);
    private static void Started(MissionPointOfInterest __0,bool __1) => Native(__0,"start",__1);
    private static void Checkpoint(MissionPointOfInterest __0) => Native(__0,"checkpoint");
    private static void Abandoned(MissionPointOfInterest __0) => Native(__0,"abandon");
    private static void Completed(MissionPointOfInterest __0,bool __1) => Native(__0,"finish",__1);
    private static void Objective(PointOfInterest __instance) => Native(__instance,"objective");

    // Managed Hill Crew label only. Write returns after GUI.Label succeeds.
    // Check the two exact layouts without recording text or reading pixels.
    private static void Painted(string __1)
    {
        const string full="Driver finished   /   Rode from start   /   Session +1   /   Game rewards separate";
        const string compact="Driver finished / Rode from start / Session +1 / Game rewards separate";
        if (!Enabled || (__1!=full && __1!=compact)) return;
        try
        {
            if (Live.Get(Melon<CrewMod>.Instance,"session") is not GameSession active ||
                active.Host?.Bus is not CrewBus bus || !listening.TryGetValue(bus,out var listener) ||
                bus.GetService(typeof(ChallengeModule)) is not ChallengeModule module ||
                module.CurrentPassengerFinish is not { } result || result.Player!=bus.Current.Me ||
                module.Caption!=full) return;
            listener.NotePaint(result.Result.Sequence,bus.Current.NowMs);
        }
        catch (Exception) { Row("fault",new {action="finish-label"}); }
    }

    private static void Native(object candidate,string action,bool? flag=null)
    {
        if (!Enabled) return;
        try
        {
            if (Live.Project(candidate,typeof(ChallengeTrail)) is not ChallengeTrail target || target==null) return;
            object crossing=null;
            if(action is "activate" or "reached" or "start" or "checkpoint")
            {
                var runner=OverlandNetworkRunner.Instance?.NetworkRunner;
                if(runner!=null && runner.IsRunning) crossing=TrailPilot.Witness(target,action,runner.Tick.Raw);
            }
            var data=target.objectiveData;
            Row(action,new
            {
                trail=target.DataId, initialized=target.IsInitialized, active=Live.Same(target,ChallengeTrail.ActiveTrail),
                index0=target.currentActiveWaypointIx, count=target.waypoints?.Count, flag,
                inside=target.confirmedInside, overlap=target.overlapCount,crossing,
                objectiveActive=data?.IsActive, completed=data?.Completed, interactions=data?.InteractionCount
            });
        }
        catch (Exception) { Row("fault",new { action }); }
    }

    private static object Notice(int driver,TrailSignal value) => new
    {
        driver, truck=value.Truck.NetworkId, generation=value.Truck.Generation, trail=value.Trail,
        attempt=value.Attempt, step=value.Step.ToString(), index=value.Index,
        count=value.Count, elapsedMs=value.ElapsedMs
    };

    private sealed class Listener
    {
        internal TrailState? last;
        internal readonly TrailSurvey survey=new();
        internal bool member;
        internal int seat=-1;
        internal uint first,firstSequence;
        internal int firstIndex;
        internal uint checkpoint;
        private TrailState? start;
        private int startSeat;
        private Truck home;
        private long observedAt,peakGap;
        private int frames;
        private uint painted;
        private long firstPaint,lastPaint,paintGap;
        private int paints;

        internal void NotePaint(uint sequence,long now)
        {
            if (sequence!=painted)
            {
                painted=sequence;
                firstPaint=lastPaint=now;
                paints=1;
                paintGap=0;
            }
            else if (now>lastPaint)
            {
                paintGap=Math.Max(paintGap,now-lastPaint);
                lastPaint=now;
                paints++;
            }
        }

        // The 1 Hz updates stay out of the short journal. Independently
        // account for their continuity here, including any lost seat.
        internal object Session(CrewBus bus,ChallengeModule module,CrewState actor,TrailState? state,bool participating)
        {
            if(!participating || actor.Mode!=Mode.Riding || actor.Seat is <1 or >3 ||
                state is not TrailState {Snapshot:false} current) start=null;
            else if(current!=last && current.Value.Step is TrailStep.Start or TrailStep.Restart)
            {
                start=current;
                startSeat=actor.Seat;
                home=actor.Home;
                observedAt=bus.Current.NowMs;
                peakGap=0;
                frames=1;
            }
            else if(start is TrailState prior)
            {
                if(actor.Seat!=startSeat || actor.Home!=home || prior.Driver!=current.Driver ||
                    prior.Value.Truck!=actor.Current || prior.Value.Trail!=current.Value.Trail ||
                    prior.Value.Attempt!=current.Value.Attempt || bus.Current.NowMs<observedAt) start=null;
                else if(current!=last)
                {
                    peakGap=Math.Max(peakGap,bus.Current.NowMs-observedAt);
                    observedAt=bus.Current.NowMs;
                    frames++;
                }
            }
            var counted=module.CurrentPassengerFinish;
            var saved=module.LastPassengerFinish;
            bool retained=state==null && actor.Mode==Mode.Riding && saved is { } entry &&
                entry.Player==actor.Player && entry.Seat==actor.Seat && entry.Home==actor.Home &&
                entry.Result.Sequence==painted && entry.Result.Value.Truck==actor.Current &&
                module.SessionCaption==$"Passenger finishes this session   /   {module.PassengerFinishes}   /   Game rewards separate";
            return new
            {
                count=module.PassengerFinishes, home=actor.Home.NetworkId, generation=actor.Home.Generation,
                banner=new {sequence=painted,paints,ms=lastPaint-firstPaint,maxGapMs=paintGap,retained},
                first=start?.Sequence, updates=frames, peakGapMs=peakGap,
                counted=counted.HasValue, player=counted?.Player, seat=counted?.Seat, origin=counted?.StartSequence,
                checkpoint=counted?.CheckpointSequence, finish=counted?.Result.Sequence
            };
        }
        internal Listener(CrewBus bus)
        {
            // The bus owns the callback and clears it on session teardown.
            bus.On<TrailSignal>(value =>
            {
                if (Enabled && value.Step!=TrailStep.Progress)
                {
                    Row("source",Notice(bus.Current.Me,value));
                    TrailPilot.Heard(value);
                }
            });
        }
    }

    internal static object Sample(GameSession active)
    {
        if (!Enabled) return null;
        try
        {
            var bus=active?.Host?.Bus;
            if (bus?.GetService(typeof(ChallengeModule)) is not ChallengeModule module ||
                Live.Get(active,"self") is not CrewState actor || actor.Player!=bus.Current.Me) return null;
            if (!listening.TryGetValue(bus,out var listener))
            {
                listener=new Listener(bus);
                listening.Add(bus,listener);
            }
            var state=module.Visible;
            bool member=state.HasValue && module.Participating(actor.Current,actor.Player);
            if (member && module.Watching && module.Caption.Length!=0 && actor.Mode==Mode.Riding &&
                state is TrailState notice && !notice.Snapshot)
            {
                if (notice.Value.Step==TrailStep.Start && listener.first==0)
                {
                    listener.first=notice.Value.Attempt;
                    listener.firstIndex=notice.Value.Index;
                    listener.firstSequence=notice.Sequence;
                }
                if (notice.Value.Step==TrailStep.Waypoint && listener.first!=0 &&
                    notice.Value.Attempt==listener.first && notice.Value.Index>listener.firstIndex &&
                    notice.Sequence>listener.firstSequence) listener.checkpoint=notice.Sequence;
            }
            var sample=new
            {
                watching=module.Watching, mode=actor.Mode.ToString(), seat=actor.Seat, member,
                session=listener.Session(bus,module,actor,state,member),
                listener.first, listener.firstSequence, listener.firstIndex, listener.checkpoint,
                truck=actor.Current.NetworkId, generation=actor.Current.Generation, caption=module.Caption.Length!=0,
                sequence=state?.Sequence, snapshot=state?.Snapshot,
                survey=listener.survey.Sample(bus,actor), contact=listener.survey.Contact(bus,actor),
                pilot=TrailPilot.Sample(),
                notice=state is TrailState observed ? Notice(observed.Driver,observed.Value) : null
            };
            if (state!=listener.last || actor.Seat!=listener.seat || member!=listener.member)
            {
                // Keep 1 Hz refreshes in the frame sample, not in the event file.
                if (state?.Value.Step!=TrailStep.Progress || !listener.last.HasValue ||
                    state?.Value.Attempt!=listener.last?.Value.Attempt ||
                    actor.Seat!=listener.seat || member!=listener.member) Row("panel",sample);
                listener.last=state;
                listener.member=member;
                listener.seat=actor.Seat;
            }
            return sample;
        }
        catch (Exception) { Row("fault",new { action="sample" }); return null; }
    }
}
