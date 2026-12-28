#nullable enable
using HillCrew.Seats;
using HillCrew.V1;

internal static partial class Spec
{
    private static void OccupancyTests()
    {
        using var guest = new Peer(2);
        using var host = new Peer(1);
        void Both<T>(T value) { host.Bus.Emit(value); guest.Bus.Emit(value); }
        void Status(Truck key, string left, string right)
        {
            var labels=new CabStatus(left,right,left.EndsWith(" away",System.StringComparison.Ordinal));
            Check(guest.Module.Occupancy(key)==labels && host.Module.Occupancy(key)==labels,
                $"Both clients agree on {labels}");
        }
        Status(T1,"P1","empty");
        Both(Walk with { Current=T2 });
        Status(T2,"P2 away","empty");
        Check(guest.Module.NearestDoor() is { Truck:var target, Seat:1, World:var point } &&
            target==T1 && point==new Vec(1.1f,1,.25f),"the label uses the actual passenger door handle");
        var request = new Intent(ActionKind.Board,T1,1);
        Check(guest.Module.Occupancy(T1,request)?.Passenger=="switching" &&
            host.Module.Occupancy(T1)?.Passenger=="empty","a local request cannot reserve the remote seat");
        Both(new Decision(new Request(3,2,1,request),true,""));
        Status(T1,"P1","empty");
        Both(Ride);
        Both(Ride);
        Status(T1,"P1","P2");
        Status(T2,"P2 away","unavailable");
        Check(guest.Module.NearestDoor()==null,"an occupant does not see exterior seat tags");
        var third = new Truck(103,1);
        Both(new TruckView(third,3,new Vec(6,0,0),0));
        var walker = new CrewState(3,Mode.Walking,third,third,-1,default);
        Both(walker);
        Both(new Decision(new Request(3,3,1,request),false,"Passenger seat unavailable"));
        Status(T1,"P1","P2");
        Check(host.Module.Occupancy(T1,request)?.Passenger=="P2","a competing request never hides the occupant");
        Both(walker with {Mode=Mode.Riding,Current=T1,Seat=1});
        Status(T1,"P1","switching");
        Both(walker);
        Status(T1,"P1","P2");
        Both(Walk with { Current=T1 });
        Status(T1,"P1","empty");
        Both(Driver with {Mode=Mode.Walking,Seat=-1});
        Status(T1,"P1 away","empty");
        Both(Driver with {Mode=Mode.Riding,Current=third,Seat=1});
        Status(T1,"P1 away","unavailable");
        var next=T1 with { Generation=2 };
        Both(Truck1 with { Truck=next });
        Both(Truck1);
        Check(guest.Module.Occupancy(T1)==null && host.Module.Occupancy(T1)==null,
            "a stale truck observation never revives its old door");
        Status(next,"syncing","syncing");
        Both(Driver with {Home=next,Current=next});
        Status(next,"P1","empty");
        Both(new MemberLeft(1,next));
        Check(guest.Module.Occupancy(next)==null,"departure removes both labels");
    }
}
