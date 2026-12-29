using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

internal delegate bool MeasureRider(int player,out RiderBearing bearing);

// Local physics only. Poses identify possible riders. The authority measures
// its own supported rig and never accepts a peer-supplied mass or force.
public sealed class RiderLoadModule : IModule
{
    private sealed class Rider
    {
        internal int Player;
        internal Truck Home,Target;
        internal RideContact Feet;
        internal GripContact Grip;
        internal uint Fall;
        internal long Seen;
        internal RiderWeight? Last;
    }

    private readonly Dictionary<int,Rider> riders=new();
    private readonly List<Rider> step=new();
    private readonly List<IDisposable> subscriptions=new();
    private readonly MeasureRider measure;
    private ICrew crew;
    public double LastStep { get; private set; }=double.NegativeInfinity;
    private bool stepping;

    public RiderLoadModule(WalkerModule walker) : this(walker.Bearing) { }
    internal RiderLoadModule(MeasureRider sample) => measure=sample;

    public bool TryWeight(int player,out RiderWeight load)
    {
        load=default;
        if (!riders.TryGetValue(player,out var r) || r.Last is not RiderWeight value) return false;
        load=value;
        return true;
    }

    public void Bind(ICrew bus)
    {
        if (crew!=null) throw new InvalidOperationException("Load already bound.");
        crew=bus ?? throw new ArgumentNullException(nameof(bus));
        subscriptions.Add(bus.On<Reset>(_=>Clear()));
        subscriptions.Add(bus.On<CrewState>(State));
        subscriptions.Add(bus.On<MemberLeft>(e=>Leave(e.Player,e.Home)));
        subscriptions.Add(bus.On<LocalPose>(e=>Observe(e.Value,true)));
        subscriptions.Add(bus.On<RemotePose>(e=>Observe(e.Value,false)));
        subscriptions.Add(bus.On<TruckLost>(e=>Lost(e.Truck)));
        subscriptions.Add(bus.On<SupportReleased>(e=>
        {
            if (riders.TryGetValue(e.Player,out var r) && r.Feet==e.Contact && e.Contact!=default)
                Drop(r,e.Velocity);
        }));
        subscriptions.Add(bus.On<GripReleased>(e=>
        {
            if (riders.TryGetValue(e.Player,out var r) && r.Grip==e.Contact && r.Feet==default)
                Drop(r,e.Velocity);
        }));
        subscriptions.Add(bus.On<FallStart>(e=>
        {
            if (riders.TryGetValue(e.Player,out var r) && e.Id!=0)
            {
                r.Fall=e.Id;
                Drop(r,e.Velocity);
            }
        }));
        subscriptions.Add(bus.On<FallRecovery>(e=>EndFall(e.Player,e.Id)));
        subscriptions.Add(bus.On<FallDeclined>(e=>EndFall(e.Player,e.Id)));
    }

    private void EndFall(int player,uint id)
    {
        // The target stays clear until a new observed pose supplies support.
        if (riders.TryGetValue(player,out var r) && id==r.Fall) r.Fall=0;
    }

    private void State(CrewState state)
    {
        if (state.Player<0 || state.Home.Generation==0) return;
        bool walk=state.Mode==Mode.Walking && state.Seat==-1;
        if (riders.TryGetValue(state.Player,out var prior))
        {
            if (walk && prior.Home==state.Home) return;
            Leave(state.Player,prior.Home);
        }
        if (walk) riders[state.Player]=new Rider { Player=state.Player,Home=state.Home };
    }

    private void Leave(int player,Truck home)
    {
        if (!riders.TryGetValue(player,out var r) || home!=r.Home) return;
        riders.Remove(player);
        Drop(r);
    }

    private void Lost(Truck truck)
    {
        foreach (var r in riders.Values)
            if (r.Target==truck) Drop(r);
    }

    private void Observe(Pose pose,bool local)
    {
        if (local!=(pose.Player==crew.Current.Me) || !riders.TryGetValue(pose.Player,out var r) || r.Fall!=0)
            return;
        Truck truck=pose.Support!=default ? pose.Support.Truck : pose.Grip.Truck;
        if (truck==default || pose.Water!=WaterMotion.Dry ||
            pose.Grip!=default && pose.Grip.Truck!=truck)
        {
            Drop(r);
            return;
        }
        if (truck!=r.Target) Drop(r);
        r.Target=truck;
        r.Feet=pose.Support;
        r.Grip=pose.Grip;
        r.Seen=crew.Current.NowMs;
    }

    private void Drop(Rider r,Vec? velocity=null)
    {
        r.Target=default;
        r.Feet=default;
        r.Grip=default;
        Off(r,velocity);
    }

    private void Off(Rider r,Vec? velocity=null)
    {
        if (r.Last is not RiderWeight old) return;
        r.Last=null;
        crew.Emit(new RiderOff(old.Player,old.Truck,old.Contact,velocity ?? old.Velocity));
    }

    public void FixedLoad(double fixedTime)
    {
        if (crew==null || stepping || !double.IsFinite(fixedTime) || fixedTime<0 || fixedTime<=LastStep) return;
        LastStep=fixedTime;
        stepping=true;
        try
        {
            // A listener can remove a rider while handling a local receipt.
            step.AddRange(riders.Values);
            foreach (var r in step)
            {
                if (r.Target==default || r.Fall!=0) continue;
                if (crew.Current.NowMs-r.Seen is <0 or >650) { Drop(r); continue; }
                RiderWeight load;
                try
                {
                    if (!NativeRiderLoad.Apply(crew,r.Player,r.Target,measure,out load)) { Off(r); continue; }
                }
                catch (Exception error)
                {
                    Drop(r);
                    crew.Report("Load",error.GetType().Name);
                    continue;
                }
                r.Last=load;
                crew.Emit(load);
            }
        }
        finally { step.Clear(); stepping=false; }
    }

    private void Clear()
    {
        foreach (var r in riders.Values) Drop(r);
        riders.Clear();
        LastStep=double.NegativeInfinity;
    }

    public void Dispose()
    {
        foreach (var sub in subscriptions) sub.Dispose();
        subscriptions.Clear();
        Clear();
        crew=null;
    }
}
