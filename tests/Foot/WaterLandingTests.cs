using System;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Foot.Tests;

public static partial class Program
{
    private static void DropToWater(int rate)
    {
        // A vehicle-depth ray alone can never qualify an underwater drop.
        var deck=new MovingDeck();
        var motorOnTruck=new FootMotor();
        deck.SetBody(true,default);
        motorOnTruck.Start(2,default,0);
        void Tick() => motorOnTruck.Step(1f/rate,default,false,deck,deck);
        Tick();
        deck.Present=false;
        deck.FloorAt=_=>new Floor(-2.35f,1,.9f);
        for(int i=0;i<rate;i++) Tick();
        Test(motorOnTruck.Traversal.Phase==TraversalPhase.Waiting && deck.Feet==default,
            "missing water registry blocks an underwater landing");
        deck.Water=true;
        deck.FloorAt=_=>new Floor(-2.35f,1,1.03f);
        for(int i=0;i<rate;i++) Tick();
        Test(motorOnTruck.Traversal.Phase==TraversalPhase.Waiting && deck.Feet==default,
            "disagreeing surface and bottom block the drop");
        deck.FloorAt=_=>new Floor(-2.35f,1,.9f);
        for(int i=0;i<rate;i++) Tick();
        Test(motorOnTruck.Grounded && motorOnTruck.Pose.Water==WaterMotion.Wading && Near(deck.Feet.Y,-2.35f),
            "verified delayed bottom and waterline let the same dismount finish");
        foreach (bool jump in new[]{false,true})
        foreach (float depth in new[]{.8765f,1.188f,1.3955f,1.4013f,2.8f})
        {
            // Depth transitions sampled on the cabin route. The roof,
            // downward ray distances and character controller are projected.
            var bus=new LakeProbe();
            var body=new DeckBody {position=new(0,1.35f,0),rotation=new(0,0,0,1)};
            var vehicle=new {cachedRigidbody=body};
            bus.Lookup=truck=>truck==T1 ? vehicle : null;
            using var port=new UnityFootPort(bus);
            using var walker=new WalkerModule(port);
            walker.Bind(bus);
            bus.Emit(View with {Position=new Vec(0,1.35f,0)});
            bool aboard=true;
            float floor=2-depth;
            var prior=Physics.Bank;
            try
            {
                Physics.Bank=o=>new RaycastHit(new(o.x,aboard ? 3.25f : floor,o.z),new(0,1,0),aboard ? body : null);
                var world=new WalkTerrain(port);
                int released=0;
                var motor=new FootMotor {Released=r=>released++};
                var start=new Vec(0,3.25f,0);
                port.SetBody(true,start);
                motor.Start(2,start,0);
                void Step(bool up=false) => motor.Step(1f/rate,new(0,0,0,false,up),true,world,port);
                Step();
                Test(motor.Pose.Support.Truck==T1,"top panel before crossing");
                if (jump) Step(true);
                aboard=false;
                bus.Emit(new TruckLost(T1));
                for(int i=0;i<2*rate;i++) Step();
                var p=motor.Pose;
                bool deep=depth>=FootMotor.EnterDepth;
                Test(released==1 && p.Support==default && p.Carrying && motor.Grounded!=deep &&
                    p.Water==(deep ? WaterMotion.Swimming : WaterMotion.Wading) &&
                    Near(p.Position.Y,deep ? .65f : floor),
                    $"roof release {rate}Hz jump={jump}, bed {depth}m, {p.Position.Y}m {p.Water} {motor.Traversal.Phase}/{motor.Traversal.Reason}");
            }
            finally { Physics.Bank=prior; }
        }
    }

    private static void StreamedBed(int rate)
    {
        foreach(float depth in new[]{1.188f,1.13f,.8765f,.5f})
        {
            bool ready=false;
            float bed=2-depth;
            var prior=Physics.Bank;
            var collision=Physics.OverlapBank;
            try
            {
                Physics.Bank=o=>new RaycastHit(new(o.x,ready ? bed : -2,o.z),new(0,1,0),null);
                Physics.OverlapBank=(p,r)=>ready && p.y-r<bed;
                using var port=new UnityFootPort(new LakeProbe());
                var world=new WalkTerrain(port);
                var actor=new FootMotor();
                var at=new Vec(0,.65f,0);
                port.SetBody(true,at);
                actor.Start(2,at,0);
                void Tick() => actor.Step(1f/rate,default,true,world,port);
                for(int i=0;i<rate;i++) Tick();
                Test(actor.Pose.Water==WaterMotion.Swimming && !actor.Grounded,"water before the bed is streamed");
                ready=true;
                for(int i=0;i<rate;i++) Tick();
                Test(actor.Grounded && actor.Pose.Water==WaterMotion.Wading && actor.Pose.Carrying &&
                    actor.Pose.Position.X==at.X && actor.Pose.Position.Z==at.Z && Near(actor.Pose.Position.Y,bed),
                    $"streamed bed {depth} at {rate}Hz stayed {actor.Pose.Position} {actor.Traversal.Phase}/{actor.Traversal.Reason}");
            }
            finally {Physics.Bank=prior; Physics.OverlapBank=collision;}
        }
        foreach(string obstacle in new[]{"wall","ceiling","column","slope","wheels","shallow","old"})
        {
            float bed=obstacle=="shallow" ? 1.64f : 1.13f;
            bool ready=obstacle=="old";
            var prior=Physics.Bank;
            var collision=Physics.OverlapBank;
            var ceiling=Physics.Ceiling;
            object truck=new DeckBody();
            try
            {
                Physics.Bank=o=>
                {
                    bool pad=obstacle!="column" || o.x<.2f;
                    return new RaycastHit(new(o.x,ready && pad ? bed : -2,o.z),
                        obstacle=="slope" ? new(.8f,.6f,0) : new(0,1,0),
                        obstacle=="wheels" && ready ? truck : null);
                };
                Physics.OverlapBank=(p,r)=>ready && (p.y-r<bed || obstacle=="wall");
                using var port=new UnityFootPort(new LakeProbe());
                var world=new WalkTerrain(port);
                var actor=new FootMotor();
                var at=new Vec(0,.65f,0);
                port.SetBody(true,at);
                actor.Start(2,at,0);
                if (!ready) actor.Step(1f/rate,default,false,world,port);
                ready=true;
                if (obstacle=="ceiling") Physics.Ceiling=bed+ExitSolver.Height-.10f;
                for(int i=0;i<rate;i++) actor.Step(1f/rate,default,false,world,port);
                Test(actor.Pose.Position==at && !actor.Grounded && actor.Pose.Support==default,
                    $"blocked water correction against {obstacle} at {rate}Hz {actor.Pose}");
                if (obstacle=="ceiling")
                {
                    Physics.Ceiling=null;
                    for(int i=0;i<rate;i++) actor.Step(1f/rate,default,false,world,port);
                    Test(actor.Grounded && Near(actor.Pose.Position.Y,bed),"retry after newly clear headroom");
                }
            }
            finally {Physics.Bank=prior; Physics.OverlapBank=collision; Physics.Ceiling=ceiling;}
        }
    }
}
