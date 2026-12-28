#nullable enable
using System;
using HillCrew.V1;
using static HillCrew.Seats.SeatLayout;

namespace HillCrew.Seats;

internal readonly record struct CabStatus(string Driver, string Passenger, bool DriverAway = false)
{
    internal string Label(int seat) => seat==0 ? $"Driver {Driver}" : $"Passenger {Passenger}";
    public override string ToString() => $"{Label(0)}   /   {Label(1)}";
}

internal readonly record struct DoorTag(Truck Truck, int Seat, Vec World);

public sealed partial class SeatModule
{
    // Read the same confirmed actors and truck generations used by UseDoor.
    // A pending local change is a temporary caption, never an occupancy grant.
    internal CabStatus? Occupancy(Truck key, Intent? request = null)
    {
        if (!trucks.TryGetValue(key, out var truck)) return null;
        if (!actors.TryGetValue(truck.Driver, out var owner) || owner.Home != key)
            return new CabStatus("syncing", "syncing");
        int? passenger = null;
        bool disputed = false;
        foreach (var actor in actors.Values)
        {
            if (actor.Mode != Mode.Riding || actor.Current != key || actor.Seat != 1 ||
                !trucks.TryGetValue(actor.Home, out var home) || home.Driver != actor.Player) continue;
            if (passenger.HasValue) { disputed = true; break; }
            passenger = actor.Player;
        }
        bool driving = owner.Mode == Mode.Driving && owner.Current == key;
        string left = driving ? $"P{owner.Player}" : $"P{owner.Player} away";
        string right = disputed ? "switching" : passenger.HasValue ? $"P{passenger}" :
            FreeSeat(truck) ? "empty" : "unavailable";
        bool here = request?.Truck == key;
        if (owner.Player == bus.Current.Me && (driving && SuppressDriving || here && request?.Seat == 0))
            left = "switching";
        if (here && request?.Seat==1 && (!passenger.HasValue || passenger == bus.Current.Me))
            right = "switching";
        return new CabStatus(left, right, !driving);
    }

    // A full seat still needs a label. This read-only marker never enters the
    // action list. The actual E press still goes through Door and UseDoor.
    internal DoorTag? NearestDoor()
    {
        if (recovering || !Local(out var walker) || walker.Mode != Mode.Walking) return null;
        var from = feet ?? walker.Position;
        float best = Layout.Reach;
        DoorTag? tag = null;
        foreach (var truck in trucks.Values)
        {
            if (MathF.Abs(truck.SpeedMps)>Parked || Distance(from,truck.Position)>5 ||
                !Transform(truck,out var world,out var angles)) continue;
            for (int seat = 0; seat < 2; seat++)
            {
                var sill = World(world,angles,seat == 0 ? Layout.LeftDoor : Layout.RightDoor);
                float d = Distance(from,sill);
                if (!float.IsFinite(d) || d>best) continue;
                best = d;
                tag = new DoorTag(truck.Truck,seat,World(sill,angles,new Vec(0,.85f,0)));
            }
        }
        return tag;
    }
}
