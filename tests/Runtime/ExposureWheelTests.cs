using System;
using System.Collections.Generic;
using HillCrew.Effects;
using HillCrew.Host;
using HillCrew.V1;
using U=UnityEngine;

namespace Il2Cpp
{
    public sealed class TerrainParticlesManager
    {
        public bool isActiveAndEnabled=true;
        public int wheelIndex;
        public string currentMaterialLabel="Mud";
        public object currentParticleSystem,currentComposedParticleSystemManager,vehicleStatus;
    }
}

internal static partial class ExposureTests
{
    private sealed class WheelCar
    {
        public object[] wheelState;
        internal Il2Cpp.TerrainParticlesManager[] Managers;
        internal int Searches;
        public object[] GetComponentsInChildren(Type type,bool includeInactive)
        {
            if (type!=typeof(Il2Cpp.TerrainParticlesManager)) return Array.Empty<object>();
            ++Searches;
            return Managers;
        }
    }

    private static void Wheels(Action<bool,string> check)
    {
        using var bus=new CrewBus(new(1,2,true,0,.05f));
        var sensor=new WeatherPort(bus);
        var truck=new TruckView(Home,2,new(0,.3f,.42f),0);
        var car=new WheelCar();
        bus.Track(Home,car);
        var thrower=new List<WheelSpray>();
        var contacts=new List<TireContact>();
        void Read() => sensor.ReadTires(truck,contacts.Add,thrower.Add);
        Plume Source(uint seed,float side=0) => new()
        {
            Samples=new[]{new Plume.Particle { m_Position=new(side,.19f,.4f),m_Velocity=new(0,3,8),
                m_Lifetime=.95f,m_StartLifetime=1,m_RandomSeed=seed }}
        };
        object Wheel(float x,Plume shared=null,string label="DeepMud") => new
        {
            enabled=true,grounded=true,angularVelocity=15f,
            wheelContact=new { effectiveRadius=.42f,point=new U.Vector3(x,0,0),normal=new U.Vector3(0,1,0) },
            groundMaterial=new { Config=new { Label=label },particleEmitter=new { particleSystem=shared } }
        };
        var right=new Il2Cpp.TerrainParticlesManager
        {
            wheelIndex=1,vehicleStatus=new {vehicle=car},currentParticleSystem=Source(31)
        };
        car.Managers=new[]{right};
        car.wheelState=new[]{Wheel(-1.6f),Wheel(0)};
        Read();
        Read();
        check(thrower.Count==1 && thrower[0].Wheel==1 && thrower[0].Kind==GroundKind.Mud && car.Searches==1 &&
            sensor.LastEmissions[1] is {Source:PlumeSource.Terrain,Seed:31,Age:>.049f and <.051f,RimSpeed:>6.2f and <6.4f} &&
            sensor.LastEmissions[1].Value==thrower[0],
            "read the exact active stock terrain wheel, cache the manager and reject duplicate spray");
        right.currentMaterialLabel="Snow";
        right.currentParticleSystem=Source(32);
        Read();
        right.currentMaterialLabel="Mud";
        right.isActiveAndEnabled=false;
        Read();
        right.isActiveAndEnabled=true;
        right.vehicleStatus=new {vehicle=new object()};
        Read();
        right.vehicleStatus=new {vehicle=car};
        right.wheelIndex=0;
        Read();
        right.wheelIndex=1;
        check(thrower.Count==1 && contacts.Count==12,"stale model, different material or wrong wheel cannot source a plume");
        right.currentParticleSystem=null;
        right.currentComposedParticleSystemManager=new { particleSystems=new[]{Source(33)} };
        Read();
        check(thrower.Count==2 && thrower[^1].Wheel==1 && sensor.LastEmissions[1].Source==PlumeSource.Composed,
            "read the active material's composed child particles");
        right.currentComposedParticleSystemManager=null;
        var shared=Source(34);
        car.wheelState=new[]{Wheel(-.47f,shared),Wheel(0,shared)};
        Read();
        Read();
        check(thrower.Count==3 && thrower[^1].Wheel==1 && sensor.LastEmissions[1].Source==PlumeSource.Material,
            "one shared birth within reach of two wheels belongs to the nearest contact only");
        shared.Samples=Source(35,-.235f).Samples;
        Read();
        check(thrower.Count==3,"ambiguous shared wheel birth is not a measured source");
        sensor.Forget(Home);
        check(sensor.LastEmissions[1]==default,"despawn clears the previous vehicle's emission evidence");
        right.currentParticleSystem=Source(31);
        car.wheelState=new[]{Wheel(-1.6f),Wheel(0)};
        Read();
        check(thrower.Count==4 && car.Searches==2,"despawn forgets the source and retired particle identity");
        right.currentParticleSystem=Source(36);
        car.wheelState=new[]{Wheel(-1.6f,Source(37,-1.6f)),Wheel(0)};
        Read();
        check(thrower.Count==6 && sensor.LastEmissions[0].Value==thrower[4] && sensor.LastEmissions[0].Seed==37 &&
            sensor.LastEmissions[1].Value==thrower[5] && sensor.LastEmissions[1].Seed==36,
            "both wheel readbacks survive deferred dispatch in one frame");
        sensor.Reset();
        check(sensor.LastEmissions[0]==default && sensor.LastEmissions[1]==default,"reset clears each wheel readback");
        int before=contacts.Count;
        car.wheelState=new[]{Wheel(0,null,"Gravel")};
        Read();
        check(thrower.Count==6 && contacts.Count==before,"a gravel wheel without an emitter has no ambient dust");
        car.wheelState=new[]{Wheel(0,Source(38),"Gravel")};
        Read();
        check(thrower.Count==7 && thrower[^1].Kind==GroundKind.Gravel && contacts.Count==before,
            "light dust requires an actual gravel particle rather than a tyre touch");
    }
}
