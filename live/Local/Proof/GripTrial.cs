using System;
using System.Collections;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;
using Pose=HillCrew.V1.Pose;
using static HillCrew.Local.RoofTrial;

namespace HillCrew.Local;

// The input request completes after key-up. Retain the most recent hold
// in each process so an observer can cross-check the shared interval.
internal static class GripTrial
{
    private static ICrew watched;
    private static int attempts,releases;
    internal static bool Parked => releases==1;
    private static int current;
    private static long releaseAt;
    private static GripReleased release;
    private static GripContact held,last;
    private static long begin,end,gap;
    private static int samples,frame;
    private static float error;
    private static SkinHold skin;
    private static Vec anchor,farPoint,farFeet;
    private static long movedAt,driveAt,throttleAt;
    private static bool heldAtRelease;

    private static bool Pressed(bool driver)
    {
        var keys=Keyboard.current;
        return keys!=null && keys.added && keys.enabled && (driver ? keys.wKey : keys.zKey).isPressed;
    }

    internal static void Watch(ICrew bus,ICollection<IDisposable> records)
    {
        watched=bus;
        Clear();
        GripPresentation.Watch(bus,records);
        records.Add(bus.On<GripReleased>(e=>
        {
            if (e.Player!=bus.Current.Me) return;
            release=e;
            heldAtRelease=Pressed(false);
            releaseAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            releases++;
        }));
        records.Add(bus.On<Reset>(_=>Clear()));
        records.Add(bus.On<MemberLeft>(_=>Clear()));
    }

    private static void Clear()
    {
        GripLoadSurvey.Clear();
        GripHangSurvey.Clear();
        current=attempts=releases=samples=frame=0;
        held=last=default;
        release=default;
        anchor=farPoint=farFeet=default;
        heldAtRelease=false;
        movedAt=driveAt=throttleAt=releaseAt=begin=end=gap=0;
        error=0;
        skin=default;
    }

    internal readonly record struct Actor(WalkerModule Walker,HumanRig Rig,Pose Pose,bool Local,Vec Feet);

    internal static bool Read(GameSession active,FusionPlayer player,out Actor rider)
    {
        rider=default;
        var self=player?.Object;
        var host=active?.Host;
        if (self==null || !self.IsValid || !self.HasInputAuthority || host?.Complete!=true ||
            !Live.Same(self.Runner,active.Runner) || !ReferenceEquals(host.Bus,watched) ||
            self.InputAuthority.RawEncoded!=host.Bus.Current.Me ||
            host.Module<WalkerModule>() is not WalkerModule walker ||
            Live.Get(walker,"actors") is not IDictionary actors || actors.Count!=(FleetHangTrial.Enabled ? 3 : 2)) return false;

        foreach (DictionaryEntry entry in actors)
        {
            if (Live.Get(entry.Value,"State") is not CrewState who) return false;
            if (who.Mode!=Mode.Walking || FleetHangTrial.Enabled && who.Player!=host.Bus.Current.Me) continue;
            if (rider.Walker!=null || who.Seat!=-1 || !walker.TryGetHuman(who.Player,out var human) ||
                human.Seated || Live.Get(entry.Value,"WalkFeet") is not Vec feet) return false;
            bool local=who.Player==host.Bus.Current.Me;
            var value=local ? Live.Get(Live.Get(walker,"motor"),"Pose") :
                Live.Call(Live.Get(entry.Value,"Remote"),"Sample",host.Bus.Current.NowMs);
            if (value is not Pose pose || pose.Player!=who.Player) return false;
            if (local)
            {
                var capsule=Live.Get(Live.Get(walker,"port"),"controller") as CharacterController;
                if (capsule==null || !capsule.enabled || !capsule.gameObject.activeInHierarchy) return false;
                feet=World(capsule.transform.position);
            }
            rider=new(walker,human,pose,local,feet);
        }
        return rider.Walker!=null;
    }

    internal static object Contact(GripContact p) => p==default ? null : new
    {
        truck=p.Truck.NetworkId,generation=p.Truck.Generation,part=p.Part.ToString(),
        point=P(p.LocalPoint),normal=P(p.LocalNormal)
    };

    internal static float? PalmError(Actor rider,Vec world,Vec outward)
    {
        var rig=rider.Rig;
        if (Live.Get(rig,"GripWeight") is not float value || !(value>=.999f) ||
            Live.Get(rig,"LeftPalm") is not RigContact left || Live.Get(rig,"RightPalm") is not RigContact right)
            return null;
        return Miss(rider.Pose.Grip.Part,world,outward,V(left.World),V(right.World));
    }

    private static float? Miss(GripPart part,Vec world,Vec outward,Vector3 left,Vector3 right)
    {
        var side=new Vector3(-outward.Z,0,outward.X).normalized;
        float reach=part==GripPart.Door ? .07f : .17f;
        float miss=MathF.Max(Vector3.Distance(left,V(world)-side*reach),
            Vector3.Distance(right,V(world)+side*reach));
        return float.IsFinite(miss) ? miss : null;
    }

    // Count the independent Unity readback on exactly the same committed
    // frames as the solver. Retain a mixed mask as -1 even after release.
    private readonly record struct SkinHold(int frames,int eyes,int mask,int shadow,float error)
    {
        public SkinHold Observe(Actor rider,Vec point,Vec normal)
        {
            if (RiderPoseTrial.ReadSkin(rider.Walker,rider.Pose.Player) is not { } model ||
                Miss(rider.Pose.Grip.Part,point,normal,model.Left,model.Right) is not float distance)
                return this;
            return new(frames+1,eyes+(model.First?1:0),frames==0 || mask==model.Mask ? model.Mask : -1,
                frames==0 || shadow==model.Shadow ? model.Shadow : -1,MathF.Max(error,distance));
        }
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        try
        {
            if (!Read(active,player,out var r)) { held=default; return null; }
            var who=r.Pose.Player;
            var grip=r.Pose.Grip;
            if (grip!=default && (grip!=held || current!=who))
            {
                current=who;
                last=grip;
                attempts++;
                begin=end=gap=samples=frame=0;
                anchor=farPoint=farFeet=default;
                movedAt=driveAt=throttleAt=0;
                heldAtRelease=false;
                error=0;
                skin=default;
            }
            held=grip;
            var keys=Keyboard.current;
            bool keyboard=r.Local && keys!=null && keys.added && keys.enabled;
            bool down=keyboard && keys.zKey.isPressed;
            var offer=r.Local ? r.Walker.GripOffer : default;
            var target=grip!=default ? grip : offer;
            bool resolved=r.Walker.ResolveGrip(target,out var point,out var normal,out var velocity);
            float? miss=resolved && grip!=default ? PalmError(r,point,normal) : null;
            if (grip!=default && (!r.Local || down) && frame!=Time.frameCount && miss is float m &&
                !r.Pose.Carrying && !r.Pose.Hanging && !r.Pose.BedSeated && r.Pose.Water==WaterMotion.Dry &&
                (!r.Local || r.Walker.Grounded))
            {
                frame=Time.frameCount;
                long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (samples++==0) { begin=now; anchor=farPoint=point; }
                else gap=Math.Max(gap,now-end);
                if (!r.Local && Pressed(true))
                {
                    if (driveAt==0) driveAt=now;
                    // On a local input owner lastConfirmedInput can be
                    // neutral while the current native frame is driving.
                    if (throttleAt==0 && player.Object.Id.Raw==grip.Truck.NetworkId &&
                        GameInput.IsReady && GameInput.PlayerInputActions.m_Driving_Throttle.IsPressed() &&
                        player.CurrentFrameInput.Throttle>.05f) throttleAt=now;
                }
                // Keep the farthest independent two-palm observation, even
                // after the grip drops and the user releases the key.
                if (Vector3.Distance(V(anchor),V(point))>Vector3.Distance(V(anchor),V(farPoint)))
                {
                    movedAt=now;
                    farPoint=point;
                    farFeet=r.Feet;
                }
                end=now;
                error=MathF.Max(error,m);
                skin=skin.Observe(r,point,normal);
            }
            return new
            {
                frame=Time.frameCount, rider=who, local=r.Local, keyboard, down, feet=P(r.Feet),
                offer=Contact(offer), grip=Contact(grip), hanging=r.Pose.Hanging,
                high=GripHangSurvey.Enabled ? null : GripLoadSurvey.Read(active,r,target,last,resolved,point),
                overhead=GripHangSurvey.Read(active,r,offer,resolved),
                reach=GripHangSurvey.Enabled && r.Local ? Live.Get(r.Walker,"LastReach") as string : null,
                stop=GripHangSurvey.Enabled && r.Local ? Live.Get(r.Walker,"LastGripStop") as string : null,
                reachSpeed=GripHangSurvey.Enabled && r.Local ? Live.Get(r.Walker,"LastReachSpeed") : null,
                visual=GripPresentation.Read(active,r,resolved,point,normal),
                resolved, point=P(point), normal=P(normal), velocity=P(velocity), palmError=miss,
                left=P(r.Rig.LeftWrist.World),right=P(r.Rig.RightWrist.World),
                attempts, heldRider=current,last=Contact(last),samples,begin,end,gap,anchor=P(anchor),error,skin,
                travel=new { movedAt,driveAt,throttleAt,heldAtRelease,point=P(farPoint),feet=P(farFeet),driveDown=!r.Local && Pressed(true) },
                releases,releaseAt,released=Contact(release.Contact),releasedBy=release.Player,
                releaseVelocity=P(release.Velocity)
            };
        }
        catch (Exception e) { return new { issue=e.GetBaseException().GetType().Name }; }
    }
}
