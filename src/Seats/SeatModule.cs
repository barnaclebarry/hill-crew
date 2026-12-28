#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Seats.SeatLayout;

namespace HillCrew.Seats;

/// <summary>Local presentation and requests only. A seat changes owner only via a CrewState.</summary>
public sealed partial class SeatModule : IModule
{
    private const float Parked = .5f;
    private static readonly int[] Ranges = { 50, 250, 1000 };
    private readonly Dictionary<Truck, TruckView> trucks = new();
    private readonly Dictionary<Truck,CabinLayout> cabins=new();
    // A join snapshot can arrive before its truck or before the cabin has a transform.
    // Keep only the newest assignment per player, bound to the exact truck generation.
    private readonly Dictionary<int,CrewState> awaitingCabin=new();
    internal CabinLayout? Cabin(Truck truck) => cabins.GetValueOrDefault(truck);
    public int Capacity(Truck truck) => Cabin(truck)?.Slots.Length ?? 0;
    public Func<Vec,Vec,Truck,bool>? DoorClearance { get; set; }
    private readonly HashSet<Truck> tracked = new();
    private readonly Dictionary<int, CrewState> actors = new();
    private readonly List<IDisposable> subscriptions = new();
    private ICrew bus = null!;
    private SeatControls? controls;
    private ISeatVisual? visual;
    private UnitySeatPort? runtime;
    public bool PassengerEye => runtime?.PassengerEye == true;
    private long nextTripCheck;
    private bool disposed, recovering, brakeWarning;
    private sealed record Departure(CrewState Source, Func<Intent?> Recheck, long Start, Intent? Submitted = null);
    private Departure? departure;
    private Vec? feet;
    private int nextRange;

    public SeatLayout Layout { get; init; } = Standard;
    public bool? CanExit { get; private set; }
    public bool SuppressDriving => !disposed && bus != null && Local(out var s) && (s.Mode != Mode.Driving || departure != null);
    private bool Local(out CrewState s) => actors.TryGetValue(bus.Current.Me, out s);
    private void Log(string reason) => bus.Report("Seats", reason);

    public void Bind(ICrew crew)
    {
        if (disposed || bus != null) throw new InvalidOperationException("SeatModule cannot bind twice.");
        bus = crew ?? throw new ArgumentNullException(nameof(crew));
        var services = bus as IServiceProvider;
        var port = services?.GetService(typeof(ISeatPort)) as ISeatPort;
#if HILLCREW_MELON
        // A plugin must never silently use the synthetic view-only mode when a projection is missing.
        port ??= new UnitySeatPort(bus);
#else
        if (port == null && Live.TypeOf("UnityEngine.GameObject") != null) port = new UnitySeatPort(bus);
#endif
        if (port != null) controls = new SeatControls(port, Log);
        runtime = port as UnitySeatPort;
        visual = services?.GetService(typeof(ISeatVisual)) as ISeatVisual ?? port as ISeatVisual;
        subscriptions.Add(bus.On<TruckView>(Observe));
        subscriptions.Add(bus.On<BrakeState>(ReceiveBrake));
        subscriptions.Add(bus.On<TruckLost>(lost=>ForgetTruck(lost.Truck)));
        subscriptions.Add(bus.On<MemberLeft>(left => ForgetTruck(left.Home)));
        subscriptions.Add(bus.On<CrewState>(Apply));
        subscriptions.Add(bus.On<LocalPose>(p =>
        {
            if (p.Value.Player == bus.Current.Me && Local(out var s) && s.Mode == Mode.Walking)
                feet = p.Value.Position;
        }));
        subscriptions.Add(bus.On<CameraTarget>(c =>
        {
            if (Valid(c.World) && float.IsFinite(c.Yaw) && controls?.MoveCamera(c) == false)
                Recover("Lost walker camera");
        }));
        subscriptions.Add(bus.On<Decision>(Resolve));
        subscriptions.Add(bus.On<ExitCheck>(e =>
        {
            if (Local(out var s) && s.Mode != Mode.Walking && s.Current == e.Truck && s.Seat == e.Seat)
                CanExit = e.Safe && Valid(e.Ground);
        }));
        subscriptions.Add(bus.On<Input>(Press));
        subscriptions.Add(bus.On<Frame>(Tick));
        subscriptions.Add(bus.On<Reset>(_ => Clear()));
    }

    private void Observe(TruckView v)
    {
        if (v.Truck.Generation == 0 || !Valid(v.Position) || !float.IsFinite(v.SpeedMps)) return;
        // A new incarnation must never inherit the old seat or its brake snapshot.
        Truck old = default;
        foreach (var prev in trucks.Values)
        {
            if (prev.Truck == v.Truck && prev.Driver != v.Driver) return;
            if (prev.Truck == v.Truck || (prev.Driver != v.Driver &&
                prev.Truck.NetworkId != v.Truck.NetworkId)) continue;
            if (prev.Truck.Generation > v.Truck.Generation) return;
            old = prev.Truck;
            break;
        }
        if (old.Generation != 0) ForgetTruck(old);
        trucks[v.Truck] = v;
        var vehicle=bus.FindTruck(v.Truck);
        if (!cabins.ContainsKey(v.Truck) || vehicle!=null && !tracked.Contains(v.Truck))
        {
            var cabin=CabinLayout.Read(v.Truck,vehicle,Layout);
            cabins[v.Truck]=cabin;
            foreach(var slot in cabin.Slots) bus.Emit(slot);
        }
        if (vehicle != null) tracked.Add(v.Truck);
        if(awaitingCabin.Count!=0)
            foreach(var pending in new List<CrewState>(awaitingCabin.Values))
                if(pending.Current==v.Truck && (vehicle!=null || pending.Seat<Capacity(v.Truck)) &&
                    awaitingCabin.TryGetValue(pending.Player,out var latest) && latest==pending)
                    Apply(pending);
    }

    private void Apply(CrewState state)
    {
        if (state.Home.Generation == 0 || !Valid(state.Position)) return;
        awaitingCabin.Remove(state.Player);
        if(state.Mode==Mode.Riding && state.Current!=state.Home && state.Current.Generation!=0 &&
            state.Seat is >=1 and <=3 && state.Seat>=Capacity(state.Current) && !tracked.Contains(state.Current))
        {
            awaitingCabin[state.Player]=state;
            return;
        }
        if (state.Mode switch
        {
            Mode.Walking => state.Seat != -1,
            Mode.Driving => state.Current != state.Home || state.Seat != 0,
            Mode.Riding => state.Current == state.Home || state.Current.Generation == 0 ||
                state.Seat<1 || state.Seat>=Capacity(state.Current),
            _ => true
        }) return;

        bool changed = !actors.TryGetValue(state.Player, out var prev) || prev.Mode != state.Mode || prev.Seat!=state.Seat ||
            prev.Current != state.Current || prev.Home != state.Home;
        if(changed) EndPassenger(state.Player);
        actors[state.Player] = state;
        if (state.Player != bus.Current.Me || !changed) return;

        // Submitted exists only after a positive brake readback and a fresh
        // exit/door check. Match the actual host assignment, never a stale
        // snapshot, a new home truck or an unrelated change of seat.
        bool confirmedDeparture = departure is { Submitted: Intent request } plan &&
            plan.Source.Player == state.Player && plan.Source.Home == state.Home &&
            bus.Current.NowMs - plan.Start is >= 0 and <= 2400 && Stopped(plan.Source) &&
            state.Current == request.Truck && (request.Kind == ActionKind.Exit && state.Mode == Mode.Walking &&
                state.Position == request.Target.World ||
                request.Kind == ActionKind.Board && state.Mode == Mode.Riding && state.Seat == request.Seat);
        departure = null;
        brakeWarning = false;
        CanExit = null;
        nextRange = 0;
        feet = state.Mode == Mode.Walking ? state.Position : null;
        if (state.Mode == Mode.Driving) recovering = false;
        if (recovering) return;
        nextTripCheck = bus.Current.NowMs + 250;
        if (controls != null && state.Mode != Mode.Driving &&
            (!trucks.TryGetValue(state.Home, out var home) || home.Driver != state.Player ||
            (state.Mode == Mode.Riding && (!trucks.TryGetValue(state.Current, out var ride) || ride.Driver == state.Player))))
        {
            Recover("Invalid truck ownership");
            return;
        }
        if (controls?.Apply(state,state.Mode==Mode.Riding ? cabins[state.Current].Slots[state.Seat] : null,
            confirmedDeparture) == false)
        {
            Recover("Could not apply local controls");
            return;
        }
        Log($"{state.Mode} home={state.Home.NetworkId} current={state.Current.NetworkId} seat={state.Seat}");
    }

    private bool Transform(TruckView truck, out Vec world, out Vec angles)
    {
        if (visual != null)
        {
            try { return visual.TryTransform(truck.Truck, out world, out angles) && Valid(world) && Valid(angles); }
            catch (Exception e)
            {
                world = angles = default;
                if (Local(out var s) && s.Mode == Mode.Riding && s.Current == truck.Truck)
                    Recover("Seat transform failed. " + e.GetBaseException().Message);
                return false;
            }
        }
        world = truck.Position;
        angles = default; // Synthetic fixture without an interpolated transform.
        return true;
    }

    private void Tick(Frame frame)
    {
        foreach (var key in tracked)
            if (bus.FindTruck(key) == null) ForgetTruck(key);

        if (departure != null) AdvanceExit(frame.NowMs);
        if (runtime != null && departure == null && !recovering && controls?.HasLease == true &&
            frame.NowMs >= nextTripCheck && Local(out var local))
        {
            nextTripCheck = frame.NowMs + 250;
            try
            {
                bool pending = !runtime.CheckTrip(local);
                if (pending != brakeWarning)
                    Log(pending ? "Home brake unconfirmed. Keeping driving input locked." : "Home brake confirmed.");
                brakeWarning = pending;
            }
            catch (Exception e) { Recover(e.GetBaseException().Message); }
        }

        foreach (var s in actors.Values)
        {
            if (s.Mode == Mode.Walking || (s.Player == frame.Me && recovering) ||
                !trucks.TryGetValue(s.Current, out var v) ||
                !Transform(v, out var origin, out var angles)) continue;
            if(s.Seat<0 || s.Seat>=Capacity(v.Truck)) continue;
            var position = World(origin, angles, cabins[v.Truck].Slots[s.Seat].LocalPosition);
            if (Valid(position)) bus.Emit(new SeatPose(v.Truck, s.Seat, position, angles));

            if (s.Player != frame.Me || s.Mode != Mode.Riding || !trucks.TryGetValue(s.Home, out var home))
                continue;
            float distance = Distance(home.Position, v.Position);
            while (nextRange < Ranges.Length && distance >= Ranges[nextRange])
                Log($"Crossed {Ranges[nextRange++]} m from home. Separation {distance:F1} m. Check terrain, collision and visibility.");
        }
    }

    private void Resolve(Decision result)
    {
        var req = result.Request;
        if (req.Epoch != bus.Current.Epoch) return;
        if (req.Sender == bus.Current.Me && !result.Accepted && departure?.Submitted == req.Intent)
            CancelExit(result.Reason);
        else if (req.Sender == bus.Current.Me && !result.Accepted &&
            req.Intent.Kind == ActionKind.Board)
            Log(result.Reason);
    }

    // Preflight only a local driver's truck. A passenger already has a
    // committed home lease and must never apply the occupied truck's brake.
    public bool PrepareExit(CrewState state, Func<Intent?> fresh)
    {
        if (disposed || recovering || departure != null || !Local(out var self) ||
            self.Player != state.Player || self.Current != state.Current || self.Home != state.Home ||
            self.Mode != state.Mode || self.Seat != state.Seat || !Stopped(self)) return false;
        if (self.Mode == Mode.Riding || controls == null)
        {
            if (fresh() is not Intent request) return false;
            bus.Emit(request);
            return true;
        }
        if (self.Mode != Mode.Driving || !controls.Prepare(self.Home)) return false;
        long now = bus.Current.NowMs;
        departure = new Departure(self, fresh, now);
        return AdvanceExit(now);
    }

    private bool Stopped(CrewState s) =>
        trucks.TryGetValue(s.Current,out var truck) && MathF.Abs(truck.SpeedMps) <= .35f &&
        (s.Mode == Mode.Driving ? truck.Driver == s.Player && s.Home == s.Current : s.Mode == Mode.Riding);

    private bool AdvanceExit(long now)
    {
        var plan = departure!;
        if (plan.Submitted != null)
        {
            if (now - plan.Start > 2400) return CancelExit("No seat reply. Try again.");
            return true;
        }
        try
        {
            if (!Stopped(plan.Source)) return CancelExit("Truck started moving.");
            if (now - plan.Start > 1000) return CancelExit("Parking brake not confirmed. Try again.");
            if (!controls!.Confirmed()) return true;
            if (plan.Recheck() is not Intent request) return CancelExit("Exit no longer clear.");
            departure = plan with { Submitted = request, Start = now };
            Log($"Brake confirmed after {now-plan.Start} ms, speed={trucks[plan.Source.Home].SpeedMps:F3} m/s.");
            bus.Emit(request);
            return true;
        }
        catch (Exception e) { return CancelExit(e.GetBaseException().Message); }
    }

    private bool CancelExit(string reason)
    {
        departure = null;
        controls?.Restore();
        Log("Stayed in driver seat. " + reason);
        return false;
    }

    private void Press(Input input)
    {
        if (!input.Held || recovering || departure != null || !Local(out var s)) return;
        if (input.Kind == ActionKind.Board && s.Mode != Mode.Riding) Board(s);
    }

    // The contextual prompt is selected across doors AND hook sockets.
    // Revalidate that exact door before emitting the existing boarding intent.
    public void CollectDoors(List<Intent> choices)
    {
        if (recovering || !Local(out var self) || self.Mode != Mode.Walking) return;
        foreach (var truck in trucks.Values)
            for(int i=0;i<Capacity(truck.Truck);i++)
                if (Door(self,truck,i,out var offer)) choices.Add(offer);
    }

    private bool Door(CrewState self, TruckView v, int seat, out Intent offer)
    {
        offer=default;
        var source = feet ?? self.Position;
        bool own = v.Truck == self.Home;
        if (seat<0 || seat>=Capacity(v.Truck) || own!=(seat==0) ||
            !Valid(source) || !float.IsFinite(v.SpeedMps) || MathF.Abs(v.SpeedMps)>Parked ||
            Distance(source,v.Position)>5 || (own ? v.Driver!=self.Player : !FreeSeat(v,seat)) ||
            !Transform(v,out var world,out var angles)) return false;
        var door = World(world,angles,cabins[v.Truck].Slots[seat].LocalDoor);
        if (!Valid(door) || Distance(source,door)>Layout.Reach) return false;
        // Aim at door-handle height. Distance validation uses the door sill.
        var aim=World(door,angles,new Vec(0,.85f,0));
        if (DoorClearance?.Invoke(source,aim,v.Truck)==false) return false;
        offer = new Intent(ActionKind.Board, v.Truck, seat, new Target(0, TargetKind.None, aim));
        return true;
    }

    public bool UseDoor(Intent displayed)
    {
        if (recovering || !Local(out var s) || s.Mode != Mode.Walking ||
            !trucks.TryGetValue(displayed.Truck,out var truck) || !Door(s,truck,displayed.Seat,out var current) ||
            current.Kind != displayed.Kind || current.Seat != displayed.Seat ||
            !Valid(displayed.Target.World) || Distance(displayed.Target.World,current.Target.World)>.2f) return false;
        bus.Emit(new Intent(ActionKind.Board,current.Truck,current.Seat));
        return true;
    }

    private void Board(CrewState self)
    {
        if (!trucks.TryGetValue(self.Home, out var home) || home.Driver != self.Player) return;
        bool driving = self.Mode == Mode.Driving;
        if (driving && MathF.Abs(home.SpeedMps) > Parked) { Log("Park before boarding."); return; }
        var source = driving ? home.Position : feet ?? self.Position;
        if (!Valid(source)) return;
        Truck best = default;
        int chosen=-1;
        float closest = float.PositiveInfinity;
        foreach (var v in trucks.Values)
        {
            bool own = v.Truck == self.Home;
            if ((own && driving) || Distance(source, v.Position) > 5 ||
                !Transform(v, out var world, out var angles)) continue;
            foreach(var slot in cabins[v.Truck].Slots)
            {
                if(own!=(slot.Seat==0)) continue;
                float d = Distance(source,World(world,angles,slot.LocalDoor));
                if (d > Layout.Reach || d > closest || (d == closest && v.Truck.NetworkId >= best.NetworkId)) continue;
                closest = d;
                best = v.Truck;
                chosen=slot.Seat;
            }
        }
        if (best.Generation == 0) { Log("Move closer to an available door on a parked truck."); return; }
        // Do not put a walker into a different truck when the nearest door
        // starts moving or a second player takes its last seat.
        var target = trucks[best];
        if (!float.IsFinite(target.SpeedMps) || MathF.Abs(target.SpeedMps) > Parked)
        { Log("Wait for the nearest truck to stop."); return; }
        if (best != self.Home && !FreeSeat(target,chosen)) { Log("Passenger seat unavailable."); return; }
        var request = new Intent(ActionKind.Board, best, chosen);
        if (!driving)
        {
            if(Door(self,target,chosen,out _)) bus.Emit(request);
            else Log("The selected door is blocked.");
            return;
        }
        // The adjacent passenger camera probe can depart a driver seat too.
        // Do not bypass park confirmation or reuse a moving door.
        PrepareExit(self, () =>
        {
            if (!trucks.TryGetValue(best,out var other) || !trucks.TryGetValue(self.Home,out var own) ||
                !FreeSeat(other,chosen) || !(MathF.Abs(other.SpeedMps)<=Parked) ||
                Distance(own.Position,other.Position)>5 || !Transform(other,out var position,out var rotation) ||
                Distance(own.Position,World(position,rotation,cabins[best].Slots[chosen].LocalDoor))>Layout.Reach) return null;
            return request;
        });
    }

    private bool FreeSeat(TruckView v,int seat)
    {
        if(seat<1 || seat>=Capacity(v.Truck)) return false;
        if (actors.TryGetValue(v.Driver, out var driver) &&
            (driver.Mode == Mode.Riding || driver.Home != v.Truck || driver.Current != v.Truck)) return false;
        foreach (var actor in actors.Values)
            if (actor.Mode == Mode.Riding && actor.Current == v.Truck && actor.Seat==seat) return false;
        return true;
    }

    public void ForgetTruck(Truck key)
    {
        if(awaitingCabin.Count!=0)
            foreach(var pending in new List<CrewState>(awaitingCabin.Values))
                if(pending.Home==key || pending.Current==key) awaitingCabin.Remove(pending.Player);
        cabins.Remove(key);
        tracked.Remove(key);
        if (!trucks.Remove(key, out var truck)) return;
        levers.Remove(truck.Driver);
        foreach(var actor in actors.Values) if(actor.Current==key) EndPassenger(actor.Player);
        actors.Remove(truck.Driver);
        if (bus.Current.Me == truck.Driver)
        {
            departure = null;
            controls?.Restore();
            recovering = false;
            CanExit = null;
        }
        else if (Local(out var s) && s.Mode == Mode.Riding && s.Current == key)
            Recover("Passenger truck despawned");
    }

    private void Recover(string reason)
    {
        if (recovering || !Local(out var s) || s.Mode == Mode.Driving) return;
        recovering = true;
        controls?.Restore();
        Log(reason + ". Requesting return home.");
        bus.Emit(new Intent(ActionKind.ReturnHome, s.Home));
    }

    private void Clear()
    {
        departure = null;
        controls?.Restore();
        actors.Clear();
        awaitingCabin.Clear();
        cabins.Clear();
        levers.Clear();
        trucks.Clear();
        tracked.Clear();
        feet = null;
        CanExit = null;
        recovering = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var sub in subscriptions) sub.Dispose();
        subscriptions.Clear();
        Clear();
        controls?.Dispose();
    }
}
