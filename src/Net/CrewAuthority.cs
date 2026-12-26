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
    private const int PromptMs = 10000, IdleGrantMs = 30000;
    private const float ParkedMps = .5f, BoardingM = 5, ExitM = 6;
    private readonly uint epoch;
    private readonly Action<int?, object> send;
    private readonly Dictionary<int, uint> highWater = new();
    private readonly Dictionary<int, CrewState> members = new();
    private readonly Dictionary<Truck, TruckView> trucks = new();
    private readonly Dictionary<(Truck, int), (ExitCheck check, long time)> exits = new();
    private readonly Dictionary<int, (Pending value, long until)> prompts = new();
    private readonly Dictionary<Truck, WinchReadback> cables = new();
    private readonly Dictionary<Truck, (Control control, Direction direction, long until)> grants = new();
    private uint serial;
    private long time;

    internal CrewAuthority(uint epoch, Action<int?,object> send)
    {
        this.epoch = epoch;
        this.send = send;
    }

    public void Tick(long now)
    {
        if (now < time) return;
        time = now;
        foreach (var pair in grants.ToArray())
            if (time >= pair.Value.until || !InRange(pair.Value.control.Operator,pair.Key)) Revoke(pair.Key);
        foreach (var pickup in carries.Values.ToArray())
            if (!InRange(pickup.Sender,pickup.Intent.Truck)) Drop(pickup.Sender);
        foreach (var pair in prompts.ToArray())
            if (time >= pair.Value.until) CancelPrompt(pair.Key, "Approval timed out");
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

    public bool Observe(WinchReadback value)
    {
        if (!trucks.ContainsKey(value.Truck) || value.Attached != (value.Cable != 0) ||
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
        foreach (var grant in grants.Values) send(player,grant.control);
        foreach (var pickup in carries.Values) send(player,new Decision(pickup,true,""));
        foreach (var pose in poses.Values) send(player,pose with { Carrying=carries.ContainsKey(pose.Player) });
    }

    private void Set(CrewState state)
    {
        members[state.Player] = state;
        send(null, state);
    }

    private void Home(int player, Truck home)
        => Set(new CrewState(player, Mode.Driving, home, home, 0, trucks[home].Position));

    private void Decide(Request r, bool ok, string why = "")
        => send(ok ? (int?)null : r.Sender, new Decision(r, ok, why));

    private void CancelPrompt(int driver, string why)
    {
        if (prompts.Remove(driver, out var pending)) Decide(pending.value.Request, false, why);
    }

    public void Leave(int player, Truck expected = default)
    {
        if (expected != default && (!members.TryGetValue(player, out var previous) || previous.Home != expected)) return;
        if (!members.Remove(player, out var member)) return;
        var truck = member.Home;
        CancelPrompt(player, "Driver left");
        ClearAssignments(player);
        DropTruck(truck);
        Revoke(truck);
        trucks.Remove(truck);
        exits.Remove((truck,0));
        exits.Remove((truck,1));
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
        travel.Remove(player);
        poses.Remove(player);
        Drop(player);
        foreach (var pair in prompts.ToArray())
            if (pair.Value.value.Request.Sender == player) CancelPrompt(pair.Key, "Requester moved");
        foreach (var pair in grants.ToArray())
            if (pair.Value.control.Operator == player) Revoke(pair.Key);
    }

    private void Revoke(Truck truck)
    {
        if (!grants.Remove(truck, out var old)) return;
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
        if (r.Intent.Kind is ActionKind.Approve or ActionKind.Deny)
        {
            if (!prompts.TryGetValue(sender, out var pending) || pending.value.Id != r.Intent.Ref ||
                r.Intent.Truck != pending.value.Request.Intent.Truck)
            {
                Decide(r, false, "No matching request");
                return false;
            }
            prompts.Remove(sender);
            Decide(r, true);
            if (r.Intent.Kind == ActionKind.Deny) Decide(pending.value.Request, false, "Driver declined");
            else Apply(pending.value.Request, true); // recheck location, seat, target and cable now
            return true;
        }
        return Apply(r, false);
    }

    private bool Apply(Request r, bool approved)
    {
        bool Reject(string reason) { Decide(r, false, reason); return false; }
        int player = r.Sender;
        var i = r.Intent;
        var key = i.Truck;
        if (!members.TryGetValue(player, out var m) || !trucks.TryGetValue(key, out var truck))
            return Reject("Unknown player or truck");
        int driver = truck.Driver;
        bool owner = driver == player;
        bool parked = Math.Abs(truck.SpeedMps) <= ParkedMps;
        var position = m.Mode == Mode.Walking ? m.Position : trucks[m.Current].Position;
        var readback = cables.GetValueOrDefault(key);
        uint cable = readback.Attached ? readback.Cable : 0;
        var c = grants.GetValueOrDefault(key).control;
        bool validGrant = c.Grant != 0 && c.Operator == player && c.Grant == i.Ref && c.Cable == i.Cable;
        bool Prompt()
        {
            if (prompts.ContainsKey(driver) || prompts.Values.Any(x => x.value.Request.Sender == player))
                return Reject("Approval already pending");
            var p = new Pending(checked(++serial), r);
            prompts[driver] = (p, time+PromptMs);
            send(driver,p);
            return true;
        }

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
                if (i.Seat != 1 || members[driver].Mode != Mode.Driving ||
                    members.Values.Any(x => x.Current == key && x.Mode == Mode.Riding))
                    return Reject("Passenger seat unavailable");
                if (!approved) return Prompt();
                ClearAssignments(player);
                Set(new CrewState(player, Mode.Riding, m.Home, key, 1, truck.Position));
                break;
            case ActionKind.Exit:
                if (m.Mode == Mode.Walking || m.Current != key || m.Seat != i.Seat || !parked ||
                    !exits.TryGetValue((key,m.Seat), out var exit) || !exit.check.Safe ||
                    time-exit.time > 350 || !Near(exit.check.Ground, truck.Position, ExitM))
                    return Reject("No safe exit");
                ClearAssignments(player);
                travel[player] = (time,3);
                Set(m with { Mode = Mode.Walking, Seat = -1, Position = exit.check.Ground });
                break;
            case ActionKind.ReturnHome:
                if (key != m.Home) return Reject("Wrong home truck");
                ClearAssignments(player);
                Home(player, key);
                break;
            case ActionKind.TakeHook:
            case ActionKind.Clip:
            case ActionKind.Plant:
                if (!parked) return Reject("Park before rigging");
                var problem = InvalidHook(r,m,truck);
                if (problem != null) return Reject(problem);
                if (!owner && !approved && (i.Kind == ActionKind.Plant ||
                    (i.Kind == ActionKind.Clip && m.Current != key))) return Prompt();
                if (i.Kind == ActionKind.TakeHook) carries.Add(player,r);
                break;
            case ActionKind.CancelHook:
                if (!carries.TryGetValue(player,out var carry) || carry.Intent.Truck != key)
                    return Reject("No matching hook");
                carries.Remove(player);
                CancelPlant(player);
                break;
            case ActionKind.RequestControl:
                if (cable == 0 || cable != i.Cable) return Reject("Cable changed");
                if (c.Grant != 0 && !owner) return Reject("Winch in use");
                if (!InRange(player,key)) return Reject("Operator too far away");
                if (grants.Any(x => x.Key != key && x.Value.control.Operator == player))
                    return Reject("Release the other winch first");
                if (!owner && !approved) return Prompt();
                Revoke(key);
                var control = new Control(key,cable,checked(++serial),player);
                grants[key] = (control,Direction.Neutral,time+IdleGrantMs);
                send(null,control);
                break;
            case ActionKind.ReelIn:
            case ActionKind.PayOut:
            case ActionKind.Stop:
                if (i.Kind == ActionKind.Stop && owner && !validGrant &&
                    (i.Ref == 0 || i.Ref == c.Grant) && i.Cable == cable) { Revoke(key); break; }
                if (!validGrant) return Reject("Control expired");
                var direction = i.Kind == ActionKind.ReelIn ? Direction.In :
                    i.Kind == ActionKind.PayOut ? Direction.Out : Direction.Neutral;
                grants[key] = (c,direction,time+(direction == Direction.Neutral ? IdleGrantMs : DeadmanMs));
                send(driver,new DriveWinch(key,cable,c.Grant,direction,time+DeadmanMs));
                break;
            case ActionKind.Revoke:
                if (!validGrant && (!owner || (i.Cable != 0 && i.Cable != cable) ||
                    (i.Ref != 0 && (i.Ref != c.Grant || i.Cable != c.Cable))))
                    return Reject("No control");
                Revoke(key);
                break;
            case ActionKind.Detach:
                if (cable == 0 || cable != i.Cable || (!owner && !validGrant)) return Reject("No control");
                Revoke(key);
                break;
            default:
                return Reject("Unsupported action");
        }
        Decide(r, true);
        return true;
    }
}
