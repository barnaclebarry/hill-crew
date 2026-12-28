using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Challenges;

// Mirrors stock trail events to occupants. Passenger finishes belong to
// this local session only. The game controls progression and rewards.
public sealed partial class ChallengeModule : IDisposable
{
    private sealed class Attempt
    {
        internal TrailState Last;
        internal long Seen;
        internal bool Retired;
        internal bool Counted;
        internal Truck TerminalViewer;
        internal Ride Candidate;
        internal readonly Dictionary<int,Truck> Participants=new();
    }

    private readonly ICrew crew;
    private readonly List<IDisposable> subscriptions=new();
    private readonly Dictionary<int,CrewState> actors=new();
    private readonly Dictionary<Truck,int> owners=new();
    private readonly Dictionary<Truck,Attempt> attempts=new();
    private readonly NativeTrail stock;
    public int ObservedFinishes { get; private set; }
    public bool Watching => stock.Watching;

    public ChallengeModule(ICrew crew)
    {
        this.crew=crew;
        stock=new NativeTrail(crew,LocalDriver);
        subscriptions.Add(crew.On<TruckView>(Vehicle));
        subscriptions.Add(crew.On<CrewState>(Moved));
        subscriptions.Add(crew.On<TruckLost>(lost=>Lost(lost.Truck)));
        subscriptions.Add(crew.On<MemberLeft>(left=>
        {
            if(actors.TryGetValue(left.Player,out var state) && state.Home==left.Home)
            {
                Leave(state);
                actors.Remove(left.Player);
            }
            if(!owners.TryGetValue(left.Home,out int owner) || owner==left.Player) Lost(left.Home);
        }));
        subscriptions.Add(crew.On<TrailState>(Receive));
        subscriptions.Add(crew.On<Frame>(stock.Tick));
        subscriptions.Add(crew.On<Reset>(_=>Clear()));
    }

    private void Vehicle(TruckView view)
    {
        if(owners.TryGetValue(view.Truck,out int old) && old==view.Driver) return;
        // A replacement can be observed before the prior vehicle's removal.
        // Seat zero and the network object must both name the same generation.
        if(view.Driver<=0 || view.Truck.NetworkId==0 || view.Truck.Generation==0) return;
        foreach(var entry in new List<KeyValuePair<Truck,int>>(owners))
            if(entry.Key.NetworkId==view.Truck.NetworkId || entry.Value==view.Driver) Lost(entry.Key);
        owners[view.Truck]=view.Driver;
    }

    private bool Driver(int player,Truck truck) =>
        owners.TryGetValue(truck,out var owner) && owner==player &&
        actors.TryGetValue(player,out var state) && state.Mode==Mode.Driving && state.Seat==0 &&
        state.Current==truck && state.Home==truck;

    private Truck? LocalDriver()
    {
        int me=crew.Current.Me;
        return actors.TryGetValue(me,out var actor) && Driver(me,actor.Current) ? actor.Current : null;
    }

    private void Moved(CrewState next)
    {
        if(actors.TryGetValue(next.Player,out var prior) &&
            (next.Mode!=prior.Mode || next.Home!=prior.Home || next.Current!=prior.Current || next.Seat!=prior.Seat))
            Leave(prior);
        actors[next.Player]=next;
    }

    private void Leave(CrewState state)
    {
        if(state.Mode==Mode.Driving && state.Player==crew.Current.Me) stock.Cancel();
        if(!attempts.TryGetValue(state.Current,out var attempt)) return;
        attempt.Participants.Remove(state.Player);
        if(state.Player==crew.Current.Me)
        {
            attempt.TerminalViewer=default;
            attempt.Candidate=null;
        }
        if(state.Mode==Mode.Driving && state.Player==attempt.Last.Driver)
        {
            attempt.Retired=true;
            attempt.Participants.Clear();
        }
    }

    private void Lost(Truck truck)
    {
        if(LocalDriver()==truck) stock.Cancel();
        owners.Remove(truck);
        attempts.Remove(truck);
        foreach(var attempt in attempts.Values)
            foreach(var state in actors.Values)
                if(state.Home==truck) attempt.Participants.Remove(state.Player);
    }

    private static bool Terminal(TrailStep step) => step is TrailStep.Abandon or TrailStep.Finish;
    private static bool Newer(uint next,uint previous) => unchecked((int)(next-previous))>0;
    private void Receive(TrailState state)
    {
        var value=state.Value;
        if(state.Driver<=0 || state.Sequence==0 || value.Truck.Generation==0 || value.Truck.NetworkId==0 ||
            value.Trail==0 || value.Attempt==0 || value.Step is <TrailStep.Start or >TrailStep.Progress ||
            value.Count is <1 or >4096 || value.Index<0 || value.Index>value.Count ||
            value.ElapsedMs is <0 or >86400000 || !Driver(state.Driver,value.Truck)) return;
        bool start=value.Step is TrailStep.Start or TrailStep.Restart;
        attempts.TryGetValue(value.Truck,out var run);
        if(run!=null && !Newer(state.Sequence,run.Last.Sequence)) return;
        if(run==null || run.Last.Value.Attempt!=value.Attempt)
        {
            if((run!=null && !Newer(value.Attempt,run.Last.Value.Attempt)) || Terminal(value.Step)) return;
            run=new Attempt();
            attempts[value.Truck]=run;
            // Only the original start establishes participation. Missing a
            // start, reconnecting, or boarding later gives spectator updates.
            if(start && !state.Snapshot)
            {
                foreach(var actor in actors.Values)
                    if(actor.Current==value.Truck && actor.Home.Generation!=0 &&
                        (actor.Player==state.Driver || actor.Mode==Mode.Riding && actor.Seat>0))
                        run.Participants[actor.Player]=actor.Home;
                StartRide(run,state);
            }
        }
        else
        {
            var prior=run.Last.Value;
            if(run.Retired || start || run.Last.Driver!=state.Driver || prior.Trail!=value.Trail ||
                prior.Count!=value.Count || value.ElapsedMs<prior.ElapsedMs || value.Index<prior.Index ||
                value.Step==TrailStep.Waypoint && value.Index==prior.Index ||
                value.Step==TrailStep.Progress && value.ElapsedMs==prior.ElapsedMs ||
                Terminal(prior.Step) || state.Snapshot && Terminal(value.Step)) return;
            ObserveRide(run,state);
        }
        run.Last=state;
        run.Seen=crew.Current.NowMs;
        if(Terminal(value.Step) && actors.TryGetValue(crew.Current.Me,out var viewer) &&
            viewer.Mode==Mode.Riding && viewer.Current==value.Truck) run.TerminalViewer=viewer.Home;
        if(value.Step==TrailStep.Finish) ++ObservedFinishes;
    }

    public bool Participating(Truck truck,int player) =>
        attempts.TryGetValue(truck,out var run) && !run.Retired &&
        run.Participants.TryGetValue(player,out var home) && actors.TryGetValue(player,out var actor) &&
        actor.Home==home && actor.Current==truck;

    public TrailState? Visible
    {
        get
        {
            if(!actors.TryGetValue(crew.Current.Me,out var actor) || actor.Mode!=Mode.Riding || actor.Seat<=0 ||
                !attempts.TryGetValue(actor.Current,out var attempt) || attempt.Retired ||
                !Driver(attempt.Last.Driver,actor.Current) ||
                Terminal(attempt.Last.Value.Step) && actor.Home!=attempt.TerminalViewer) return null;
            long age=crew.Current.NowMs-attempt.Seen;
            if(age<0 || age>(Terminal(attempt.Last.Value.Step) ? 5000 : 3500)) return null;
            return attempt.Last;
        }
    }

    public string Caption
    {
        get
        {
            if(Visible is not TrailState state) return "";
            var trail=state.Value;
            bool aboard=Participating(trail.Truck,crew.Current.Me);
            int seconds=trail.ElapsedMs/1000;
            string elapsed=$"{seconds/60}:{seconds%60:00} elapsed";
            if(trail.Step==TrailStep.Finish)
            {
                if(!aboard) return $"Watching   /   Driver finished   /   {elapsed}";
                return attempts[trail.Truck].Counted
                    ? "Driver finished   /   Rode from start   /   Session +1   /   Game rewards separate"
                    : $"Driver finished   /   Ride unverified   /   {elapsed}";
            }
            string status=trail.Step switch
            {
                TrailStep.Abandon=>aboard ? "Driver abandoned trail" : "Watching   /   Driver abandoned trail",
                _ when !aboard=>"Watching driver's trail",
                TrailStep.Start=>"Driver started trail",
                TrailStep.Restart=>"Driver restarted trail",
                _=>"Driver's trail"
            };
            string point=trail.Index>0 ? $"   /   Waypoint {trail.Index} of {trail.Count}" : "";
            return $"{status}{point}   /   {elapsed}";
        }
    }

    private void Clear()
    {
        stock.Cancel();
        actors.Clear();
        owners.Clear();
        attempts.Clear();
        ObservedFinishes=0;
        ResetRides();
    }

    public void Dispose()
    {
        stock.Dispose();
        foreach(var subscription in subscriptions) subscription.Dispose();
        subscriptions.Clear();
        Clear();
    }
}
