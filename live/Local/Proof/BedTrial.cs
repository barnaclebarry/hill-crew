using System;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using UnityEngine.InputSystem;
using static HillCrew.Local.RoofTrial;
using static HillCrew.Local.FieldSurvey;

namespace HillCrew.Local;

// An exterior rider keeps seat -1. Occupancy and physical motion come from
// the active player's resolved support and the visible rig on each peer.
internal static class BedTrial
{
    // A mantle can finish .32 m inside the panel. A seated rider needs
    // .40 m for elbows, so allow one measured step along the same panel.
    internal static bool Pad(Rider rider,Rigidbody truck,RaycastHit hit)
    {
        var inverse=Quaternion.Inverse(truck.rotation);
        return Live.Same(truck,hit.rigidbody) && rider.Walker.IsBed(new RideContact(rider.Carrier,
            World(inverse*(hit.point-truck.position)),World(inverse*hit.normal)));
    }

    internal static bool Approach(Rider rider,Rigidbody truck,RaycastHit hit,Vector3 facing)
    {
        if (Pad(rider,truck,hit)) return true;
        for (int i=1;i<=4;i++)
        {
            if (!Physics.Raycast(hit.point+facing*(.10f*i)+Vector3.up*.19f,Vector3.down,out var p,
                .36f,~(1<<2),QueryTriggerInteraction.Ignore) || !Live.Same(truck,p.rigidbody) ||
                MathF.Abs(p.point.y-hit.point.y)>.09f || p.normal.y<.94f ||
                !rider.Trail.CanStand(World(p.point),ExitSolver.Radius,ExitSolver.Height) ||
                (i==4 && !Pad(rider,truck,p))) return false;
        }
        return true;
    }

    // An optional straight W pulse requires the actual Host truck, a
    // stationary supported passenger and an unobstructed lane. Recheck
    // briefly while parked. No commands, collider or vehicle state writes.
    private static float nextScan;
    private static bool clear;
    private static Truck surveyed;
    private static bool Lane(VehicleBase car,Rigidbody body,Truck id)
    {
        if (body.linearVelocity.magnitude>.12f) return false;
        float now=Time.realtimeSinceStartup;
        if (surveyed==id && nextScan>now) return clear;
        surveyed=id;
        nextScan=now+.35f;
        clear=false;
        var info=car.GetComponent<VehicleCustomizationController>()?.CurrentCarInfo;
        if (info==null || !info.hasBed) return false;
        var bounds=info.CarColliderBounds;
        var forward=body.rotation*Vector3.forward;
        forward.y=0;
        forward=forward.normalized;
        var right=new Vector3(forward.z,0,-forward.x);
        var front=body.position+forward*(bounds.center.z+bounds.extents.z+.5f);
        int mask=~(1<<2);
        foreach (float x in new[]{0f,-bounds.extents.x,bounds.extents.x})
        {
            var origin=front+right*x;
            float previous=0;
            for (int i=0;i<=22;i++)
            {
                var from=origin+forward*i+Vector3.up*2.8f;
                if (!Physics.Raycast(from,Vector3.down,out var hit,5,mask,QueryTriggerInteraction.Ignore) ||
                    hit.rigidbody!=null || hit.normal.y<.91f ||
                    hit.collider.gameObject.layer==LayerMask.NameToLayer("Water") ||
                    (i>0 && MathF.Abs(hit.point.y-previous)>.24f) ||
                    Physics.Raycast(hit.point+Vector3.up*.25f,Vector3.up,2.5f,mask,
                        QueryTriggerInteraction.Ignore)) return false;
                previous=hit.point.y;
            }
        }
        return clear=true;
    }

    internal static object Sample(GameSession active,FusionPlayer player)
    {
        try
        {
            if (!GripTrial.Read(active,player,out var r)) return null;
            var support=r.Pose.Support;
            if (support==default ||
                active.Host.Bus.FindTruck(support.Truck) is not VehicleBase car || car==null ||
                car.cachedRigidbody==null) return null;
            var body=car.cachedRigidbody;
            bool floor=r.Walker.ResolveSupport(support,out var point,out var normal,out var velocity);
            bool bed=floor && r.Walker.IsBed(support);
            if (!bed && !r.Pose.BedSeated && ModeName!="Survey") return null;
            var keys=Keyboard.current;
            var inverse=Quaternion.Inverse(body.rotation);
            var camera=Camera.main;
            var port=Live.Get(r.Walker,"port") as IFootGround;
            bool keyboard=keys!=null && keys.added && keys.enabled;
            string hint=r.Local && ModeName=="Bed" ? active.BedPrompt : "";
            return new
            {
                frame=Time.frameCount,rider=r.Pose.Player,local=r.Local,
                truck=support.Truck.NetworkId,generation=support.Truck.Generation,
                down=r.Local && keyboard && keys.jKey.isPressed,
                sitHint=hint=="J   sit in bed",standHint=hint=="J   stand up",
                drive=!r.Local && keyboard && keys.wKey.isPressed,
                clear=ModeName=="Bed" && !r.Local && r.Pose.BedSeated && bed &&
                    active.Host.Bus.Current.IsHost && Lane(car,body,support.Truck),
                weight=Live.Get(r.Rig,"BedWeight") as float?,
                available=r.Local && r.Walker.BedAvailable,seated=r.Pose.BedSeated,
                cabin=r.Rig.Seated,crouch=r.Pose.Crouched,grounded=r.Local && r.Walker.Grounded,
                floor,bed,canStand=port?.CanStand(r.Feet,ExitSolver.Radius,ExitSolver.Height),
                center=At(body.position),rotation=At(body.rotation.eulerAngles),
                ahead=Vector3.Dot(body.linearVelocity,body.rotation*Vector3.forward),
                height=r.Local && camera!=null ? (float?)(camera.transform.position.y-r.Feet.Y) : null,
                stride=r.Pose.SpeedMps,point=P(support.LocalPoint),world=P(point),up=normal.Y,velocity=P(velocity),
                feet=At(inverse*(V(r.Feet)-body.position)),hip=At(inverse*(V(r.Rig.Pelvis.World)-body.position)),
                left=At(inverse*(V(r.Rig.LeftBoot.World)-body.position)),
                right=At(inverse*(V(r.Rig.RightBoot.World)-body.position))
            };
        }
        catch (Exception e) { return new { issue=e.GetBaseException().GetType().Name }; }
    }
}
