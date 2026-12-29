using System;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.VehicleActions;
using UnityEngine;
using UnityEngine.Rendering;
using V=System.Numerics.Vector3;

// Real fixed-step solver, joint pose, walker and reflective Unity adapter.
// Only terrain, the truck and delivery between two independent buses are projected.
internal static partial class RagdollTests
{
    private sealed class Body : UnityEngine.Object
    {
        public Vector3 position=new(0,1.25f,0);
        public Quaternion rotation=new(0,0,0,1);
        public Vector3 angularVelocity=new(0,.45f,0);
        public float speed=7, mass=1600;
        public Vector3 linearVelocity=>new(0,0,speed);
        public bool isKinematic=>false;
        public int Loads=>Applied.Count;
        public readonly System.Collections.Generic.List<(Vector3 push,Vector3 at)> Applied=new();
        public void AddForceAtPosition(Vector3 force,Vector3 point) => Applied.Add((force,point));
        public Vector3 GetPointVelocity(Vector3 point) => new(angularVelocity.y*point.z,0,speed-angularVelocity.y*point.x);
    }

    private sealed class Car
    {
        public Body cachedRigidbody=new();
        public Car CachedFusionPlayer=>this;
        public Car Object=>this;
        public Car Runner=>this;
        public Car Id=>this;
        public uint Raw=>141;
        public bool HasStateAuthority=>true;
        public bool IsValid=>true;
        public bool IsRunning=>true;
        public bool IsResimulation=>false;
        public Car lastConfirmedInput=>this;
        public float Brake;
        public float m_lastImpactTime;
        public Vector3 localImpactVelocity;
        public bool isHardImpact;
    }

    private static void CrossSlope(Action<bool,string> check,int sign)
    {
        var source=new Truck(141,1);
        var car=new Car();
        var body=car.cachedRigidbody;
        float tilt=sign*14*MathF.PI/180, s=MathF.Sin(tilt),c=MathF.Cos(tilt);
        body.speed=4;
        body.angularVelocity=default;
        body.rotation=new(0,0,MathF.Sin(tilt/2),MathF.Cos(tilt/2));
        using var crew=new CrewBus(new Frame(1,1,true,0,.02f));
        using var port=new UnityFootPort(crew);
        using var walker=new WalkerModule(port);
        using var loads=new RiderLoadModule(walker);
        walker.Bind(crew);
        loads.Bind(crew);
        int off=0;
        crew.On<RiderOff>(_=>off++);
        crew.Track(source,car);
        crew.Emit(new TruckView(source,1,new(0,1.25f,0),body.speed));
        crew.Emit(new CrewState(1,Mode.Driving,source,source,0,default));
        var plane=Physics.Bank;
        try
        {
            Physics.Bank=p=>new(new(p.x,1.25f+p.x*s/c,p.z),new(-s,c,0),body);
            var axis=new Vec(0,1,0);
            foreach (int player in new[]{2,3})
            {
                float x=player==2 ? .75f : -.75f;
                var at=new Vec(x*c,1.25f+x*s,0);
                var home=new Truck((uint)(200+player),1);
                crew.Emit(new CrewState(player,Mode.Walking,home,home,-1,at));
                crew.Emit(new RemotePose(new Pose(player,at,0,0,false)
                    {Support=new RideContact(source,new(x,0,0),axis)}));
            }
            crew.Advance(crew.Current with {NowMs=20});
            for(int step=1;step<=5;step++)
            {
                body.position=new(0,1.25f,.08f*step);
                walker.FixedImpact(.02*step);
                walker.FixedSupport();
                loads.FixedLoad(.02*step);
                loads.FixedLoad(.02*step);
                check(body.Loads==step*2 && off==0,"each loaded step applies once per rider");
                foreach(int player in new[]{2,3})
                {
                    int side=player==2 ? 1 : -1;
                    var force=body.Applied.TakeLast(2).Single(load=>Math.Sign(load.at.x)==side);
                    var torque=force.at.x*force.push.y;
                    check(loads.TryWeight(player,out var w) && MathF.Abs(w.Newtons-784.8f)<.01f &&
                        MathF.Abs(force.at.x-w.Center.X)<.001f && MathF.Abs(w.Contact.Z-body.position.z)<.001f &&
                        MathF.Abs(force.push.y+w.Newtons)<.01f && MathF.Abs(torque)>400 &&
                        Math.Sign(torque)==-side,"opposed measured rider moments follow the moving bank");
                }
            }
            crew.Emit(new RemotePose(new Pose(2,new(.9f,1.55f,.4f),0,1,false)));
            loads.FixedLoad(.12);
            check(off==1 && body.Loads==11 && !loads.TryWeight(2,out _) && loads.TryWeight(3,out _),
                "the near rider leaves without detaching the other");
            crew.Emit(new MemberLeft(3,new Truck(203,1)));
            loads.FixedLoad(.14);
            check(off==2 && body.Loads==11 && !loads.TryWeight(3,out _),"the final release leaves no force");
            float Moment(int i) => body.Applied[i].at.x*body.Applied[i].push.y;
            Console.WriteLine($"Projected {sign*14} degree bank, opposing moments {Moment(0):F1} and {Moment(1):F1} Nm.");
        }
        finally {Physics.Bank=plane;}
    }

    public static int Run()
    {
        int checks=0;
        void Check(bool pass,string description)
        {
            if (!pass) throw new Exception(description);
            checks++;
        }
        CrossSlope(Check,1);
        CrossSlope(Check,-1);
        HangingRiders(Check,1);
        HangingRiders(Check,-1);
        HangLaunch(Check);
        RoofReach(Check);
        foreach(float distance in new[]{.384f,.471f,.55f,.60f}) DoorLoad(Check,distance);
        var surface=Il2Cpp.WaterBodyRegistry.Surface;
        var floor=Physics.GroundHeight;
        var support=Physics.Support;
        var sweep=Physics.Sweep;
        float? ceiling=Physics.Ceiling;
        try
        {
            // Preserve the impact controls on dry ground. Repeat with measured
            // braking and a waterline above the bed as the rider lands.
            foreach (bool wet in new[]{false,true})
            foreach (var player in new[]{1,2})
            foreach (bool queued in !wet && player==1 ? new[]{false,true} : new[]{false})
            {
                bool deep=wet && player==2;
                Il2Cpp.WaterBodyRegistry.Surface=null;
                int driver=3-player;
                var source=new Truck(141,1);
                var start=new Vec(.4f,1.25f,0);
                var car=new Car();
                var body=car.cachedRigidbody;
                using var rider=new CrewBus(new Frame(1,player,player==1,0,.02f));
                using var driverBus=new CrewBus(new Frame(1,driver,driver==1,0,.02f));
                using var localPort=new UnityFootPort(rider);
                using var peerPort=new UnityFootPort(driverBus);
                using var local=new WalkerModule(localPort);
                using var peer=new WalkerModule(peerPort);
                using var loads=new RiderLoadModule(peer);
                loads.Bind(driverBus);
                int off=0;
                driverBus.On<RiderOff>(_=>off++);
                void Arm(CrewBus bus,WalkerModule actor)
                {
                    actor.Bind(bus);
                    actor.FallRig=new FallRig(actor.ImpactRig,actor.FallWorld);
                    bus.Track(source,car);
                    bus.Emit(new TruckView(source,driver,new(0,1.25f,0),body.speed));
                    bus.Emit(new CrewState(driver,Mode.Driving,source,source,0,default));
                    bus.Emit(new CrewState(player,Mode.Walking,new(143,1),source,-1,start));
                }
                Arm(rider,local);
                Arm(driverBus,peer);
                int launches=0,corrections=0,ends=0,drops=0,recalls=0,sweeps=0;
                FallStart launch=default;
                FallRecovery landing=default;
                FallSample terminal=default;
                Pose pose=default;
                var view=new WalkingView();
                view.Exit(0);
                Vec target=default;
                rider.On<CameraTarget>(value=>target=value.World);
                rider.On<LocalPose>(value=>{pose=value.Value; driverBus.Emit(new RemotePose(pose));});
                rider.On<SupportReleased>(_=>drops++);
                rider.On<Intent>(_=>recalls++);
                rider.On<FallStart>(value=>{launches++;launch=value;driverBus.Emit(value);});
                // NetworkModule receives corrections during Frame. CrewBus drains them after
                // the predicted skeleton is already drawn. Deliver a delayed packet through
                // that same path, including a stale duplicate and a terminal recovery.
                FallSample? next=null;
                FallRecovery? recover=null;
                int delay=0,redos=0,hands=0;
                driverBus.On<Hand>(h=>{ if(h.Player==player) hands++; });
                rider.On<FallSample>(value=>{
                    corrections++; terminal=value;
                    if(queued) { next=value; delay=1; }
                    else driverBus.Emit(value);
                });
                rider.On<FallRecovery>(value=>{
                    ends++; landing=value;
                    if(queued) { recover=value; delay=0; }
                    else driverBus.Emit(value);
                });
                driverBus.On<Frame>(_=>{
                    if(next is not FallSample pending || delay-- > 0) return;
                    driverBus.Emit(pending);
                    driverBus.Emit(pending with {Pelvis=default});
                    if(recover is FallRecovery done) driverBus.Emit(done);
                    next=null;
                    redos++;
                });
                void Frame()
                {
                    view.Read(new(true,false,false),default);
                    local.SetView(0,view.Heading.FirstPerson,false);
                    rider.Advance(rider.Current with {NowMs=rider.Current.NowMs+20});
                    int before=redos,prior=hands;
                    driverBus.Advance(driverBus.Current with {NowMs=driverBus.Current.NowMs+20});
                    var lens=view.Place(target,.02f,(_,_,distance)=>distance,pose.Crouched,fallen:local.Fallen);
                    if (lens.Impact is ImpactLens impact) local.SetImpactLens(impact.Position);
                    var rig=local.ImpactRig(player);
                    // The local frame runs before the peer and creates its copy first.
                    var bodies=GameObject.All.Where(o=>!o.Dead && o.Name=="HillCrew.Human."+player).ToArray();
                    var skins=bodies[0].transform.Children.Select(o=>
                        (SkinnedMeshRenderer)o.GetComponent(typeof(SkinnedMeshRenderer))).ToArray();
                    if(before!=redos)
                    {
                        var other=peer.ImpactRig(player);
                        var bones=((SkinnedMeshRenderer)bodies[1].transform.Children[0]
                            .GetComponent(typeof(SkinnedMeshRenderer))).bones;
                        float error=0;
                        for(int i=0;i<bones.Length;i++)
                        {
                            var p=bones[i].position;
                            error=MathF.Max(error,V.Distance(new V(p.x,p.y,p.z),other.Joints[i].P));
                        }
                        Check(error<.003f && hands==prior+1,$"delayed pose upload drift {error:F4}, hands {hands-prior}");
                        Check(recover.HasValue ? peer.Falling(player)==null :
                            peer.Falling(player) is FallSample displayed && displayed.Step>terminal.Step &&
                            FootMath.DistanceSquared(displayed.Pelvis,terminal.Pelvis)<.000001f,
                            "use corrected pelvis, preserving the independent predicted step and terminal");
                        if (recover is FallRecovery ended)
                        {
                            Check(Live.Get(peer,"actors") is System.Collections.IDictionary actors &&
                                Live.Get(actors[player],"Displayed") is Pose shown && shown.Player==player &&
                                shown.Position==ended.Feet && shown.Yaw==ended.Yaw && shown.Crouched==ended.Crouched &&
                                shown.Support==default && shown.Grip==default && !peer.Bearing(player,out _),
                                "a same-frame recovery keeps the rider visible without claiming a new load");
                        }
                    }
                    if (lens.Impact?.Position!=null)
                    {
                        Check(bodies.Length==2 && skins.Length==4 && bodies[1].transform.Children.Count==4,
                            "each viewer has all four sections during the transition");
                        float gap=new[]{Joint.Head,Joint.Chest,Joint.Pelvis}.Min(part=>
                            V.Distance(lens.Position,rig.Joints[(int)part].P));
                        if (gap>.41f)
                            Check(skins.All(s=>s.enabled && s.shadowCastingMode==ShadowCastingMode.On),
                                $"head missing with the lens {gap:F3}m from the body during the fall or get-up");
                        if (gap<.28f)
                            Check(skins.All(s=>s.enabled && s.shadowCastingMode==ShadowCastingMode.ShadowsOnly),
                                "close lens crosses a complete shadow");
                        Check(skins.All(s=>s.enabled && s.shadowCastingMode==skins[0].shadowCastingMode),
                            "a moving lens never exposes an empty collar or loses its shadow");
                    }
                    else Check(skins.All(s=>s.enabled && s.shadowCastingMode==
                        (s.owner.Name=="Head" ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On)),
                        "standing and crouched first person restore the body and all shadows");
                    Check(bodies.Skip(1).SelectMany(o=>o.transform.Children).All(o=>
                        o.GetComponent(typeof(SkinnedMeshRenderer)) is SkinnedMeshRenderer s && s.enabled &&
                        s.shadowCastingMode==ShadowCastingMode.On),"the rider on the other peer stays visible");
                }
                Physics.GroundHeight=()=>1.25f;
                Physics.Support=null;
                Physics.Ceiling=null;
                Frame();
                Physics.Support=body;
                Frame();
                Check(pose.Support.Truck==source && local.Grounded,"projected rider is standing on the actual chassis");
                local.FixedImpact(0);
                local.FixedSupport();
                loads.FixedLoad(0);
                Check(loads.TryWeight(player,out var load) && MathF.Abs(load.Newtons-784.8f)<.01f &&
                    body.Loads==1 && off==0,"rider weight reaches the actual deck before braking");
                body.speed=6.85f;
                local.FixedImpact(.02);
                local.FixedSupport();
                loads.FixedLoad(.02);
                loads.FixedLoad(.02);
                Check(body.Loads==2 && off==0,"one weight through ordinary braking");
                Check(launches==0 && local.Grounded,"ordinary deceleration with yaw retains the support");
                car.m_lastImpactTime=10;
                car.isHardImpact=!wet;
                car.Brake=wet ? 1 : 0;
                car.localImpactVelocity=new(0,0,6.85f);
                body.speed=0;
                local.FixedImpact(.04);
                peer.FixedImpact(.04);
                local.FixedSupport();
                loads.FixedLoad(.04);
                Check(body.Loads==2 && off==1 && !loads.TryWeight(player,out _),"no load on the launch step");
                Check(local.Fallen && !peer.Fallen && launches==1 && drops==1 &&
                    launch.Cause==(wet ? FallCause.Brake : FallCause.Impact) && MathF.Abs(launch.Velocity.Z-6.67f)<.001f &&
                    local.ImpactRig(player).Falling && peer.ImpactRig(player).Falling,
                    "the same point-velocity launch starts both rigs and releases support once");
                Physics.Support=null;
                Physics.GroundHeight=()=>0;
                Il2Cpp.WaterBodyRegistry.Surface=wet ? deep ? 1.5f : .95f : null;
                Physics.Ceiling=!wet && player==2 ? 1.45f : null;
                Physics.Sweep=(origin,radius,direction,distance)=>
                {
                    sweeps++;
                    if (direction.y>=0 || origin.y+direction.y*distance>radius) return null;
                    float d=MathF.Max(0,(radius-origin.y)/direction.y);
                    return new RaycastHit(new(origin.x+direction.x*d,0,origin.z+direction.z*d),
                        new(0,1,0),null){distance=d};
                };
                float spin=0;
                for (int i=3;i<303 && local.Fallen;i++)
                {
                    peer.FixedImpact(i*.02);
                    local.FixedImpact(i*.02);
                    local.FixedImpact(i*.02);
                    if (local.Falling(player) is FallSample now)
                    {
                        spin=MathF.Max(spin,MathF.Abs(now.Up.Z));
                        if (i==3) Check(now.Step==1 && MathF.Abs(now.Velocity.Y+.1962f)<.04f,
                            "a single fixed step applies gravity once even with a duplicate callback");
                    }
                    local.FixedSupport();
                    loads.FixedLoad(i*.02);
                    Frame();
                }
                if(queued) Check(redos>10 && recover.HasValue,"delayed updates exercised through recovery");
                Check(body.Loads==2 && off==1,"one release across flight and landing");
                if (deep)
                {
                    Check(ends==1 && drops==1 && launches==1 && recalls==0 && terminal.Step==landing.Step &&
                        landing.Swimming && !local.Grounded && !local.Fallen &&
                        pose.Water==WaterMotion.Swimming && MathF.Abs(pose.Position.Y-.15f)<.001f,
                        $"brake to deep water, {ends} recoveries, pose {pose.Water}, {landing}");
                    for(int i=0;i<45;i++) Frame();
                    Check(peer.ImpactRig(player).Water==WaterMotion.Swimming && peer.ImpactRig(player).RecoveryWeight==0,
                        "remote rig finishes into treading");
                    Console.WriteLine($"Projected braking P{player}, {landing.Step} fixed steps into deep water.");
                    continue;
                }
                if (wet) Check(pose.Water==WaterMotion.Wading && !landing.Swimming,"brake to grounded wading");
                Check(ends==1 && drops==1 && launches==1 && corrections>5 && sweeps>100 && recalls==0 &&
                    terminal.Step==landing.Step && terminal.Supported && terminal.MaxSpeed<=1.4f,
                    $"one complete flight and supported terminal, got {ends}, {corrections}, {terminal}");
                Check(landing.Feet.Z>2 && MathF.Abs(landing.Feet.Y)<.001f && spin>.2f &&
                    local.Grounded && !local.Fallen && !local.ImpactRig(player).Falling &&
                    !peer.ImpactRig(player).Falling && landing.Crouched==(player==2),
                    $"swept rotating body reaches open or low ground, spin={spin}, landing={landing}");
                Check(local.ImpactRig(player).RecoveryWeight>.9f && peer.ImpactRig(player).RecoveryWeight>.9f,
                    "both peers start standing up from the real solved pose");
                for(int i=0;i<45;i++) Frame();
                Check(local.ImpactRig(player).RecoveryWeight==0 && peer.ImpactRig(player).RecoveryWeight==0 &&
                    local.ImpactRig(player).Crouched==landing.Crouched && peer.ImpactRig(player).Crouched==landing.Crouched &&
                    launches==1 && drops==1 && ends==1,"control and display resume on both peers");
                string mode=wet ? "braking into wading" : queued ? "impact, queued peer" : "impact";
                Console.WriteLine($"Projected {mode} P{player}, {landing.Step} fixed steps, {corrections} updates, " +
                    $"{landing.Feet.Z:F2} m ahead, crouched={landing.Crouched}.");
            }
        }
        finally
        {
            Il2Cpp.WaterBodyRegistry.Surface=surface;
            Physics.GroundHeight=floor;
            Physics.Support=support;
            Physics.Sweep=sweep;
            Physics.Ceiling=ceiling;
        }
        return checks;
    }
}
