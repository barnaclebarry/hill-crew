#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Net;

// Single game-thread writer. No packet can add an actor, truck, seat or cable.
// send(null, ...) broadcasts to compatible peers, including the local host.
internal sealed partial class CrewAuthority
{
    public const int DeadmanMs = 400;
    private const float ParkedMps = .5f, BoardingM = 5, ExitM = 6;
    private readonly uint epoch;
    private readonly Action<int?, object> send;
    private readonly Dictionary<int, uint> highWater = new();
    private readonly Dictionary<int, CrewState> members = new();
    private readonly Dictionary<Truck, TruckView> trucks = new();
    private readonly Dictionary<(Truck, int), (ExitCheck check, long time)> exits = new();
    private readonly Dictionary<Truck, WinchReadback> cables = new();
    private readonly Dictionary<Truck, (Control control, Direction direction, long until)> strokes = new();
    private uint serial;
    private long time;
    internal Func<int,Truck,int,Vec,bool,bool>? ValidateExit { get; set; }

    internal CrewAuthority(uint epoch, Action<int?,object> send)
    {
        this.epoch = epoch;
        this.send = send;
    }

    public void Tick(long now)
    {
        if (now < time) return;
        time = now;
        RefreshContacts();
        ExpireActivities();
        foreach (var pair in strokes.ToArray())
            if (time >= pair.Value.until || !InRange(pair.Value.control.Operator,pair.Key)) Revoke(pair.Key);
        foreach (var pickup in carries.Values.ToArray())
            if (!InRange(pickup.Sender,pickup.Intent.Truck)) Drop(pickup.Sender);
    }

    private static bool Finite(Vec p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    private bool InRange(int player,Truck truck)
    {
        if (!members.TryGetValue(player,out var state) || !trucks.TryGetValue(truck,out var view)) return false;
        return state.Mode == Mode.Walking ? Near(state.Position,view.Position,MaxDistanceM) : state.Current == truck;
    }
    private static bool Near(Vec a, Vec b, float range)
    {
        float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
        return x*x + y*y + z*z <= range*range;
    }

    public void Observe(TruckView view)
    {
        if (view.Truck.Generation == 0 || !Finite(view.Position) || !float.IsFinite(view.SpeedMps)) return;
        if (members.TryGetValue(view.Driver, out var old) && old.Home != view.Truck)
        {
            if (view.Truck.Generation < old.Home.Generation) return;
            Leave(view.Driver);
        }
        if (trucks.TryGetValue(view.Truck, out var other) && other.Driver != view.Driver) return;
        trucks[view.Truck] = view;
        if (!members.ContainsKey(view.Driver)) Home(view.Driver, view.Truck);
    }

    public void Observe(ExitCheck check) => exits[(check.Truck,check.Seat)] = (check,time);

    // A stale preview cannot choose the far door after the player selected the
    // near one. The game session inspects the requested position on this tick.
    // Standalone adapters without a physics callback can only use their own
    // recent safe sample. They cannot authorize an emergency placement.
    private bool TryExit(CrewState member, TruckView truck, Intent intent, out Vec feet)
    {
        feet = intent.Target.World;
        if (intent.Ref > 1 || intent.Cable != 0 || intent.Target.Kind != TargetKind.None ||
            intent.Target.Socket != 0 || intent.Target.ObjectId != 0 || !NoVehicle(intent.Target)) return false;
        if (ValidateExit != null)
            return Finite(feet) && Near(feet,truck.Position,ExitM) &&
                ValidateExit(member.Player,truck.Truck,member.Seat,feet,intent.Ref == 1);
        if (intent.Ref != 0 || !exits.TryGetValue((truck.Truck,member.Seat),out var exit) ||
            time-exit.time > 350 || !exit.check.Safe) return false;
        feet = exit.check.Ground;
        return Finite(feet) && Near(feet,truck.Position,ExitM);
    }

    public bool Observe(int reporter, WinchReadback value)
    {
        if (!trucks.TryGetValue(value.Truck,out var view) || view.Driver != reporter ||
            value.Attached != (value.Cable != 0) ||
            !float.IsFinite(value.LengthM) || value.LengthM < 0 || !float.IsFinite(value.NormalizedTension))
            return false;
        var old = cables.GetValueOrDefault(value.Truck);
        if (old.Cable != value.Cable || !value.Attached) Revoke(value.Truck);
        if (value.Attached && !old.Attached) DropTruck(value.Truck);
        cables[value.Truck] = value;
        return true;
    }

    public void Join(int player)
    {
        // Called only when the transport establishes a *new* session token.
        highWater.Remove(player);
        foreach (var state in members.Values) send(player,state);
        foreach (var value in cables.Values) send(player,value);
        foreach (var stroke in strokes.Values) send(player,stroke.control);
        foreach (var pickup in carries.Values) send(player,new Decision(pickup,true,""));
        foreach (var pose in poses.Values) send(player,pose with { Carrying=carries.ContainsKey(pose.Player) });
        ActivitySnapshot(player);
        SnapshotFalls(player);
    }

    private void Set(CrewState state)
    {
        bool transition=members.TryGetValue(state.Player,out var before);
        members[state.Player] = state;
        send(null, state);
        if (transition) ActivityTransition(before,state);
    }

    private void Home(int player, Truck home)
        => Set(new CrewState(player, Mode.Driving, home, home, 0, trucks[home].Position));

    private void Decide(Request r, bool ok, string why = "")
        => send(ok ? (int?)null : r.Sender, new Decision(r, ok, why));

    public void Leave(int player, Truck expected = default)
    {
        if (expected != default && (!members.TryGetValue(player, out var previous) || previous.Home != expected)) return;
        if (!members.Remove(player, out var member)) return;
        var truck = member.Home;
        ClearActivities(player, truck);
        ForgetOutdoor(player);
        ClearAssignments(player);
        DropTruck(truck);
        Revoke(truck);
        trucks.Remove(truck);
        for (int slot=0;slot<4;slot++) exits.Remove((truck,slot));
        cables.Remove(truck);
        foreach (var rider in members.Values.ToArray())
            if (rider.Current == truck)
            {
                ClearAssignments(rider.Player);
                Home(rider.Player,rider.Home);
            }
        send(null, new MemberLeft(player, truck));
        // Keep the sequence watermark until the session epoch changes.
    }

    private void ClearAssignments(int player)
    {
        contacts.Remove(player);
        falling.Remove(player);
        travel.Remove(player);
        carriedSpeed.Remove(player);
        swimBudget.Remove(player);
        poses.Remove(player);
        Drop(player);
        foreach (var pair in strokes.ToArray())
            if (pair.Value.control.Operator == player) Revoke(pair.Key);
    }

    private void Revoke(Truck truck)
    {
        if (!strokes.Remove(truck, out var old)) return;
        var c = old.control;
        send(trucks[truck].Driver, new DriveWinch(truck, c.Cable, c.Grant, Direction.Neutral, time));
        send(null, new Control(truck, c.Cable, 0, 0));
    }

    // Always pass the actual transport sender, including for loopback. Reject repeats silently:
    // sending a second accepted decision could replay a physical operation.
    public bool Submit(int sender, Request r, long now)
    {
        Tick(now);
        if (r.Epoch != epoch || r.Sender != sender || !members.ContainsKey(sender) ||
            r.Sequence <= highWater.GetValueOrDefault(sender)) return false;
        highWater[sender] = r.Sequence;
        // Preserve unique IDs for D and F even after a peer rejoins and starts again at 1.
        r = r with { Sequence = NextSequence(sender) };
        return Apply(r);
    }

    private bool Apply(Request r)
    {
        bool Reject(string reason) { Decide(r, false, reason); return false; }
        int player = r.Sender;
        var i = r.Intent;
        var key = i.Truck;
        if (!members.TryGetValue(player, out var m) || !trucks.TryGetValue(key, out var truck))
            return Reject("Unknown player or truck");
        if (falling.ContainsKey(player) && i.Kind is not (ActionKind.ReturnHome or ActionKind.CancelHook or
                ActionKind.Stop or ActionKind.Revoke))
            return Reject("Wait until you land");
        int driver = truck.Driver;
        bool owner = driver == player;
        bool parked = Math.Abs(truck.SpeedMps) <= ParkedMps;
        var position = m.Mode == Mode.Walking ? m.Position : trucks[m.Current].Position;
        var readback = cables.GetValueOrDefault(key);
        uint cable = readback.Attached ? readback.Cable : 0;
        var stroke = strokes.GetValueOrDefault(key);
        var c = stroke.control;
        bool matches = c.Grant != 0 && c.Grant == i.Ref && c.Cable == i.Cable;
        switch (i.Kind)
        {
            case ActionKind.Board:
                if (!parked || !Near(position, truck.Position, BoardingM)) return Reject("Approach a parked truck");
                if (m.Mode == Mode.Riding || (m.Mode == Mode.Driving && Math.Abs(trucks[m.Home].SpeedMps) > ParkedMps))
                    return Reject("Exit safely first");
                if (owner)
                {
                    if (i.Seat != 0 || m.Mode != Mode.Walking) return Reject("Driver seat unavailable");
                    ClearAssignments(player);
                    Home(player, key);
                    break;
                }
                var keeper = members[driver];
                if (!PassengerSlot(key,i.Seat) || keeper.Home != key || keeper.Current != key || keeper.Mode == Mode.Riding ||
                    members.Values.Any(x => x.Current == key && x.Mode == Mode.Riding && x.Seat==i.Seat))
                    return Reject("Passenger seat unavailable");
                ClearAssignments(player);
                Set(new CrewState(player, Mode.Riding, m.Home, key, i.Seat, truck.Position));
                break;
            case ActionKind.Exit:
                if (m.Mode == Mode.Walking || m.Current != key || m.Seat != i.Seat || !parked ||
                    !TryExit(m, truck, i, out var feet))
                    return Reject("No safe exit");
                ClearAssignments(player);
                travel[player] = (time,3);
                Set(m with { Mode = Mode.Walking, Seat = -1, Position = feet });
                break;
            case ActionKind.ReturnHome:
                if (key != m.Home) return Reject("Wrong home truck");
                ClearAssignments(player);
                Home(player, key);
                break;
            case ActionKind.TakeHook:
            case ActionKind.Clip:
                if (!parked) return Reject("Park before rigging");
                var problem = InvalidHook(r,m,truck);
                if (problem != null) return Reject(problem);
                if (i.Kind == ActionKind.TakeHook) carries.Add(player,r);
                break;
            case ActionKind.CancelHook:
                if (!carries.TryGetValue(player,out var carry) || carry.Intent.Truck != key)
                    return Reject("No matching hook");
                carries.Remove(player);
                break;
            case ActionKind.ReelIn:
            case ActionKind.PayOut:
                if (cable == 0 || i.Cable != cable) return Reject("Cable changed");
                if (!InRange(player,key)) return Reject("Move closer to the truck");
                var direction = i.Kind == ActionKind.ReelIn ? Direction.In : Direction.Out;
                // The key-down itself starts a stroke. Only subsequent pulses
                // use its ID. Dropped or delayed pulses cannot restart a stroke.
                if (i.Ref == 0)
                {
                    if (c.Grant != 0) return Reject("Winch already moving");
                    if (strokes.Values.Any(x => x.control.Operator == player))
                        return Reject("Release the other winch first");
                    c = new Control(key,cable,checked(++serial),player);
                    send(null,c);
                }
                else if (!matches || c.Operator != player || direction != stroke.direction)
                    return Reject("Winch command expired or direction changed");
                strokes[key] = (c,direction,time+DeadmanMs);
                send(driver,new DriveWinch(key,cable,c.Grant,direction,time+DeadmanMs));
                // A renewal changes only the driver's deadline. Broadcasting an
                // extra Decision for every pulse queues traffic ahead of Stop.
                // Keep the press, release and all rejection notifications.
                if (i.Ref != 0) return true;
                break;
            case ActionKind.Stop:
                if (cable == 0 || i.Cable != cable) return Reject("Cable changed");
                // A quick release can precede the reply to the operator's own
                // press. A losing press must never stop somebody else's stroke.
                if (i.Ref == 0 ? c.Operator != player : !matches || !InRange(player,key))
                    return Reject("Winch command expired");
                Revoke(key);
                break;
            case ActionKind.Revoke:
                if (!matches || !owner && c.Operator != player) return Reject("Winch command expired");
                Revoke(key);
                break;
            case ActionKind.Detach:
                if (cable == 0 || cable != i.Cable || !InRange(player,key) ||
                    (i.Ref != 0 && i.Ref != c.Grant)) return Reject("Cable changed or out of reach");
                Revoke(key);
                break;
            default:
                return Reject("Unsupported action");
        }
        Decide(r, true);
        return true;
    }
}
