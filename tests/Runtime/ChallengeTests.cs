using System;
using System.Collections.Generic;
using HillCrew.Challenges;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.V1;
using Il2Cpp;

namespace Il2Cpp
{
    // Test projection of the stock notification surface only. No reward,
    // save, completion writer, challenge RPC or analytics API is provided.
    public class MissionPointOfInterest
    {
        public sealed class Signal<T> where T:Delegate
        {
            internal T Invoke;
            public static implicit operator Signal<T>(T value)=>new() {Invoke=value};
        }
        private static event Action<MissionPointOfInterest,bool> starts,finishes;
        private static event Action<MissionPointOfInterest> points,leaves;
        public static void add_MissionStarted(Signal<Action<MissionPointOfInterest,bool>> cb)=>starts+=cb.Invoke;
        public static void remove_MissionStarted(Signal<Action<MissionPointOfInterest,bool>> cb)=>starts-=cb.Invoke;
        public static void add_MissionCompleted(Signal<Action<MissionPointOfInterest,bool>> cb)=>finishes+=cb.Invoke;
        public static void remove_MissionCompleted(Signal<Action<MissionPointOfInterest,bool>> cb)=>finishes-=cb.Invoke;
        public static void add_MissionCheckpointReached(Signal<Action<MissionPointOfInterest>> cb)=>points+=cb.Invoke;
        public static void remove_MissionCheckpointReached(Signal<Action<MissionPointOfInterest>> cb)=>points-=cb.Invoke;
        public static void add_MissionAbandoned(Signal<Action<MissionPointOfInterest>> cb)=>leaves+=cb.Invoke;
        public static void remove_MissionAbandoned(Signal<Action<MissionPointOfInterest>> cb)=>leaves-=cb.Invoke;
        public static int Listeners=>
            (starts?.GetInvocationList().Length??0)+(finishes?.GetInvocationList().Length??0)+
            (points?.GetInvocationList().Length??0)+(leaves?.GetInvocationList().Length??0);
        public void StartNotice()=>starts?.Invoke(this,false);
        public void CheckNotice()=>points?.Invoke(this);
        public void EndNotice()=>finishes?.Invoke(this,false);
        public void LeaveNotice()=>leaves?.Invoke(this);
    }
    public sealed class ChallengeTrail : MissionPointOfInterest
    {
        public static ChallengeTrail ActiveTrail;
        public bool IsInitialized=true;
        public uint DataId=322;
        public int currentActiveWaypointIx;
        public List<object> waypoints=new(){new object(),new object(),new object()};
        public object GetCurrentWaypoint(out int ix)
        {
            ix=currentActiveWaypointIx;
            return waypoints[ix];
        }
    }
}

internal static partial class Program
{
    private static void ChallengeTests()
    {
        int listeners=MissionPointOfInterest.Listeners;
        using var driver=new CrewBus(new Frame(1,1,true,20,0));
        using var passenger=new CrewBus(new Frame(1,2,false,20,0));
        using var front=new ChallengeModule(driver);
        using var companion=new ChallengeModule(passenger);
        var home=new Truck(10,8);
        var parked=new Truck(14,3);
        var mine=new CrewState(1,Mode.Driving,home,home,0,default);
        var rider=new CrewState(2,Mode.Riding,parked,home,1,default);
        foreach(var bus in new[]{driver,passenger})
        {
            bus.Track(home,Local.vehicleBase);
            bus.Emit(new TruckView(home,1,default,0));
            bus.Emit(new TruckView(parked,2,default,0));
            bus.Emit(mine);
            bus.Emit(rider);
        }
        var sent=new List<TrailSignal>();
        int leakage=0;
        using var link=driver.On<TrailSignal>(signal=>
        {
            sent.Add(signal);
            passenger.Emit(new TrailState(1,(uint)sent.Count,signal,false));
        });
        using var wrong=passenger.On<TrailSignal>(_=>++leakage);
        var native=new ChallengeTrail();
        var foreign=new ChallengeTrail();
        try
        {
            Assert(front.Watching && companion.Watching && MissionPointOfInterest.Listeners==listeners+8,
                "bind all four native callbacks using the projected delegate conversions");
            ChallengeTrail.ActiveTrail=native;
            new MissionPointOfInterest().StartNotice();
            foreign.StartNotice();
            // Streamed gates can activate their initial waypoint before the
            // player enters. Neither activation nor scene setup is a start.
            native.IsInitialized=false;
            native.CheckNotice(); native.StartNotice();
            native.IsInitialized=true;
            native.CheckNotice();
            Local.Object.HasInputAuthority=false;
            native.StartNotice();
            Local.Object.HasInputAuthority=true;
            Assert(sent.Count==0,"ignore unrelated missions, another active object, and loss of local authority");
            foreach(bool abandon in new[]{true,false})
            {
                ChallengeTrail.ActiveTrail=null;
                native.StartNotice();
                if(abandon) native.LeaveNotice(); else native.EndNotice();
                ChallengeTrail.ActiveTrail=native;
                driver.Advance(new Frame(1,1,true,20,.02f));
                Assert(sent.Count==0,"a terminal callback retires an unconfirmed start before the next frame");
            }
            native.StartNotice(); native.StartNotice();
            Assert(sent.Count==1 && sent[0].Truck==home && sent[0].Step==TrailStep.Start &&
                sent[0].Trail==native.DataId && sent[0].Index==1 && sent[0].Count==3 &&
                front.Caption=="" && companion.Caption.Contains("started") && companion.Participating(home,2),
                "one projected stock start reaches the occupied seat without a duplicate driver notice");
            driver.Advance(new Frame(1,1,true,1000,.02f));
            Assert(sent.Count==1,"no synthetic checkpoints between native events");
            native.currentActiveWaypointIx=1;
            native.CheckNotice(); native.CheckNotice();
            Assert(sent.Count==2 && sent[1].Index==2 && sent[1].Step==TrailStep.Waypoint &&
                sent[1].ElapsedMs==980 && companion.Caption.Contains("Waypoint 2 of 3"),"use the resolved active waypoint and elapsed sample time");
            driver.Advance(new Frame(1,1,true,2000,.02f));
            Assert(sent.Count==3 && sent[2].Step==TrailStep.Progress && sent[2].Index==2,
                "unchanged stock progress refreshes at one hertz without marking another waypoint");
            foreign.EndNotice();
            Assert(sent.Count==3,"matching data ID alone cannot finish another active object");
            native.LeaveNotice(); native.EndNotice();
            Assert(sent.Count==4 && companion.Caption.Contains("abandoned") && companion.ObservedFinishes==0,
                "abandonment consumes a stale finish without profile actions");
            native.currentActiveWaypointIx=0;
            native.StartNotice();
            Assert(sent.Count==5 && sent[4].Attempt!=sent[0].Attempt && sent[4].Step==TrailStep.Restart,
                "a fresh observed start after abandonment carries a fresh attempt identity");
            native.currentActiveWaypointIx=2;
            native.CheckNotice();
            ChallengeTrail.ActiveTrail=null;
            driver.Advance(new Frame(1,1,true,2005,.02f));
            driver.Advance(new Frame(1,1,true,3050,.02f));
            Assert(sent.Count==6,"no progress when the native object clears before delayed completion");
            native.EndNotice(); native.EndNotice();
            Assert(sent.Count==7 && sent[6].Step==TrailStep.Finish && companion.ObservedFinishes==1 &&
                companion.Caption.Contains("finished") && companion.PassengerFinishes==1 && front.PassengerFinishes==0 &&
                leakage==0,"one terminal observation despite duplicates and no rider relay");
            native.StartNotice();
            Assert(sent.Count==7,"start without active-trail identity cannot publish prematurely");
            ChallengeTrail.ActiveTrail=native;
            driver.Advance(new Frame(1,1,true,3070,.02f));
            Assert(sent.Count==8,"an exact next-frame active object confirms its pending native event");
            native.StartNotice();
            driver.Emit(mine with {Mode=Mode.Walking,Seat=-1});
            native.EndNotice();
            Assert(sent.Count==8,"no owner continuation after a real role change");
            front.Dispose(); companion.Dispose();
            Assert(MissionPointOfInterest.Listeners==listeners,"scene cleanup removes only this pair's native event listeners");
        }
        finally
        {
            ChallengeTrail.ActiveTrail=null;
            Local.Object.HasInputAuthority=true;
        }
        foreach(int leader in new[]{1,2}) PairedTrail(leader,home,parked);
        Assert(MissionPointOfInterest.Listeners==listeners,"both linked trail sessions remove their listeners");
    }

    // Deliver duplicate copies of each encoded packet through the real
    // handshake and command readers. Only the game notifications are projected.
    private sealed class TrailWire : INetworkTransport
    {
        private readonly Queue<(int From,byte[] Bytes,bool Pose)> inbox=new();
        internal int Player;
        internal TrailWire Other;
        public int HostId { get; init; }
        public IReadOnlyCollection<int> Peers { get; }=new[]{1,2};
        public void Send(int peer,byte[] data,bool pose)
        {
            if(peer!=Other.Player) throw new InvalidOperationException("Wrong trail recipient");
            Other.inbox.Enqueue((Player,data,pose));
            Other.inbox.Enqueue((Player,data,pose));
        }
        public bool TryReceive(out int from,out byte[] data,out bool pose)
        {
            bool ok=inbox.TryDequeue(out var row);
            (from,data,pose)=row;
            return ok;
        }
    }

    private static void PairedTrail(int leader,Truck home,Truck parked)
    {
        using var driver=new CrewBus(new Frame(2,1,leader==1,0,.02f));
        using var rider=new CrewBus(new Frame(2,2,leader==2,0,.02f));
        var a=new TrailWire{Player=1,HostId=leader};
        var b=new TrailWire{Player=2,HostId=leader,Other=a};
        a.Other=b;
        driver.Register<INetworkTransport>(a);
        rider.Register<INetworkTransport>(b);
        using var first=new NetworkModule();
        using var second=new NetworkModule();
        first.Bind(driver); second.Bind(rider);
        using var view=new ChallengeModule(driver);
        using var cabin=new ChallengeModule(rider);
        driver.Track(home,Local.vehicleBase);
        int relays=0;
        using var leak=rider.On<TrailSignal>(_=>++relays);
        void Tick(int frames=3)
        {
            for(int i=0;i<frames;i++)
                foreach(var bus in new[]{driver,rider})
                    bus.Advance(bus.Current with {NowMs=bus.Current.NowMs+20},_=>
                    {
                        bus.Emit(new TruckView(home,1,default,0));
                        bus.Emit(new TruckView(parked,2,new Vec(3,0,0),0));
                    });
        }
        Tick(8);
        rider.Emit(new Intent(ActionKind.Board,home,1));
        Tick();
        var mission=new ChallengeTrail();
        try
        {
            ChallengeTrail.ActiveTrail=mission;
            mission.StartNotice(); Tick();
            Assert(cabin.Visible is { Driver:1, Snapshot:false, Value.Step:TrailStep.Start } &&
                cabin.Participating(home,2) && view.Caption=="","driver callback reaches the boarded passenger through the wire");
            mission.currentActiveWaypointIx=1;
            mission.CheckNotice(); Tick();
            Assert(cabin.Visible?.Value.Index==2 && cabin.Caption.Contains("Waypoint 2 of 3"),
                "real cabin route carries the observed checkpoint");
            mission.LeaveNotice(); mission.EndNotice(); Tick();
            Assert(cabin.Visible?.Value.Step==TrailStep.Abandon && cabin.ObservedFinishes==0 && cabin.PassengerFinishes==0,
                "an abandoned attempt never becomes a completed ride");
            mission.currentActiveWaypointIx=0;
            mission.StartNotice(); Tick();
            Assert(cabin.Visible is {Value.Step:TrailStep.Restart,Value.Attempt:2},
                "a new attempt follows the same stock object's retry");
            rider.Emit(new Intent(ActionKind.ReturnHome,parked)); Tick();
            mission.currentActiveWaypointIx=2;
            mission.CheckNotice(); Tick();
            Assert(cabin.Visible==null,"a rider away from the cabin sees no checkpoint");
            rider.Emit(new Intent(ActionKind.Board,home,1)); Tick();
            Assert(cabin.Visible is {Snapshot:true,Value.Index:3} && !cabin.Participating(home,2),
                "reboarding receives only an up-to-date spectator snapshot");
            ChallengeTrail.ActiveTrail=null;
            Tick();
            mission.EndNotice(); mission.EndNotice(); Tick();
            Assert(cabin.ObservedFinishes==1 && cabin.Caption.StartsWith("Watching") &&
                cabin.Caption.Contains("Driver finished") && cabin.PassengerFinishes==0 && relays==0,
                $"one driver's finish on host P{leader} despite repeated calls and packets, no passenger relay");
            mission.currentActiveWaypointIx=0;
            ChallengeTrail.ActiveTrail=mission;
            mission.StartNotice(); Tick();
            for(int i=1;i<mission.waypoints.Count;i++)
            {
                mission.currentActiveWaypointIx=i;
                mission.CheckNotice(); Tick();
            }
            ChallengeTrail.ActiveTrail=null;
            mission.EndNotice(); Tick();
            Assert(cabin.Visible is {Value.Attempt:3,Value.Index:3,Value.Step:TrailStep.Finish} &&
                cabin.ObservedFinishes==2 && cabin.Caption.Contains("Rode from start") &&
                cabin.Participating(home,2) && relays==0,
                "staying aboard for a fresh run records ride history without a passenger mission call");
            Assert(cabin.LastPassengerFinish is {Player:2,Seat:1} result && result.Home==parked &&
                result.Result==cabin.Visible && result.StartSequence<result.CheckpointSequence &&
                result.CheckpointSequence<result.Result.Sequence && cabin.PassengerFinishes==1 &&
                view.PassengerFinishes==0 && view.LastPassengerFinish==null && cabin.Caption.Contains("Session +1"),
                $"only the participating passenger counts a finish over duplicated packets on host P{leader}");
            mission.EndNotice(); Tick();
            rider.Emit(new Intent(ActionKind.ReturnHome,parked)); Tick();
            Assert(cabin.Visible==null && cabin.PassengerFinishes==1 &&
                cabin.SessionCaption.Contains("Game rewards separate") && relays==0,
                "seat release preserves session history without a new announcement or replay");
        }
        finally { ChallengeTrail.ActiveTrail=null; }
    }
}
