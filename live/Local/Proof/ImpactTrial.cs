using System;
using System.Collections;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using Pose=HillCrew.V1.Pose;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// The supervised impact marker enables this listener. Observe one truck,
// one exposed rider and one driver. Keep a bounded strip of real render
// samples because a driver action can finish after the flight has ended.
internal static class ImpactTrial
{
    internal static bool Enabled { get; set; }
    internal static int Rider => rider;
    private static ICrew watched;
    private static int launches,ends,corrections,declines,returns,weights,offs,drops,grips;
    private static long weightMs,startMs,endMs,lastAir,offMs;
    private static int rider=-1,frame=-1;
    private static Truck carrier;
    private static bool loaded;
    private static FallStart launch;
    private static FallSample last;
    private static FallRecovery recovery;
    private static object landingContact;
    private static object trigger;
    private static float highPedal,brakedChange,brakedDecel,peakChange;
    private static int hardFrames;
    private static readonly List<object> air=new(8);
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static void Reset()
    {
        launches=ends=corrections=declines=returns=weights=offs=drops=grips=hardFrames=0;
        highPedal=brakedChange=brakedDecel=peakChange=0;
        weightMs=startMs=endMs=lastAir=offMs=0;
        rider=frame=-1;
        carrier=default;
        loaded=false;
        launch=default;
        last=default;
        recovery=default;
        landingContact=null;
        RagdollFrames.Reset();
        trigger=null;
        air.Clear();
    }

    private readonly record struct AfterLens;

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        watched=bus;
        Reset();
        // UnityView moves the camera in RenderView and queues ImpactLens. CrewBus
        // drains nested events after all listeners, so sample behind that lens
        // decision. Reading inside RenderView captured the previous eye mask.
        records.Add(bus.On<RenderView>(_=>bus.Emit(new AfterLens())));
        records.Add(bus.On<AfterLens>(_=>RagdollFrames.Render()));
        records.Add(bus.On<Reset>(_=>Reset()));
        records.Add(bus.On<MemberLeft>(_=>Reset()));
        records.Add(bus.On<Intent>(e=>{ if (e.Kind==ActionKind.ReturnHome) returns++; }));
        records.Add(bus.On<RiderWeight>(e=>
        {
            if (e.Player!=rider || e.Truck!=carrier || !(e.Newtons>0)) return;
            loaded=true;
            weightMs=Now;
            weights++;
        }));
        records.Add(bus.On<RiderOff>(e=>
        {
            if (e.Player!=rider || e.Truck!=carrier) return;
            loaded=false;
            offMs=Now;
            offs++;
        }));
        records.Add(bus.On<SupportReleased>(e=>{ if(e.Player==rider && e.Contact.Truck==carrier) drops++; }));
        records.Add(bus.On<GripReleased>(e=>{ if(e.Player==rider && e.Contact.Truck==carrier) grips++; }));
        records.Add(bus.On<FallStart>(e=>
        {
            if (e.Player!=rider || e.Truck!=carrier) return;
            launches++;
            launch=e;
            startMs=Now;
            endMs=lastAir=0;
            air.Clear();
            trigger=null;
            recovery=default;
            landingContact=null;
            last=default;
        }));
        records.Add(bus.On<FallSample>(e=>
        {
            if (e.Player!=rider || e.Id!=launch.Id || e.Step<=last.Step) return;
            last=e;
            corrections++;
        }));
        records.Add(bus.On<FallRecovery>(e=>
        {
            if (e.Player!=rider || e.Id!=launch.Id) return;
            recovery=e;
            ends++;
            endMs=Now;
        }));
        records.Add(bus.On<FallDeclined>(e=>{ if (e.Player==rider) declines++; }));
    }

    // One read per role and flight after the recovery pose completes.
    // Probe the rendered soles, not the pre-fall feet or the raycast from
    // the capsule centre. One foot may legitimately hang over an edge.
    internal static object Landing(WalkerModule walker,SkinBindingTrial skin)
    {
        if(recovery.Id==0 || recovery.Id!=launch.Id || recovery.Swimming) return null;
        if(landingContact!=null) return landingContact;
        if(Live.Get(walker,"trail") is not IFootGround trail) return null;
        float? Gap(Vec sole) => trail.TryFloor(sole,out var floor) && float.IsFinite(floor.Height)
            ? sole.Y-floor.Height : null;
        return landingContact=new {id=recovery.Id,frame=Time.frameCount,left=Gap(skin.Left),right=Gap(skin.Right)};
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        if (watched==null) return null;
        try { return Read(active,player); }
        catch(Exception) { return null; }
    }

    private static object Read(GameSession active,FusionPlayer player)
    {
        var self=player?.Object;
        var host=active?.Host;
        if (self==null || !self.IsValid || !self.HasInputAuthority || host?.Complete!=true ||
            !Live.Same(self.Runner,active.Runner) || !ReferenceEquals(host.Bus,watched) ||
            self.InputAuthority.RawEncoded!=watched.Current.Me ||
            host.Module<WalkerModule>() is not WalkerModule walker ||
            Live.Get(walker,"actors") is not IDictionary actors || actors.Count!=2) return null;
        CrewState who=default,driver=default;
        object actor=null;
        foreach(DictionaryEntry row in actors)
        {
            if (Live.Get(row.Value,"State") is not CrewState s) return null;
            if (s.Mode==Mode.Walking && s.Seat==-1) { who=s; actor=row.Value; }
            else if (s.Mode==Mode.Driving && s.Current==s.Home && s.Seat==0) driver=s;
            else return null;
        }
        if (actor==null || who.Home==driver.Home || driver.Home.Generation==0 || who.Player==driver.Player ||
            watched.FindTruck(driver.Home) is not VehicleBase car || car==null ||
            car.CachedFusionPlayer?.Object is not { IsValid:true } truck ||
            truck.Id.Raw!=driver.Home.NetworkId || truck.InputAuthority.RawEncoded!=driver.Player ||
            !Live.Same(truck.Runner,active.Runner) || car.cachedRigidbody==null ||
            Live.Get(actor,"Displayed") is not Pose pose || pose.Player!=who.Player ||
            Live.Get(actor,"WalkFeet") is not Vec feet || !walker.TryGetHuman(who.Player,out var rig) ||
            rig.Seated || Camera.main==null) return null;
        if (rider!=who.Player || carrier!=driver.Home)
        {
            Reset();
            rider=who.Player;
            carrier=driver.Home;
        }
        bool local=who.Player==watched.Current.Me;
        var port=Live.Get(walker,"port");
        var controller=Live.Get(port,"controller") as CharacterController;
        bool capsule=controller!=null && controller.enabled && controller.gameObject.activeInHierarchy;
        if (capsule && local) feet=World(controller.transform.position);
        var now=Now;
        var camera=Camera.main.transform.eulerAngles;
        var motion=walker.Falling(rider);
        // Diagnostics at render cadence only. A missed launch remains a
        // failure even when a near-threshold brake sample is observed.
        if (local && walker.LastImpact is ImpactReading contact && contact.Truck==carrier)
        {
            highPedal=MathF.Max(highPedal,contact.Brake);
            peakChange=MathF.Max(peakChange,contact.Delta);
            if (contact.Hard) hardFrames++;
            if (contact.Brake>=.45f)
            {
                brakedChange=MathF.Max(brakedChange,contact.Delta);
                brakedDecel=MathF.Max(brakedDecel,contact.Deceleration);
            }
        }
        if (motion is FallSample sample && sample.Id==launch.Id && endMs==0 && air.Count<8 &&
            Time.frameCount!=frame && now-lastAir>=50 &&
            Live.Get(Live.Get(port,"view"),"models") is IDictionary models &&
            Live.Get(models[rider],"Bones") is object[] bones && bones.Length>0 &&
            bones[0] is Transform hip && hip!=null && hip.gameObject.activeInHierarchy)
        {
            frame=Time.frameCount;
            lastAir=now;
            if (local && walker.Trigger is ImpactReading hit && hit.Truck==carrier)
                trigger=new { cause=hit.Cause.ToString(),up=hit.Up,brake=hit.Brake,travel=hit.Travel,
                    compression=hit.Compression,delta=hit.Delta,deceleration=hit.Deceleration,
                    hard=hit.Hard,grip=hit.Gripped,bed=hit.Seated };
            air.Add(new { frame,at=now,step=sample.Step,id=sample.Id,hip=FieldSurvey.At(hip.position),
                solved=P(rig.Pelvis.World),up=P(sample.Up),capsule,localFall=walker.Fallen,loaded,
                yaw=camera.y,roll=camera.z });
        }
        return new
        {
            frame=Time.frameCount,rider,driver=driver.Player,truck=carrier.NetworkId,generation=carrier.Generation,
            local,authority=truck.HasStateAuthority,pedal=car.CachedFusionPlayer.lastConfirmedInput.Brake,
            speed=car.cachedRigidbody.linearVelocity.magnitude,feet=P(feet),capsule,active=motion.HasValue,
            deck=pose.Support.Truck==carrier,grip=pose.Grip.Truck==carrier,bed=pose.BedSeated,
            crouched=pose.Crouched,swimming=pose.Water==WaterMotion.Swimming,
            weights,loaded,weightMs,offs,offMs,drops,grips,returns,declines,launches,ends,corrections,
            trigger,air=air.ToArray(),id=launch.Id,startMs,endMs,cause=launch.Cause.ToString(),
            approach=local ? null : ImpactApproach.Read(car,truck.HasInputAuthority && truck.HasStateAuthority,
                loaded && launches==0 && pose.Support.Truck==carrier),
            bank=local ? null : BankStopTrial.Read(car,
                truck.HasInputAuthority && truck.HasStateAuthority && loaded && launches==0 && pose.Support.Truck==carrier,
                launches==1 && !loaded && launch.Cause is FallCause.Impact or FallCause.Brake),
            sampled=local ? new {highPedal,brakedChange,brakedDecel,peakChange,hardFrames} : null,
            contact=P(launch.Contact),speedAtRelease=P(launch.Velocity),spin=P(launch.AngularVelocity),
            lastStep=last.Step,pelvis=P(last.Pelvis),supported=last.Supported,maxSpeed=last.MaxSpeed,
            landing=P(recovery.Feet),landStep=recovery.Step,low=recovery.Crouched,water=recovery.Swimming
        };
    }
}
