using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Replay only the shape and position evidence. No names, assets, model
// identifiers, account details, or raw hierarchy paths are recorded.
internal static class CabinCapacityTrial
{
    internal static object Sample(GameSession active)
    {
        try
        {
            var host=active?.Host;
            if (host?.Complete!=true || Live.Get(active,"self") is not CrewState me ||
                me.Player!=host.Bus.Current.Me || host.Module<SeatModule>() is not SeatModule seats ||
                Live.Get(seats,"trucks") is not Dictionary<Truck,TruckView> trucks ||
                Live.Get(seats,"actors") is not Dictionary<int,CrewState> actors) return null;
            var cars=new List<object>();
            foreach (var v in trucks.Values)
            {
                var truck=v.Truck;
                var root=Live.Get(host.Bus.FindTruck(truck),"transform");
                var layout=Live.Call(seats,"Cabin",truck);
                if (!Live.Alive(root) || Live.Get(layout,"Slots") is not CabinSeat[] slots) continue;
                var occupants=new List<object>();
                foreach (var actor in actors.Values)
                    if (actor.Mode!=Mode.Walking && actor.Current==truck)
                        occupants.Add(new { player=actor.Player,seat=actor.Seat,mode=actor.Mode.ToString() });
                var landmarks=new List<object>();
                if (Live.Get(layout,"Evidence") is Array points)
                    foreach (var item in points)
                        if (Live.Get(item,"Local") is Vec local)
                            landmarks.Add(new { kind=Live.Get(item,"Kind").ToString(),point=local });
                Vec? camera=null;
                if (me.Current==truck && me.Mode!=Mode.Walking && Camera.main!=null &&
                    Live.TryPosition(Live.Call(root,"InverseTransformPoint",Camera.main.transform.position),out var eye))
                    camera=eye;
                cars.Add(new
                {
                    id=truck.NetworkId,generation=truck.Generation,driver=v.Driver,count=slots.Length,
                    measured=Live.Get(layout,"Complete") is true,basis=Live.Get(layout,"Basis") as string,
                    slots,landmarks,occupants,camera,caption=active.SeatStatus(truck)
                });
            }
            return new
            {
                me=me.Player,seat=me.Seat,mode=me.Mode.ToString(),current=me.Current.NetworkId,
                generation=me.Current.Generation,clear=seats.CanExit,cars
            };
        }
        catch(Exception e) { return new { issue=e.GetBaseException().GetType().Name }; }
    }
}
