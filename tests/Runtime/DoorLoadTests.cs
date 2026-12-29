using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.VehicleActions;
using UnityEngine;

internal static partial class RagdollTests
{
    // The parked and second door holds measured .384 and .471 m at a
    // 1.02 m handle. Reaching from farther away moves the actual animated
    // mass center across the line between the planted boots.
    private static void DoorLoad(Action<bool,string> check,float distance)
    {
        var truck=new Truck(141,1);
        var car=new Car();
        var body=car.cachedRigidbody;
        const float half=.89544f,height=1.02f;
        body.position=new(0,.12f,0);
        body.speed=0;
        body.angularVelocity=default;
        using var crew=new CrewBus(new Frame(1,1,true,0,.02f));
        using var port=new UnityFootPort(crew);
        using var walker=new WalkerModule(port);
        using var loads=new RiderLoadModule(walker);
        walker.Bind(crew);
        walker.FallRig=new FallRig(walker.ImpactRig,walker.FallWorld);
        loads.Bind(crew);
        int off=0;
        crew.On<RiderOff>(_=>off++);
        crew.Track(truck,car);
        crew.Emit(new TruckView(truck,1,new(0,.12f,0),0));
        crew.Emit(new CrewState(1,Mode.Driving,truck,truck,0,default));
        var prior=Physics.Exterior;
        object rail=new { transform=new {name="Door_Handle"} };
        var hand=new GripContact(truck,GripPart.Door,new(half,.90f,.262f),new(1,0,0));
        var pose=new Pose(2,new(half+distance,0,.262f),-90,0,false){Grip=hand};
        try
        {
            Physics.Exterior=(o,d,length)=>
            {
                if(d.x<-.95f && MathF.Abs(o.z-body.position.z-.262f)<.20f && MathF.Abs(o.y-height)<.08f)
                    return new RaycastHit(new(half,o.y,o.z),new(1,0,0),body,rail);
                return d.y<-.99f && o.y>=0 && o.y<=length ? new RaycastHit(new(o.x,0,o.z),new(0,1,0),null) : null;
            };
            crew.Emit(new CrewState(2,Mode.Walking,new(202,1),new(202,1),-1,pose.Position));
            crew.Emit(new RemotePose(pose));
            for(int n=1;n<=30;n++)
            {
                if (n%5==0) crew.Emit(new RemotePose(pose));
                crew.Advance(crew.Current with {NowMs=n*20});
                int before=body.Loads;
                walker.FixedImpact(n*.02);
                walker.FixedSupport();
                loads.FixedLoad(n*.02);
                loads.FixedLoad(n*.02);
                check(body.Loads-before<=1,"a door brace cannot double an existing load");
            }
            check(walker.Bearing(2,out var bearing) && bearing.Ground.HasValue,"grounded human at the door");
            bool pressed=loads.TryWeight(2,out var load);
            if(distance<.50f)
            {
                check(!pressed && body.Loads==0 && off==0,"hips behind the boots contribute no downward pressure");
                return;
            }
            check(pressed && load.Fraction is >0 and <.25f &&
                MathF.Abs(load.Newtons-80*9.81f*load.Fraction)<.01f && load.EffectivePoint==load.Contact &&
                MathF.Abs(load.Contact.X-half)<.001f && load.Center!=load.Contact &&
                body.Loads==30 && off==0,"one partial force at the actual handle, not a second full body");
            body.position=body.position with {z=.10f};
            body.speed=1;
            crew.Advance(crew.Current with {NowMs=620});
            loads.FixedLoad(.62);
            check(loads.TryWeight(2,out var moving) && moving.Fraction is >0 and <1 &&
                moving.Contact.Z>load.Contact.Z+.09f && moving.Velocity.Z==1 &&
                body.Loads==31 && off==0,"moving door carries a partial reaction while still in reach");
            body.position=body.position with {z=.70f};
            crew.Advance(crew.Current with {NowMs=640});
            loads.FixedLoad(.64);
            crew.Emit(new GripReleased(2,hand,default));
            check(!loads.TryWeight(2,out _) && body.Loads==31 && off==1,
                "departing vehicle leaves the person on the ground without a hanging load");
        }
        finally { Physics.Exterior=prior; }
    }
}
