using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Challenges;

public sealed partial class ChallengeModule
{
    // Nothing is written to disk or sent back to the game. The driver's
    // result and the local passenger's verified participation are distinct.
    public readonly record struct PassengerFinish(int Player,Truck Home,int Seat,uint StartSequence,
        uint CheckpointSequence,TrailState Result);
    public PassengerFinish? LastPassengerFinish { get; private set; }
    public PassengerFinish? CurrentPassengerFinish => Visible is TrailState state &&
        attempts[state.Value.Truck].Counted && LastPassengerFinish?.Result==state ? LastPassengerFinish : null;
    public int PassengerFinishes { get; private set; }
    public string SessionCaption => PassengerFinishes==0 ? "" :
        $"Passenger finishes this session   /   {PassengerFinishes}   /   Game rewards separate";

    private sealed record Ride(int Player,Truck Home,int Seat,uint Start)
    {
        internal uint Checkpoint;
    }

    // One watermark per driver and vehicle generation. A delayed replay
    // after a lost truck cannot count the same attempt a second time.
    private readonly Dictionary<(int,Truck),uint> finished=new();

    private bool Seated(CrewState rider,Truck truck)
    {
        if(rider.Player!=crew.Current.Me || rider.Mode!=Mode.Riding || rider.Current!=truck ||
            rider.Seat is <1 or >3 || rider.Home.NetworkId==truck.NetworkId ||
            !owners.TryGetValue(rider.Home,out int owner) || owner!=rider.Player) return false;
        foreach(var other in actors.Values)
            if(other.Player!=rider.Player && other.Mode==Mode.Riding &&
                other.Current==truck && other.Seat==rider.Seat) return false;
        return true;
    }

    private void StartRide(Attempt attempt,TrailState state)
    {
        var start=state.Value;
        if(start.ElapsedMs!=0 || start.Index>=start.Count || !actors.TryGetValue(crew.Current.Me,out var rider) ||
            !Seated(rider,start.Truck) || !attempt.Participants.ContainsKey(rider.Player) ||
            finished.TryGetValue((state.Driver,start.Truck),out uint last) && !Newer(start.Attempt,last)) return;
        attempt.Candidate=new(rider.Player,rider.Home,rider.Seat,state.Sequence);
    }

    private void ObserveRide(Attempt attempt,TrailState state)
    {
        if(attempt.Candidate is not Ride ride) return;
        var signal=state.Value;
        // The driver sends a heartbeat every second. The same 3.5 second
        // window governs the panel, late boarding and this continuity proof.
        if(signal.Step==TrailStep.Abandon || state.Snapshot || crew.Current.NowMs-attempt.Seen is <0 or >3500 ||
            signal.ElapsedMs-attempt.Last.Value.ElapsedMs>3500 ||
            !actors.TryGetValue(ride.Player,out var rider) || rider.Home!=ride.Home || rider.Seat!=ride.Seat ||
            !Seated(rider,signal.Truck) || !Participating(signal.Truck,ride.Player))
        {
            attempt.Candidate=null;
            return;
        }
        if(signal.Step==TrailStep.Waypoint && signal.Index>attempt.Last.Value.Index)
            ride.Checkpoint=state.Sequence;
        if(signal.Step!=TrailStep.Finish) return;
        attempt.Candidate=null;
        if(ride.Checkpoint==0 || signal.ElapsedMs<=0) return;
        finished[(state.Driver,signal.Truck)]=signal.Attempt;
        LastPassengerFinish=new(ride.Player,ride.Home,ride.Seat,ride.Start,ride.Checkpoint,state);
        attempt.Counted=true;
        PassengerFinishes++;
    }

    private void ResetRides()
    {
        finished.Clear();
        LastPassengerFinish=null;
        PassengerFinishes=0;
    }
}
