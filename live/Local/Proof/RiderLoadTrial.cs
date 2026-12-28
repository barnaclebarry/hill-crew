using System;
using System.Collections;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.VehicleActions;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using static HillCrew.Local.FieldSurvey;
using Pose=HillCrew.V1.Pose;

namespace HillCrew.Local;

// Passive owner and witness readback. The load marker opts in before the
// route. No wheel queries or receipt storage for other controls sessions.
internal static class RiderLoadTrial
{
    internal static bool Enabled { get; set; }
    private static ICrew watched;
    private static readonly Dictionary<int,double> last=new();
    private static readonly Dictionary<int,RiderWeight> active=new();
    private static readonly Dictionary<int,int> applications=new();
    private static int added,removed,errors;

    private static void Clear()
    {
        added=removed=errors=0;
        last.Clear();
        active.Clear();
        applications.Clear();
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        Clear();
        watched=Enabled ? bus : null;
        if (!Enabled) return;
        records.Add(bus.On<Reset>(_=>Clear()));
        records.Add(bus.On<RiderWeight>(e=>
        {
            double t=Time.fixedTimeAsDouble;
            if (!Time.inFixedTimeStep || !double.IsFinite(t) ||
                last.TryGetValue(e.Player,out var prior) && prior>=t ||
                active.TryGetValue(e.Player,out var old) && old.Truck!=e.Truck) errors++;
            last[e.Player]=t;
            active[e.Player]=e;
            applications[e.Player]=applications.GetValueOrDefault(e.Player)+1;
            added++;
        }));
        records.Add(bus.On<RiderOff>(e=>
        {
            if (!active.Remove(e.Player,out var old) || old.Truck!=e.Truck) errors++;
            applications.Remove(e.Player);
            removed++;
        }));
    }

    private static float Finite(float value) => float.IsFinite(value) ? value :
        throw new InvalidOperationException("Nonfinite owner sample.");

    private static Vector3 V(Vec p) => new(p.X,p.Y,p.Z);

    internal static object Sample(GameSession session,FusionPlayer player)
    {
        if (!Enabled) return null;
        try
        {
            var local=player?.Object;
            var host=session?.Host;
            if (local==null || !local.IsValid || !local.HasInputAuthority || host?.Complete!=true ||
                !ReferenceEquals(watched,host.Bus) || local.InputAuthority.RawEncoded!=host.Bus.Current.Me ||
                !Live.Same(local.Runner,session.Runner) || host.Bus.GetService(typeof(RiderLoadModule)) is not RiderLoadModule load ||
                !double.IsFinite(load.LastStep) || host.Module<WalkerModule>() is not WalkerModule walker ||
                Live.Get(walker,"actors") is not IDictionary roster || roster.Count is <2 or >4) return null;
            CrewState driver=default;
            var walkers=new List<Pose>();
            foreach (DictionaryEntry entry in roster)
            {
                if (Live.Get(entry.Value,"State") is not CrewState who) return null;
                if (who.Mode==Mode.Walking && who.Seat==-1 && Live.Get(entry.Value,"Displayed") is Pose pose &&
                    pose.Player==who.Player && walker.TryGetHuman(who.Player,out _)) walkers.Add(pose);
                else if (who.Mode==Mode.Driving && who.Current==who.Home && who.Seat==0 &&
                    driver.Home==default) driver=who;
                else return null;
            }
            var key=driver.Home;
            if (key==default || host.Bus.FindTruck(key) is not VehicleBase car || car==null ||
                car.cachedRigidbody==null || car.CachedFusionPlayer?.Object==null) return null;
            var obj=car.CachedFusionPlayer.Object;
            if (!obj.IsValid || obj.Id.Raw!=key.NetworkId || obj.InputAuthority.RawEncoded!=driver.Player ||
                !Live.Same(obj.Runner,session.Runner) || !obj.Runner.IsRunning || obj.Runner.IsResimulation) return null;
            var body=car.cachedRigidbody;
            var right=body.rotation*Vector3.right;
            var front=body.rotation*Vector3.forward;
            var center=body.worldCenterOfMass;
            var gravity=Physics.gravity;
            var riders=new List<object>();
            int current=0;
            foreach (var pose in walkers)
            {
                int person=pose.Player;
                object result=null;
                bool bearing=walker.TryRiderContact(person,out var contact,out var world,out _,out _);
                if (load.TryWeight(person,out var value))
                {
                    if (!active.TryGetValue(person,out var found) || found!=value || value.Truck!=key ||
                        last[person]!=load.LastStep) return null;
                    current++;
                    var lever=V(value.EffectivePoint)-center;
                    var torque=Vector3.Cross(lever,Vector3.down*value.Newtons);
                    result=new { player=value.Player, applications=applications[person],
                        kg=value.Kilograms,fraction=value.Fraction,force=value.Newtons,
                        applied=At(V(value.EffectivePoint)),massCenter=At(V(value.Center)),contact=At(V(value.Contact)),
                        lateral=Finite(Vector3.Dot(lever,right)),moment=Finite(Vector3.Dot(torque,front)),
                        error=Finite(Vector3.Distance(V(world),V(value.Contact))) };
                }
                if (FleetHangTrial.Enabled)
                    riders.Add(new { player=person, attached=bearing && contact==key, feet=pose.Support.Truck==key,
                        grip=pose.Grip.Truck==key, hanging=pose.Hanging, result, hold=FleetHangTrial.Hold(walker,pose) });
                else riders.Add(new { player=person, attached=bearing && contact==key, feet=pose.Support.Truck==key,
                    grip=pose.Grip.Truck==key, hanging=pose.Hanging, result });
            }
            if (current!=active.Count) return null;
            var wheels=new List<object>();
            var across=new Vector3(front.z,0,-front.x).normalized;
            if (obj.HasStateAuthority && car.wheelState!=null)
            {
                foreach (var wheel in car.wheelState)
                {
                    if (wheel.wheelCol==null || !wheel.enabled) continue;
                    var localWheel=car.GetWheelLocalPosition(wheel.wheelCol);
                    var s=wheel.suspensionState;
                    var normal=wheel.grounded ? (Vector3)wheel.wheelContact.normal : Vector3.up;
                    if (!(normal.sqrMagnitude is >=.98f and <=1.02f) || !(normal.y>0)) return null;
                    wheels.Add(new
                    {
                        x=Finite(localWheel.x), z=Finite(localWheel.z), wheel.grounded, normal=At(normal),
                        bank=wheel.grounded ? (float?)Finite(Mathf.Atan2(-Vector3.Dot(normal,across),normal.y)*
                            Mathf.Rad2Deg) : null,
                        compression=Finite(s.compressionRatio), travel=Finite(s.suspensionTravel),
                        wheelLoad=Finite(s.wheelLoad), vertical=Finite(s.verticalTireLoad)
                    });
                }
            }
            var position=body.position;
            // On the state authority the confirmed echo can remain empty even
            // during a real stroke. Use the packet that feeds this truck.
            var driverPlayer=car.CachedFusionPlayer;
            var frameInput=driverPlayer.CurrentFrameInput;
            var confirmed=driverPlayer.lastConfirmedInput;
            bool direct=obj.HasInputAuthority || obj.HasStateAuthority;
            var input=direct ? frameInput : confirmed;
            var steering=new { local=obj.HasInputAuthority, direct,
                tick=direct ? driverPlayer.FrameInputTick : driverPlayer.lastConfirmedInputTick,
                frameTick=driverPlayer.FrameInputTick, confirmedTick=driverPlayer.lastConfirmedInputTick,
                frame=Finite(frameInput.Steering),confirmed=Finite(confirmed.Steering) };
            return new
            {
                frame=Time.frameCount,step=load.LastStep,driver=driver.Player,truck=key.NetworkId,generation=key.Generation,
                owner=obj.HasStateAuthority,kinematic=body.isKinematic,kg=Finite(body.mass),g=Finite(-gravity.y),
                center=At(center), front=At(front), right=At(right),
                position=At(new Vector3(Finite(position.x),Finite(position.y),Finite(position.z))),
                speed=Finite(body.linearVelocity.magnitude),
                forward=Finite(Vector3.Dot(body.linearVelocity,front)),heading=Finite(Mathf.Atan2(front.x,front.z)*Mathf.Rad2Deg),
                steering=FleetHangTrial.Driving ? (object)new {steering.local,steering.direct,steering.tick,
                    steering.frameTick,steering.confirmedTick,steering.frame,steering.confirmed,
                    creep=FleetCreep.Read(car,walker,walkers,key,current)} : steering,
                turn=Finite(input.Steering),roll=Finite(Mathf.Asin(Mathf.Clamp(right.y,-1,1))*Mathf.Rad2Deg),
                added,removed,errors,riders,wheels
            };
        }
        catch (Exception error) { return new {issue=error.GetBaseException().GetType().Name}; }
    }
}
