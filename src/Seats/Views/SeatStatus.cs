#nullable enable
using System;
using HillCrew.V1;
using static HillCrew.Seats.SeatLayout;

namespace HillCrew.Seats;

internal readonly record struct CabStatus(string Driver, string Passenger, bool DriverAway = false,
    string? RearLeft=null,string? RearRight=null)
{
    internal string Label(int seat) => seat switch
    {
        0=>$"Driver {Driver}", 1=>RearLeft==null ? $"Passenger {Passenger}" : $"Front {Passenger}",
        2 when RearLeft!=null=>$"Rear left {RearLeft}", 3 when RearRight!=null=>$"Rear right {RearRight}",
        _=>""
    };
    public override string ToString() => RearLeft==null ? $"{Label(0)}   /   {Label(1)}" :
        $"{Label(0)}   /   {Label(1)}   /   {Label(2)}   /   {Label(3)}";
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
        bool here = request?.Truck == key;
        string Rider(int seat)
        {
            int? passenger = null;
            foreach (var actor in actors.Values)
            {
                if (!ValidRider(actor.Player,key,seat)) continue;
                if (passenger.HasValue) return "switching";
                passenger = actor.Player;
            }
            if (here && request?.Seat==seat && (!passenger.HasValue || passenger == bus.Current.Me))
                return "switching";
            return passenger.HasValue ? $"P{passenger}" : FreeSeat(truck,seat) ? "empty" : "unavailable";
        }
        bool driving = owner.Mode == Mode.Driving && owner.Current == key;
        string left = driving ? $"P{owner.Player}" : $"P{owner.Player} away";
        if (owner.Player == bus.Current.Me && (driving && SuppressDriving || here && request?.Seat == 0))
            left = "switching";
        return Capacity(key)==4 ? new CabStatus(left,Rider(1),!driving,Rider(2),Rider(3)) :
            new CabStatus(left,Rider(1),!driving);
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
            for (int seat = 0; seat < Capacity(truck.Truck); seat++)
            {
                var sill = World(world,angles,cabins[truck.Truck].Slots[seat].LocalDoor);
                float d = Distance(from,sill);
                if (!float.IsFinite(d) || d>best) continue;
                best = d;
                tag = new DoorTag(truck.Truck,seat,World(sill,angles,new Vec(0,.85f,0)));
            }
        }
        return tag;
    }
}
