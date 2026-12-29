using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using Pose=HillCrew.V1.Pose;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// Passive opt-in telemetry for one supervised pair. A roof ray is a survey
// only. Proof of travel requires a separate hit from the actual rider's feet.
internal static class RoofTrial
{
    internal static string ModeName { get; private set; }
    private static ICrew watched;
    private static int motions,releases;
    private static SupportMotion movement;
    private static SupportReleased release;
    private static object survey;
    // WalkerModule poses the skeleton in its Frame handler. CrewBus drains
    // messages emitted during dispatch only after every Frame handler returns.
    // Sampling Remote again in FieldProof can see a newly arrived landing while
    // the visible bones still belong to the preceding airborne pose. Read the
    // same interpolant inside that dispatch, then retain the later network state
    // separately. Do not discard the first rendered landing or widen tolerances.
    private static object remote;
    private static Truck queuedDeck;
    private static (object source,long ms,int frame,Pose pose) presented;
    private static void CapturePresentation(Frame clock)
    {
        presented=default;
        if (remote==null) return;
        try
        {
            if (Live.Call(remote,"Sample",clock.NowMs) is Pose pose)
                presented=(remote,clock.NowMs,Time.frameCount,pose);
        }
        catch (Exception) { remote=null; }
    }


    internal static void Configure(string directory)
    {
        ModeName=null;
        ExposureWitness.Enabled=File.Exists(Path.Combine(directory,"exposure")) &&
            File.ReadAllText(Path.Combine(directory,"exposure"))=="observe";
        SwimTrial.FarEnabled=false;
        var path=Path.Combine(directory,"terrain");
        if (!File.Exists(path) || !File.Exists(Path.Combine(directory,"watch")) ||
            new FileInfo(path).Length is <1 or >24) return;
        var name=File.ReadAllText(path).Trim();
        if (name is "Roof" or "Swim" or "Survey" or "Bed") ModeName=name;
        var far=Path.Combine(directory,"far-bank");
        SwimTrial.FarEnabled=name=="Swim" && File.Exists(far) && new FileInfo(far).Length<=8 &&
            File.ReadAllText(far) is "Host" or "Guest";
    }

    private static void Reset()
    {
        motions=releases=0;
        remote=null;
        presented=default;
        movement=default;
        release=default;
        survey=suggestion=null;
        surveyed=diagonal=false;
        alignmentFrame=vaultFrame=-1;
        SwimTrial.Reset();
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        if (ModeName==null) return;
        watched=bus;
        ExposureWitness.Watch(bus,records);
        Reset();
        records.Add(bus.On<SupportMotion>(m=>{ if (m.Player==bus.Current.Me) { movement=m; motions++; } }));
        records.Add(bus.On<SupportReleased>(r=>{ if (r.Player==bus.Current.Me) { release=r; releases++; } }));
        if (ModeName=="Roof") records.Add(bus.On<Frame>(CapturePresentation));
        records.Add(bus.On<Reset>(_=>Reset()));
    }

    internal readonly record struct Rider(ICrew Bus,WalkerModule Walker,IFootGround Trail,Pose Pose,Truck Home,
        Truck Carrier,int Driver,bool Local,Vector3 Feet,Vector3 Hip);
    internal static Point P(Vec value) => new(value.X,value.Y,value.Z);
    internal static Vector3 V(Vec value) => new(value.X,value.Y,value.Z);
    internal static Vec World(Vector3 value) => new(value.x,value.y,value.z);

    internal static bool Observe(GameSession active,FusionPlayer player,out Rider rider)
    {
        rider=default;
        var self=player?.Object;
        var host=active?.Host;
        if (self==null || !self.IsValid || !self.HasInputAuthority || host?.Complete!=true ||
            !Live.Same(self.Runner,active.Runner) || !ReferenceEquals(host.Bus,watched) ||
            self.InputAuthority.RawEncoded!=host.Bus.Current.Me || host.Module<WalkerModule>() is not WalkerModule walker ||
            Live.Get(walker,"actors") is not IDictionary actors || actors.Count!=2 ||
            Live.Get(walker,"trail") is not IFootGround trail) return false;
        object actor=null;
        CrewState who=default,driver=default;
        foreach (DictionaryEntry pair in actors)
        {
            if (Live.Get(pair.Value,"State") is not CrewState state) return false;
            if (state.Mode==Mode.Walking && state.Seat==-1) { who=state; actor=pair.Value; }
            else if (state.Mode==Mode.Driving && state.Current==state.Home && state.Seat==0) driver=state;
            else return false;
        }
        if (actor==null || who.Home.Generation==0 || driver.Home.Generation==0 || who.Home==driver.Home ||
            who.Player==driver.Player || !walker.TryGetHuman(who.Player,out var human) || human.Seated) return false;
        bool local=who.Player==host.Bus.Current.Me;
        var value=local ? Live.Get(Live.Get(walker,"motor"),"Pose") :
            Live.Call(Live.Get(actor,"Remote"),"Sample",host.Bus.Current.NowMs);
        if (value is not Pose pose || pose.Player!=who.Player) return false;
        if (!local && ModeName=="Roof")
        {
            remote=Live.Get(actor,"Remote");
            if (remote==null || !ReferenceEquals(remote,presented.source) || presented.ms!=host.Bus.Current.NowMs ||
                Time.frameCount-presented.frame is <0 or >1 || presented.pose.Player!=who.Player) return false;
            queuedDeck=pose.Support.Truck;
            pose=presented.pose;
        }
        var feet=V(pose.Position);
        if (local)
        {
            var controller=Live.Get(Live.Get(walker,"port"),"controller") as CharacterController;
            if (controller==null || !controller.enabled || !controller.gameObject.activeInHierarchy) return false;
            feet=controller.transform.position;
        }
        rider=new(host.Bus,walker,trail,pose,who.Home,driver.Home,driver.Player,local,feet,V(human.Pelvis.World));
        return true;
    }

    private static bool Panel(Vector3 point,Rigidbody truck,out RaycastHit hit,float above=.15f)
    {
        int water=LayerMask.NameToLayer("Water");
        int mask=~((1<<2)|(water<0 ? 0 : 1<<water));
        return Physics.Raycast(point+Vector3.up*above,Vector3.down,out hit,above+.22f,mask,QueryTriggerInteraction.Ignore) &&
            hit.collider!=null && Live.Same(hit.rigidbody,truck) && hit.normal.y>=.744f;
    }

    // A single edge in the aisle is often just the narrow bumper. Survey
    // the sides of the hood too, at several real standing distances. A
    // measured jump target is only a fallback if no mantle or step works.
    private static object Survey(Rider rider,Rigidbody truck)
    {
        if (Live.Get(rider.Walker,"ground") is not IFootGround road) return null;
        var forward=truck.rotation*Vector3.forward;
        forward.y=0;
        forward=forward.normalized;
        var right=new Vector3(forward.z,0,-forward.x);
        var origin=truck.position;
        float top=float.NegativeInfinity;
        var crest=origin;
        int panels=0;
        bool bed=ModeName=="Bed";
        // Never substitute the highest panel for a usable bed. Pick a
        // standing-sized landing that the active game's truck and pad
        // checks already accept, nearest its centreline first.
        if (bed)
        {
            foreach (float z in new[]{-.55f,-.75f,-.95f,-1.15f,-1.35f,-1.55f,-1.75f,-1.95f,-2.15f,-2.35f})
            {
                if (!Panel(origin+forward*z,truck,out var panel,3.8f)) continue;
                panels++;
                if (!BedTrial.Pad(rider,truck,panel) ||
                    !rider.Trail.CanStand(World(panel.point),ExitSolver.Radius,ExitSolver.Height)) continue;
                top=panel.point.y;
                crest=panel.point;
                break;
            }
        }
        else foreach (var z in new[]{0f,.45f,-.45f,.9f,-.9f,1.35f,-1.35f})
        {
            if (!Panel(origin+forward*z,truck,out var panel,3.8f)) continue;
            panels++;
            if (rider.Trail.CanStand(World(panel.point),ExitSolver.Radius,ExitSolver.Height) &&
                panel.point.y>top) { top=panel.point.y; crest=panel.point; }
        }
        object route=null,jump=null;
        Vector3? front=null;
        Vec fallback=default;
        var edges=new List<object>();
        int starts=0;
        void Lane(Vector3 outward,Vector3 offset,float outer)
        {
            if (route!=null || !float.IsFinite(top)) return;
            for (float reach=outer;reach>=.3f;reach-=.06f)
            {
                if (!Panel(origin+offset+outward*reach,truck,out var lip,3.8f)) continue;
                if (offset.sqrMagnitude<.0001f && Vector3.Dot(outward,forward)>.99f) front=lip.point;
                int open=0;
                float? rise=null;
                var behind=lip.point-outward*.32f;
                bool back=Panel(behind,truck,out var inner,3.8f) &&
                    rider.Trail.CanStand(World(inner.point),ExitSolver.Radius,ExitSolver.Height);
                foreach (float gap in new[]{.52f,.44f,.60f,.37f,.67f,.75f})
                {
                    var start=World(lip.point+outward*gap) with {Y=rider.Feet.y};
                    if (!road.TryFloor(start,out var f) || !ExitSolver.Walkable(f)) continue;
                    start=start with {Y=f.Height};
                    if (!road.CanStand(start,ExitSolver.Radius,ExitSolver.Height)) continue;
                    starts++;
                    open++;
                    rise??=lip.point.y-start.Y;
                    var direction=World(-outward);
                    Vec pad;
                    string method;
                    if (Ledge.TryLanding(rider.Trail,start,direction,false,out var ledge))
                    {
                        method="mantle";
                        pad=ledge;
                    }
                    else if (back && MathF.Abs(inner.point.y-start.Y)<=ExitSolver.MaxStep &&
                        MathF.Abs(lip.point.y-start.Y)<=ExitSolver.MaxStep)
                    {
                        method="step";
                        pad=World(inner.point);
                    }
                    else if (back && jump==null && inner.point.y-start.Y is >0 and <=.80f &&
                        lip.point.y-start.Y<=.80f)
                    {
                        method="jump";
                        pad=World(inner.point);
                    }
                    else continue;
                    if (!Panel(V(pad),truck,out var verified) || MathF.Abs(verified.point.y-pad.Y)>.10f ||
                        !rider.Trail.CanStand(pad,ExitSolver.Radius,ExitSolver.Height)) continue;
                    if (bed && (MathF.Abs(verified.point.y-top)>.12f ||
                        !BedTrial.Approach(rider,truck,verified,-outward))) continue;
                    var path=new {start=P(start),pad=P(pad),direction=P(direction),method,gap,
                        vault=method!="step"};
                    if (method=="jump") { jump=path;fallback=pad;continue; }
                    firstStep=method=="step";
                    firstPad=V(pad);
                    route=path;
                    break;
                }
                edges.Add(new {x=Vector3.Dot(lip.point-origin,right),z=Vector3.Dot(lip.point-origin,forward),
                    height=lip.point.y,open,rise,inside=back ? (float?)inner.point.y : null});
                break;
            }
        }
        if (bed)
        {
            float z=Vector3.Dot(crest-origin,forward);
            foreach (float delta in new[]{0f,-.18f,.18f,-.36f}) {
                Lane(right,forward*(z+delta),1.9f);
                Lane(-right,forward*(z+delta),1.9f);
            }
        }
        else
        {
            foreach (float z in new[]{1.38f,1.58f,1.19f,1.78f,1f,.8f})
                Lane(right,forward*z,1.45f);
            foreach (float x in new[]{0f,.35f,-.35f,.61f,-.61f})
                Lane(forward,right*x,2.65f);
            foreach (float z in new[]{1.38f,1.58f,1.19f,1.78f,1f,.8f})
                Lane(-right,forward*z,1.45f);
            foreach (float z in new[]{0f,-.55f,-1f,-1.4f}) {
                Lane(right,forward*z,1.45f);
                Lane(-right,forward*z,1.45f);
            }
        }
        // A sloped hood can reject every perpendicular approach. Walk a
        // little across its low end, but never credit a projected rise. The
        // same Ledge method as gameplay must accept both hands on the panel.
        int attempts=0;
        object candidate=null;
        void Diagonal(Vector3 bumper)
        {
            float side=(truck.rotation*Vector3.right).y<0 ? 1 : -1;
            foreach (float x in new[]{.12f,.06f,.18f,.24f,0f,.30f,-.08f})
            foreach (float gap in new[]{.60f,.57f,.54f,.49f,.44f,.39f,.34f,.63f})
            {
                var start=World(bumper+forward*gap+right*(side*x)) with {Y=rider.Feet.y};
                if (!road.TryFloor(start,out var f) || !ExitSolver.Walkable(f)) continue;
                start=start with {Y=f.Height};
                if (!road.CanStand(start,ExitSolver.Radius,ExitSolver.Height)) continue;
                starts++;
                foreach (float yaw in new[]{18f,21f,24f,28f,33f,38f})
                {
                    attempts++;
                    var facing=Quaternion.AngleAxis(-side*yaw,Vector3.up)*(-forward);
                    if (!OnHood(rider,truck,start,facing,out var landing)) continue;
                    bool lead=LeadsOnHood(rider,truck,start,facing);
                    if (candidate!=null && !lead) continue;
                    firstStep=false;
                    diagonal=true;
                    stance=V(start);
                    bearing=facing;
                    firstPad=V(landing);
                    candidate=new {start=P(start),pad=P(landing),direction=At(facing),method="mantle",gap,
                        vault=true,diagonal=true,lead};
                    if (lead) return;
                }
            }
        }
        if (route==null && jump==null && front is Vector3 bumper)
        {
            Diagonal(bumper);
            route=candidate;
        }
        goal=crest;
        if (route==null) { firstPad=V(fallback);firstStep=false; }
        surveyed=route!=null || jump!=null;
        return new { panels, starts, attempts, top=float.IsFinite(top) ? (float?)top : null,
            crest=At(crest),route=route??jump,edges=route==null ? edges : null };
    }

    // Re-evaluate from the walked position after each real input. Cabin
    // movement stops within one short step, wider than some usable ledges.
    private static Vector3 goal,firstPad,lastFoot;
    private static bool surveyed,firstStep;
    private static object suggestion;

    private static Vector3 stance,bearing;
    private static bool diagonal;
    private static int alignmentFrame=-1,vaultFrame=-1;
    internal static bool CanVault => ModeName=="Roof" && diagonal && vaultFrame>=0 &&
        Time.frameCount-vaultFrame is >=0 and <20;
    internal static bool CanAlign => ModeName=="Roof" && diagonal && alignmentFrame>=0 &&
        Time.frameCount-alignmentFrame is >=0 and <25;

    private static bool OnHood(Rider r,Rigidbody truck,Vec from,Vector3 direction,out Vec landing) =>
        Ledge.TryLanding(r.Trail,from,World(direction),false,out landing) &&
        landing.Y-from.Y>ExitSolver.MaxStep && Panel(V(landing),truck,out var panel) &&
        Mathf.Abs(panel.point.y-landing.Y)<.1f;

    // The field keyboard queues W and Space in successive updates. Prefer
    // starts that also have a real mantle after one 60 Hz walking update.
    private static bool LeadsOnHood(Rider r,Rigidbody truck,Vec start,Vector3 direction)
    {
        var toe=World(V(start)+direction*.036f);
        return r.Trail.TryFloor(toe,out var floor) && ExitSolver.Walkable(floor) &&
            Mathf.Abs(floor.Height-start.Y)<.08f && OnHood(r,truck,toe with {Y=floor.Height},direction,out _);
    }

    private static object Guide(Rider r,Rigidbody truck)
    {
        vaultFrame=-1;
        if (ModeName is not ("Roof" or "Bed") || !surveyed || !r.Local || !r.Walker.Grounded ||
            r.Pose.SpeedMps>.1f || truck.linearVelocity.magnitude>.1f) return null;
        var p=r.Feet;
        if (!diagonal && suggestion!=null && Vector3.Distance(lastFoot,p)<.045f) return suggestion;
        alignmentFrame=-1;
        lastFoot=p;
        bool supported=Panel(p,truck,out _);
        var to=(supported ? goal : firstPad)-p;
        to.y=0;
        float distance=to.magnitude;
        if (distance<.04f) return null;
        var forward=to.normalized;
        var feet=World(p);
        if (diagonal && !supported && distance<=1.7f)
        {
            Vector3? exact=null;
            foreach (float angle in new[]{0f,-3f,3f,-6f,6f,-12f,12f,-19f,19f})
            {
                var facing=Quaternion.AngleAxis(angle,Vector3.up)*bearing;
                if (!OnHood(r,truck,feet,facing,out _)) continue;
                exact??=facing;
                if (LeadsOnHood(r,truck,feet,facing))
                    return suggestion=new {direction=At(facing),action="vault",via="mantle",distance};
            }
            var move=stance-p;
            move.y=0;
            if (move.magnitude is >=.055f and <=.78f)
            {
                alignmentFrame=Time.frameCount;
                return suggestion=new {direction=At(move.normalized),action="roof-align",via="align",distance=move.magnitude};
            }
            if (exact is Vector3 ready)
            {
                // Test the rider's camera heading too. Even a tiny heading
                // difference can lose the second hand on a cambered fender.
                var camera=Camera.main;
                if (camera!=null && !r.Pose.Crouched && !r.Pose.Carrying &&
                    r.Pose.Support.Truck==default)
                {
                    var facing=Quaternion.AngleAxis(camera.transform.eulerAngles.y,Vector3.up)*Vector3.forward;
                    if (Vector3.Dot(facing,ready)>.999f && OnHood(r,truck,feet,facing,out _))
                        vaultFrame=Time.frameCount;
                }
                return suggestion=new {direction=At(ready),action="roof-vault",via="mantle",distance,canVault=CanVault};
            }
        }
        if (distance<=1.7f)
        {
            foreach (float yaw in new[]{0f,15f,-15f,28f,-28f})
            {
                var facing=Quaternion.AngleAxis(yaw,Vector3.up)*forward;
                if (Ledge.TryLanding(r.Trail,feet,World(facing),false,out var pad) &&
                    pad.Y>feet.Y+ExitSolver.MaxStep && Panel(V(pad),truck,out var hit) &&
                    (ModeName!="Bed" || BedTrial.Approach(r,truck,hit,facing)))
                    return suggestion=new {direction=At(facing),action="vault",via="mantle",distance};
            }
        }
        // Step only along a presently clear floor. A rise in the next
        // footprint must use an ordinary jump, never synthetic motion.
        bool clear=true;
        for (int i=1;i<=4;i++)
        {
            var toe=World(p+forward*(i*.10f));
            if (!r.Trail.TryFloor(toe,out var floor) || !ExitSolver.Walkable(floor) ||
                MathF.Abs(floor.Height-feet.Y)>ExitSolver.MaxStep ||
                !r.Trail.CanStand(toe with {Y=floor.Height},ExitSolver.Radius,ExitSolver.Height))
            { clear=false; break; }
        }
        bool walk=clear && (supported || firstStep || distance>1f);
        return suggestion=new {direction=At(forward),action=walk?"step-forward":"vault",
            via=walk?"step":"jump",distance};
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        if (ModeName is not ("Roof" or "Bed" or "Survey")) return null;
        try
        {
            if (!Observe(active,player,out var r) ||
                r.Bus.FindTruck(r.Carrier) is not VehicleBase car || car==null || car.cachedRigidbody==null) return null;
            var body=car.cachedRigidbody;
            if (survey==null && r.Local && r.Walker.Grounded && body.linearVelocity.magnitude<.2f)
                survey=Survey(r,body);
            var contact=r.Pose.Support;
            bool measured=Panel(r.Feet,body,out var hit);
            bool resolved=r.Walker.ResolveSupport(contact,out var anchor,out var normal,out var velocity);
            var camera=Camera.main;
            return new
            {
                frame=Time.frameCount, rider=r.Pose.Player, local=r.Local, home=r.Home.NetworkId,
                presentationFrame=ModeName=="Roof" && !r.Local ? presented.frame : Time.frameCount,
                nextSupport=ModeName=="Roof" && !r.Local ? queuedDeck.NetworkId : contact.Truck.NetworkId,
                driver=r.Driver, truck=r.Carrier.NetworkId, generation=r.Carrier.Generation,
                spray=SprayTrial.Read(r,car),
                center=At(body.position), speed=body.linearVelocity.magnitude,
                ahead=Vector3.Dot(body.linearVelocity,body.rotation*Vector3.forward),
                root=At(r.Feet), hip=At(r.Hip),
                measured, gap=measured ? (float?)(r.Feet.y-hit.point.y) : null,
                resolved, attached=contact.Truck==r.Carrier, point=P(contact.LocalPoint),
                world=P(anchor), up=normal.Y, velocity=P(velocity), stride=r.Pose.SpeedMps,
                crouched=r.Pose.Crouched, ground=r.Local && r.Walker.Grounded,
                caught=r.Local && r.Walker.Traversal.Phase==TraversalPhase.Hanging,
                roll=camera==null ? (float?)null : Mathf.DeltaAngle(0,camera.transform.eulerAngles.z),
                motions, releases, delta=P(movement.Delta), jump=release.Jumped,
                releasedTruck=release.Contact.Truck.NetworkId, releasedGeneration=release.Contact.Truck.Generation,
                inherited=P(release.Velocity), survey=r.Local ? survey : null, guide=Guide(r,body)
            };
        }
        catch (Exception error) { return new {issue=error.GetBaseException().GetType().Name}; }
    }
}
