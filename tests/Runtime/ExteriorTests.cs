using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using V=System.Numerics.Vector3;

namespace Il2Cpp
{
    public sealed class VehicleCustomizationController
    {
        public object CurrentCarInfo {get;set;}
    }
}

// Projected game types and a controlled collider strip. This does not assert
// which stock trucks have an open bed or a named accessory in the game.
internal static class ExteriorTests
{
    private static int passed;
    private static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
        passed++;
    }

    private sealed class Body : UnityEngine.Object
    {
        public Vector3 position=new(3,.2f,10);
        public Quaternion rotation=new(0,0,0,1);
        public Vector3 Velocity=new(0,0,0);
        public Vector3 GetPointVelocity(Vector3 at) => Velocity;
    }
    private sealed class Vehicle
    {
        public Body cachedRigidbody=new();
        public Il2Cpp.VehicleCustomizationController Details=new();
        public object GetComponent(Type t) => t==Details.GetType() ? Details : null;
        public void Bed(bool value) => Details.CurrentCarInfo=new {
            hasBed=value, CarColliderBounds=new { center=new Vector3(0,.8f,0),extents=new Vector3(1,.95f,2.4f) }
        };
    }

    public static int Run()
    {
        passed=0;
        try
        {
            foreach (int me in new[]{1,2}) { Pickup(me); BankedPickup(me); Grip(me); }
        }
        finally { Physics.Exterior=null; }
        return passed;
    }

    private static void Pickup(int me)
    {
        using var bus=new CrewBus(new Frame(1,me,me==1,0,.02f));
        var truck=new Truck((uint)(10+me),1);
        var vehicle=new Vehicle();
        var body=vehicle.cachedRigidbody;
        bus.Track(truck,vehicle);
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        walker.Bind(bus);
        bus.Emit(new TruckView(truck,me,new Vec(3,.2f,10),0));
        var floor=new RideContact(truck,new Vec(.1f,.65f,-.72f),new Vec(0,1,0));
        float arch=0,tail=8f;
        bool walls=true,cargo=false;
        Physics.Exterior=(o,d,length)=>
        {
            bool left=d.x<-.5f;
            if (MathF.Abs(d.x)>.5f && walls) return new RaycastHit(new Vector3(left?2.2f:3.8f,o.y,o.z),
                new Vector3(-d.x,0,0),body);
            if (d.z<-.5f) return new RaycastHit(new Vector3(o.x,o.y,tail),new Vector3(0,0,1),body);
            if (d.y>-.95f) return null;
            float y=.85f+(o.x>3.2f ? arch : 0);
            return o.y>=y && o.y-y<length ? new RaycastHit(new Vector3(o.x,y,o.z),
                new Vector3(0,1,0),cargo && o.z<9 ? new object() : body) : null;
        };
        Check(!walker.IsBed(floor),"unknown vehicle");
        vehicle.Bed(false);
        Check(!walker.IsBed(floor),"no bed in stock vehicle definition");
        vehicle.Bed(true);
        Check(walker.IsBed(floor),"same-body pads, rails and open space to tailgate");
        Check(!walker.IsBed(floor with {LocalPoint=new Vec(0,.65f,.6f)}),"no cabin seating by bed toggle");
        Check(!walker.IsBed(floor with {LocalPoint=new Vec(0,1.70f,-.70f)}),"pickup roof excluded");
        walls=false;
        Check(!walker.IsBed(floor),"no chair on exposed platform");
        walls=true;
        arch=.18f;
        Check(!walker.IsBed(floor),"arch under boot");
        arch=0;
        tail=8.8f;
        Check(!walker.IsBed(floor),"closed tailgate too close");
        tail=8f;
        cargo=true;
        Check(!walker.IsBed(floor),"cargo in boot space");
        cargo=false;
        bus.Forget(truck);
        Check(!walker.IsBed(floor),"anchor cannot outlast vehicle");
    }

    private static void BankedPickup(int me)
    {
        using var bus=new CrewBus(new Frame(1,me,me==1,0,.02f));
        var truck=new Truck((uint)(30+me),1);
        var vehicle=new Vehicle();
        vehicle.Bed(true);
        bus.Track(truck,vehicle);
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        walker.Bind(bus);
        // Turn the body independently of the last TruckView. Build the test
        // planes analytically so the expected hits don't reuse the adapter.
        bus.Emit(new TruckView(truck,me,new Vec(3,.2f,10),0));
        const float pitch=.20f,roll=.12f;
        float cp=MathF.Cos(pitch),sp=MathF.Sin(pitch),cr=MathF.Cos(roll),sr=MathF.Sin(roll);
        var right=new V(sp*sr,cp*sr,-cr);
        var up=new V(sp*cr,cp*cr,sr);
        var rear=new V(-cp,sp,0);
        var body=vehicle.cachedRigidbody;
        var q=System.Numerics.Quaternion.CreateFromYawPitchRoll(MathF.PI/2,pitch,roll);
        body.rotation=new Quaternion(q.X,q.Y,q.Z,q.W);
        body.Velocity=new Vector3(.30f,.02f,-.50f);
        static V Read(Vector3 p) => new(p.x,p.y,p.z);
        static Vector3 Write(V p) => new(p.X,p.Y,p.Z);
        var rack=new {transform=new {name="Roof_Rack"}};
        bool foreignBoot=false,foreignRail=false,foreignPalm=false;
        Physics.Exterior=(origin,direction,length)=>
        {
            var o=Read(origin)-Read(body.position);
            var d=Read(direction);
            float side=V.Dot(o,right),aft=V.Dot(o,rear);
            RaycastHit? Plane(V normal,float level,bool other,object part=null)
            {
                float t=(level-V.Dot(o,normal))/V.Dot(d,normal);
                return t>=0 && t<=length ? new RaycastHit(Write(Read(origin)+d*t),Write(normal),
                    other ? new object() : body,part) : null;
            }
            if (V.Dot(d,up)<-.999f) return Plane(up,.65f,foreignBoot && side>.1f && aft>1.2f);
            if (V.Dot(d,right)<-.999f) return Plane(right,-.8f,foreignRail);
            if (V.Dot(d,right)>.999f) return Plane(-right,-.8f,false);
            if (V.Dot(d,rear)>.999f) return Plane(-rear,-2.2f,false);
            if (V.Dot(d,rear)<-.999f) return Plane(rear,2.2f,foreignPalm && side>.08f,rack);
            return null;
        };
        var bed=new RideContact(truck,new Vec(0,.65f,-.72f),new Vec(0,1,0));
        var hold=new GripContact(truck,GripPart.RoofRack,new Vec(0,1.45f,-2.2f),new Vec(0,0,-1));
        Check(walker.IsBed(bed),"rotated floor, rails and tailgate are measured in truck space");
        foreignBoot=true;
        Check(!walker.IsBed(bed),"a single boot on another truck cannot complete the floor");
        foreignBoot=false;
        foreignRail=true;
        Check(!walker.IsBed(bed),"nearby cargo cannot substitute for a missing rail");
        foreignRail=false;
        var obstruction=Physics.OverlapBank;
        try
        {
            Physics.OverlapBank=(from,radius)=>V.Dot(Read(from)-Read(body.position),rear)>1.20f;
            Check(!walker.IsBed(bed),"clear pads cannot seat a rider with cargo across the shins");
        }
        finally { Physics.OverlapBank=obstruction; }
        body.position=new Vector3(4,.3f,8);
        var expected=Read(body.position)+up*1.45f+rear*2.2f;
        Check(walker.IsBed(bed) && walker.ResolveGrip(hold,out var at,out var n,out var speed) &&
            V.Distance(expected,new V(at.X,at.Y,at.Z))<.001f && V.Distance(rear,new V(n.X,n.Y,n.Z))<.001f &&
            speed==new Vec(.30f,.02f,-.50f),"the same moved pickup supports both boot pads and the rack");
        foreignPalm=true;
        Check(!walker.ResolveGrip(hold,out _,out _,out _),"one foreign palm invalidates a matching center hit");
        foreignPalm=false;
        var replacement=truck with {Generation=2};
        bus.Forget(truck);
        bus.Track(replacement,vehicle);
        bus.Emit(new TruckView(replacement,me,new Vec(4,.3f,8),90));
        Check(!walker.IsBed(bed) && !walker.ResolveGrip(hold,out _,out _,out _) &&
            walker.IsBed(bed with {Truck=replacement}) &&
            walker.ResolveGrip(hold with {Truck=replacement},out _,out _,out _),
            "a reused body and network id still require a fresh generation");
    }

    private static void Grip(int me)
    {
        using var bus=new CrewBus(new Frame(1,me,me==1,0,.02f));
        var truck=new Truck((uint)(10+me),1);
        var vehicle=new Vehicle();
        vehicle.Bed(true);
        var body=vehicle.cachedRigidbody;
        bus.Track(truck,vehicle);
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        walker.Bind(bus);
        var key=new TruckView(truck,me,new Vec(3,.2f,10),0);
        bus.Emit(key);
        var sensor=(IGripSurvey)port;
        bool clear=true,wide=true;
        float face=1.0f;
        object child=null;
        Physics.Exterior=(o,d,length)=>
        {
            bool front=d.z<-.95f;
            bool side=d.x<-.95f;
            if (!front && !side || !wide && MathF.Abs(o.x-body.position.x)>.12f) return null;
            float z=body.position.z+face;
            float x=body.position.x+1;
            float distance=front ? o.z-z : o.x-x;
            if (distance<0 || distance>length) return null;
            var point=front ? new Vector3(o.x,o.y,z) : new Vector3(x,o.y,o.z);
            return new RaycastHit(point,front ? new Vector3(0,0,1) : new Vector3(1,0,0),
                clear ? body : new object(),child);
        };
        var feet=new Vec(3,.2f,11.4f);
        var actor=new Pose(me,feet,180,0,false);
        Check(!sensor.Find(actor,actor.Yaw,false,out _),"plain body without part evidence");
        foreach (var (name,kind) in new[]{("Door_Handle",GripPart.Door),("Metal-Bumper",GripPart.Bumper),
            ("Rear Ladder",GripPart.Ladder),("Cab RollBar",GripPart.RollBar),("Roof_Rack",GripPart.RoofRack)})
        {
            child=new { transform=new { name } };
            Check(sensor.Find(actor,actor.Yaw,false,out var hit) && hit.Contact.Part==kind &&
                hit.Contact.Truck==truck && hit.Contact.LocalNormal==new Vec(0,0,1),
                "ray identifies the actual named accessory");
            var origin=body.position;
            body.position=origin with {x=origin.x+.32f,z=origin.z+.06f};
            body.Velocity=new Vector3(.20f,0,.1f);
            Check(walker.ResolveGrip(hit.Contact,out var at,out var normal,out var speed) &&
                MathF.Abs(at.X-3.32f)<.001f && MathF.Abs(at.Z-11.06f)<.001f &&
                normal==new Vec(0,0,1) && speed==new Vec(.20f,0,.1f),"world contact tracks the native body");
            body.position=origin;
            wide=false;
            Check(!sensor.Read(hit.Contact,out _),"single palm cannot support a two-handed hold");
            wide=true;
            clear=false;
            Check(!sensor.Read(hit.Contact,out _),"another body's collider cannot validate the grip");
            clear=true;
            child=null;
            Check(!sensor.Read(hit.Contact,out _),"part disappeared from the tracked truck");
        }
        face=2.4f;
        var low=actor with { Position=new Vec(3,.05f,12.81f),Crouched=true };
        Check(sensor.Find(low,180,false,out var bumper) && bumper.Contact.Part==GripPart.Bumper,
            "unnamed bumper must coincide with a measured lower end face");
        var beside=actor with {Position=new Vec(4.40f,.2f,10)};
        Check(!sensor.Find(beside,-90,false,out _),"generic side panel does not invent a sill");
        bus.Emit(new CabinSeat(truck,1,new Vec(.45f,.84f,0),new Vec(1.1f,.15f,0),new Vec(.45f,1.4f,0)));
        Check(sensor.Find(beside,-90,false,out var handle) && handle.Contact.Part==GripPart.Door,
            "known cabin sill with actual panel at hand height");
        bus.Forget(truck);
        Check(!sensor.Read(handle.Contact,out _),"tracker removal invalidates the old handhold");
    }
}
