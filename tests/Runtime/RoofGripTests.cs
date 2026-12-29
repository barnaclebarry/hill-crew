using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using HillCrew.VehicleActions;
using UnityEngine;

internal static partial class RagdollTests
{
    private static void RoofReach(Action<bool,string> check)
    {
        var truck=new Truck(141,1);
        var car=new Car();
        var body=car.cachedRigidbody;
        body.position=new(0,.10f,0);
        body.speed=0;
        body.angularVelocity=default;
        using var bus=new CrewBus(new Frame(1,2,false,0,.02f));
        bus.Register<IWalkingInput>(new GrabJump());
        using var port=new UnityFootPort(bus);
        using var walker=new WalkerModule(port);
        using var loads=new RiderLoadModule(walker);
        walker.Bind(bus);
        walker.FallRig=new FallRig(walker.ImpactRig,walker.FallWorld);
        loads.Bind(bus);
        bus.Track(truck,car);
        bus.Emit(new TruckView(truck,1,new(0,.10f,0),0));
        bus.Emit(new CrewState(1,Mode.Driving,truck,truck,0,default));
        bus.Emit(new CrewState(2,Mode.Walking,new(143,1),truck,-1,new(0,0,-1.27f)));
        var old=Physics.Exterior;
        var prior=Physics.Ceiling;
        var other=new Body();
        object named=new { transform=new {name="Roof_Rack"} };
        object face=new { transform=new {name="CabinPanel"} };
        string mode="Lip";
        float cap=1.995f;
        Pose pose=default;
        int drops=0,off=0;
        bus.On<LocalPose>(p=>pose=p.Value);
        bus.On<GripReleased>(_=>drops++);
        bus.On<RiderOff>(_=>off++);
        float PalmGap(HumanRig rig)
        {
            float Gap(Vec p,float x) => MathF.Sqrt((p.X-x)*(p.X-x)+
                (p.Y-1.968f)*(p.Y-1.968f)+(p.Z+.93f)*(p.Z+.93f));
            return MathF.Max(Gap(rig.LeftPalm.World,-.17f),Gap(rig.RightPalm.World,.17f));
        }
        int n=0;
        void Next(int frames=1,float pitch=-39,bool hold=false)
        {
            for (int i=0;i<frames;i++)
            {
                n++;
                if(hold) bus.Emit(new GripHold(true));
                walker.FixedImpact(.02*n);
                walker.FixedSupport();
                loads.FixedLoad(.02*n);
                walker.SetView(0,true,false,pitch);
                bus.Advance(bus.Current with {NowMs=n*20});
            }
        }
        try
        {
            // 1.968 m candidate above a dry stand, as measured in the
            // paired survey. The upper return is independent of the face.
            Physics.Exterior=(o,d,length)=>
            {
                const float z=-.93f;
                if (d.z>.95f && o.z<=z && z-o.z<=length && o.y<cap && !(mode=="Palm" && o.x>.10f))
                    return new RaycastHit(new(o.x,o.y,z),new(0,0,-1),body,mode=="Rack" ? named:face);
                if (d.y>-.99f) return null;
                if (o.y>=cap && o.y-cap<=length && (o.z>=z || mode=="Blocked") &&
                    mode!="Wall" && !(mode=="Narrow" && o.x<-.1f))
                    return new RaycastHit(new(o.x,cap,o.z),mode=="Slope" ? new(0,.6f,.8f) : new(0,1,0),
                        mode=="Other" && o.x>.1f ? other:body);
                return o.y>=0 && o.y<=length ? new RaycastHit(new(o.x,0,o.z),new(0,1,0),null) : null;
            };
            Next(9,0);
            check(walker.Grounded && walker.GripOffer==default,"level aim never grabs an overhead edge");
            foreach (var bad in new[]{"Wall","Narrow","Palm","Slope","Blocked","Other"})
            {
                mode=bad;Next(7);
                check(walker.GripOffer==default,"refuse unverified cap "+mode);
            }
            mode="Lip";
            cap=2.30f;Next(7);
            check(walker.GripOffer==default,"refuse a 50 cm hop beyond the roof jump limit");
            cap=1.995f;body.speed=1;Next(7);
            check(walker.GripOffer==default,"no planted launch into a moving truck");
            // A second walker saw rim motion up to .272 m/s on two live
            // approaches while the truck itself stayed below .054 m/s.
            body.speed=.05f;body.angularVelocity=new(0,.285f,0);Next(8);
            check(walker.GripOffer.Part==GripPart.RoofEdge,"stationary truck rocking under the first rider");
            body.speed=.10f;Next(8);
            check(walker.GripOffer==default,"no wider motion window on an advancing chassis");
            body.speed=.05f;body.angularVelocity=new(0,.36f,0);Next(8);
            check(walker.GripOffer==default,"a fast rim is still unsafe on a slow truck");
            body.speed=0;body.angularVelocity=default;
            Physics.Ceiling=1.90f;Next(7);
            check(walker.GripOffer==default,"no overhead grab through a low ceiling");
            Physics.Ceiling=prior;Next(7);
            var contact=walker.GripOffer;
            check(contact.Part==GripPart.RoofEdge && walker.CanBeginRoofGrip(contact) &&
                !walker.CanBeginRoofGrip(contact with {Truck=new Truck(141,2)}) &&
                !walker.CanBeginRoofGrip(contact with {Part=GripPart.RoofRack}),"exact generation and actual lip");
            mode="Wall"; Next(1,hold:true);
            check(!pose.Hanging && walker.Grounded,"stale offer cannot launch through a lost edge");
            bus.Emit(new GripHold(false));
            mode="Lip";Next(7);
            Next(3,hold:true);
            check(pose.Position.Y is >.04f and <.19f && !pose.Hanging && body.Loads==0,
                "short swept hop before any hand load");
            check(walker.TryGetHuman(2,out var rider) && !rider.Hanging && rider.GripWeight==0 &&
                PalmGap(rider) is >.15f and <.6f,"gloves rise during the actual hop without latching");
            bus.Emit(new GripHold(false));Next(18);
            check(walker.Grounded && !pose.Hanging && body.Loads==0 && drops==0,"key up mid-reach returns to footing");
            Next(7);Next(6,hold:true);
            var near=PalmGap(rider);
            check(!pose.Hanging && !rider.Hanging && body.Loads==0 && near is >.02f and <.10f,
                "hands still short of the lip on the last step before the apex");
            bus.Emit(new GripHold(false));Next();
            check(PalmGap(rider)>near && !rider.Hanging && !pose.Hanging && body.Loads==0,
                "release before catch retracts both arms without granting weight");
            Next(17);
            check(walker.Grounded && !rider.Hanging && body.Loads==0 && drops==0,"late release stays unlatched");
            Next(7);Next(3,hold:true);mode="Other";Next(19,hold:true);
            check(walker.Grounded && !pose.Hanging && body.Loads==0 && drops==0,"second palm lost during reach");
            bus.Emit(new GripHold(false));
            foreach (bool rack in new[]{false,true})
            {
                mode=rack ? "Rack":"Lip";
                Next(7);
                check(walker.GripOffer.Part==(rack ? GripPart.RoofRack:GripPart.RoofEdge),"named and unnamed targets stay distinct");
                if (!rack)
                {
                    Next(7,hold:true);
                    check(pose.Hanging && rider.Hanging && !loads.TryWeight(2,out _) && PalmGap(rider)<.001f,
                        "both gloves on the rim before weight transfer");
                    Next(1,hold:true);
                    check(loads.TryWeight(2,out var first) && MathF.Abs(first.Newtons-784.8f)<.01f && PalmGap(rider)<.001f,
                        "first supported step keeps both hands in place");
                    Next(15,hold:true);
                }
                else Next(23,hold:true);
                check(pose.Hanging && pose.Grip.Part==walker.GripOffer.Part && pose.Support==default &&
                    MathF.Abs(pose.Position.Y-(rack ? .19f:.198f))<.002f && !walker.Grounded &&
                    loads.TryWeight(2,out var load) && load.Fraction==1 && MathF.Abs(load.Newtons-784.8f)<.01f,
                    "full hand-borne rider after upward aim and Z");
                int before=body.Loads;
                check(walker.LastGripStop==null,"fresh grip clears previous release diagnostic");
                if(!rack) {mode="Wall";Next(2,hold:true);}
                bus.Emit(new GripHold(false));Next(24);
                check(body.Loads==before && walker.Grounded && !pose.Hanging && pose.Grip==default &&
                    drops==(rack?2:1) && off==drops,"release once on cap loss or key up");
                check(walker.LastGripStop==(rack ? "KeyUp" : "LostEdge"),"release keeps first cause after key up");
            }
            mode="Lip";
            // On the third real truck the required lift at a reachable
            // downhill edge was 40.5–45.6 cm. Require a physical takeoff,
            // one confirmed load, normal release and a return to the floor.
            foreach (float roof in new[]{2.20f,2.253f})
            {
                cap=roof;Next(8);
                check(walker.GripOffer.Part==GripPart.RoofEdge,"verified roof within jump range");
                int before=body.Loads;
                Next(5,hold:true);
                check(!walker.Grounded && !pose.Hanging && body.Loads==before,"a higher lip requires a longer hop");
                Next(19,hold:true);
                check(pose.Hanging && MathF.Abs(pose.Position.Y-(cap-1.797f))<.003f &&
                    loads.TryWeight(2,out var full) && MathF.Abs(full.Newtons-784.8f)<.01f,"catch at the measured height");
                bus.Emit(new GripHold(false));Next(26);
                check(walker.Grounded && !pose.Hanging && off==drops,"drop from a taller roof onto real support");
            }
        }
        finally { Physics.Exterior=old;Physics.Ceiling=prior; }
    }
}
