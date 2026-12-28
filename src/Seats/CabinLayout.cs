#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Seats.SeatLayout;

namespace HillCrew.Seats;

// Measure once per vehicle generation. A long wheelbase, cargo bed or rear
// axle does not establish a second row. Look for actual cabin geometry.
internal sealed class CabinLayout
{
    internal enum Part { Seat, Door, Window }
    internal readonly record struct Landmark(Part Kind, Vec Local);
    internal readonly CabinSeat[] Slots;
    internal readonly Landmark[] Evidence;
    internal readonly bool Complete;
    internal readonly string Basis;
    private CabinLayout(CabinSeat[] slots,Landmark[] evidence,string basis,bool complete)
    { Slots=slots; Evidence=evidence; Basis=basis; Complete=complete; }

    internal static CabinLayout Read(Truck truck,object? vehicle,SeatLayout fallback)
    {
        var points=new List<Landmark>();
        int visited=0,active=0;
        bool complete=true;
        try
        {
            var root=Live.Get(vehicle,"transform");
            if(!Live.Alive(root)) complete=false;
            else Scan(root!,0);

            void Scan(object node,int depth)
            {
                if(!complete) return;
                // The stock truck includes thousands of unused trim nodes.
                // Inactive parents cannot have active children. Skip their
                // whole branch before reading names, renderers or children.
                if(++visited>4096 || Live.Get(Live.Get(node,"gameObject"),"activeInHierarchy") is not bool enabled)
                { complete=false; return; }
                if(!enabled) { if(depth==0) complete=false; return; }
                if(++active>768 || depth>18 || Live.Get(node,"childCount") is not int n || n<0 || n>4096-visited)
                { complete=false; return; }
                if(depth>0 && Live.Get(node,"name") is string label && Kind(label) is Part part)
                {
                    var renderer=Live.Component(node,Live.TypeOf("UnityEngine.Renderer"));
                    var center=Live.Get(Live.Get(renderer,"bounds"),"center") ?? Live.Get(node,"position");
                    if(Live.Get(renderer,"enabled") is not false &&
                        Live.TryPosition(Live.Call(root,"InverseTransformPoint",center),out var p) && Valid(p))
                    {
                        if(points.Count==64) { complete=false; return; }
                        points.Add(new(part,p));
                    }
                }
                for(int i=0;i<n && complete;i++)
                    if(Live.Call(node,"GetChild",i) is object child) Scan(child,depth+1);
                    else complete=false;
            }
        }
        catch(Exception) { complete=false; }
        return Resolve(truck,fallback,points.ToArray(),complete);
    }

    internal static Part? Kind(string name)
    {
        string n=name.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant();
        if(n.Contains("seatbelt") || n.Contains("handle") || n.Contains("hinge") ||
            n.Contains("rack") || n.Contains("trigger") || n.Contains("collider") ||
            n.Contains("spare") || n.Contains("cargo") || n.Contains("mirror")) return null;
        if(n.Contains("seat") || n.Contains("driverchair") || n.Contains("passengerchair") ||
            n.Contains("frontchair") || n.Contains("rearchair")) return Part.Seat;
        if(n.Contains("window") || n.Contains("sideglass") || n.Contains("doorglass")) return Part.Window;
        if(n.Contains("door")) return Part.Door;
        return null;
    }

    internal static CabinLayout Resolve(Truck truck,SeatLayout fallback,Landmark[] points,bool complete)
    {
        var front=new[]{Make(0,fallback.Driver,fallback.LeftDoor),Make(1,fallback.Passenger,fallback.RightDoor)};
        CabinSeat Make(int slot,Vec seat,Vec door) => new(truck,slot,seat,door,seat with {Y=seat.Y+.65f});
        CabinLayout Two() => new(front,points,"front",complete);
        if(!complete) return Two();
        var pairs=new List<(Part kind,Vec left,Vec right)>();
        foreach(var a in points)
        foreach(var b in points)
        {
            if(a.Kind!=b.Kind || !Valid(a.Local) || !Valid(b.Local)) continue;
            var l=a.Local;
            var r=b.Local;
            bool seat=a.Kind==Part.Seat;
            float min=seat ? .28f : .65f, max=seat ? .85f : 1.6f;
            if(-l.X<min || r.X<min || -l.X>max || r.X>max ||
                MathF.Abs(l.X+r.X)>.18f || MathF.Abs(l.Z-r.Z)>.18f ||
                MathF.Abs(l.Y-r.Y)>.20f || l.Y is <.10f or >2.5f || r.Y is <.10f or >2.5f ||
                seat && (l.Y>1.5f || r.Y>1.5f) ||
                MathF.Abs(l.Z)>3 || MathF.Abs(r.Z)>3) continue;
            pairs.Add((a.Kind,l,r));
        }

        // An independent seat pair at each row fixes the hip points. If
        // there are no exposed cushions, require both door pairs with
        // corresponding side windows to distinguish rear doors from a bed.
        static bool Above(Vec glass,Vec door) => MathF.Abs(glass.Z-door.Z)<.28f &&
            MathF.Abs(glass.X-door.X)<.25f && glass.Y>door.Y+.12f;
        bool HasGlass(Vec left,Vec right) => pairs.Exists(pair=>pair.kind==Part.Window &&
            Above(pair.left,left) && Above(pair.right,right));
        CabinLayout? measured=null;
        foreach(var kind in new[]{Part.Seat,Part.Door})
        foreach(var first in pairs)
        {
            bool cushions=kind==Part.Seat;
            if(first.kind!=kind || first.left.Z is <-.4f or >1.35f || !cushions && !HasGlass(first.left,first.right)) continue;
            string source=cushions ? "seats" : "doors+glass";
            measured??=new(new[]{Fit(0,first.left),Fit(1,first.right)},points,source,true);
            foreach(var rear in pairs)
            {
                if(rear.kind!=kind || first.left.Z-rear.left.Z is <.68f or >1.55f ||
                    first.right.Z-rear.right.Z is <.68f or >1.55f ||
                    MathF.Abs(first.left.Y-rear.left.Y)>.34f || !cushions && !HasGlass(rear.left,rear.right)) continue;
                return new(new[]{Fit(0,first.left),Fit(1,first.right),Fit(2,rear.left),Fit(3,rear.right)},
                    points,source,true);
            }

            CabinSeat Fit(int i,Vec point)
            {
                var door=i%2==0 ? fallback.LeftDoor : fallback.RightDoor;
                var seat=i%2==0 ? fallback.Driver : fallback.Passenger;
                if(cushions)
                {
                    seat=point;
                    foreach(var pair in pairs)
                    {
                        if(pair.kind!=Part.Door) continue;
                        var measured=i%2==0 ? pair.left : pair.right;
                        if(MathF.Abs(measured.Z-point.Z)<.28f && MathF.Abs(measured.X)>MathF.Abs(point.X)+.12f)
                            door=door with {X=measured.X};
                    }
                }
                else
                {
                    door=door with {X=point.X};
                    seat=seat with {X=point.X*.43f,Z=point.Z};
                }
                return Make(i,seat,door with {Z=point.Z});
            }
        }
        return measured??Two();
    }
}
