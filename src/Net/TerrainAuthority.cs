#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Net;

// Both operations resolve geometry on this instance. A contact is not permission
// to set the rider's position, velocity, standing room or water surface.
public delegate bool SupportLookup(RideContact contact,out Vec world,out Vec normal,out Vec velocity);
public delegate bool WaterLookup(Vec near,out float surface);

public sealed partial class NetworkModule
{
    private SupportLookup? support;
    private WaterLookup? water;
    public void SetTerrain(SupportLookup? resolve,WaterLookup? surface)
    {
        support=resolve;
        water=surface;
        if(authority==null) return;
        authority.ResolveRide=resolve;
        authority.ResolveWater=surface;
    }
}

internal sealed partial class CrewAuthority
{
    internal SupportLookup? ResolveRide {get;set;}
    internal WaterLookup? ResolveWater {get;set;}
    private readonly record struct Inertia(Vector3 Speed,long Until);
    private readonly Dictionary<int,Inertia> carriedSpeed=new();
    private readonly Dictionary<int,(long At,float Budget)> swimBudget=new();
    private static Vector3 World(Vec v) => new(v.X,v.Y,v.Z);
    private bool Swimming(int player) => poses.TryGetValue(player,out var prior) && prior.Water==WaterMotion.Swimming;

    private bool Waterline(Pose pose,long now,out float reserve)
    {
        reserve=0;
        if(pose.Water==WaterMotion.Dry) return pose.SurfaceY==0 && pose.Stroke==0 && pose.SwimDirection==default;
        if(pose.Water>WaterMotion.Swimming || !float.IsFinite(pose.SurfaceY) ||
            ResolveWater==null || !ResolveWater(pose.Position,out float local) ||
            !float.IsFinite(local) || MathF.Abs(local-pose.SurfaceY)>.38f) return false;
        float depth=pose.SurfaceY-pose.Position.Y;
        if(pose.Water==WaterMotion.Wading)
            return depth is >0 and <=1.46f && (!pose.Crouched || depth<=.84f) &&
                pose.Stroke==0 && pose.SwimDirection==default;
        if(pose.Crouched || pose.Support!=default || !(depth>=1.1f && depth<=1.48f) ||
            pose.SpeedMps>1.7f || !(pose.Stroke>=0 && pose.Stroke<1) ||
            pose.SwimDirection!=default && (!Unit(pose.SwimDirection) || MathF.Abs(pose.SwimDirection.Y)>.01f)) return false;
        // Measure sustained motion separately from the more permissive dry
        // jump allowance. The free surface can rise without consuming range.
        reserve=.55f;
        if(swimBudget.TryGetValue(pose.Player,out var old) && poses.TryGetValue(pose.Player,out var prior))
        {
            Vector3 delta=World(pose.Position)-World(prior.Position);
            delta.Y=0;
            reserve=Math.Min(3,old.Budget+(now-old.At)*.0017f)-delta.Length();
        }
        return reserve>=0;
    }

    private bool TerrainDistance(CrewState member,Pose pose,long elapsed,out float metres,out Inertia next,out float swim)
    {
        int player=member.Player;
        metres=0;
        next=default;
        if(!Waterline(pose,time,out swim)) return false;
        bool aboard=pose.Support!=default;
        var before=poses.GetValueOrDefault(player);
        Vector3 delta=World(pose.Position)-World(member.Position);
        if(aboard)
        {
            var hit=pose.Support;
            if(hit.Truck.Generation==0 || !trucks.TryGetValue(hit.Truck,out var car) ||
                !Near(hit.LocalPoint,default,6) || !Unit(hit.LocalNormal) ||
                ResolveRide==null || !ResolveRide(hit,out var world,out var normal,out var velocity) ||
                !Finite(world) || !Unit(normal) || normal.Y<.45f ||
                !Finite(velocity) || !Near(velocity,default,100) ||
                !Near(world,car.Position,6) || !Near(world,pose.Position,.65f+Math.Min(5,.32f*World(velocity).Length())))
                return false;
            if(before.Support.Truck==hit.Truck)
            {
                // The seat-free surface can travel arbitrarily far. Spend
                // locomotion only on paths relative to the verified deck.
                delta=World(hit.LocalPoint)-World(before.Support.LocalPoint);
            }
            next=new(World(velocity),time+1350);
        }
        else if(pose.Water!=WaterMotion.Swimming && carriedSpeed.TryGetValue(player,out var inertia) &&
            inertia.Until>time-elapsed)
        {
            // Subtract only the component parallel to the last measured
            // contact velocity. Never turn a jump into sideways free travel.
            float speed=inertia.Speed.Length();
            if(speed>.001f)
            {
                Vector3 unit=inertia.Speed/speed;
                float coast=(Math.Min(time,inertia.Until)-(time-elapsed))*.001f;
                delta-=unit*Math.Clamp(Vector3.Dot(delta,unit),0,speed*coast);
                if(time<inertia.Until) next=inertia;
            }
        }
        metres=delta.Length();
        return float.IsFinite(metres);
    }

    private void CommitTerrain(Pose pose,Inertia speed,float swim)
    {
        if(speed.Until>time) carriedSpeed[pose.Player]=speed;
        else carriedSpeed.Remove(pose.Player);
        if(pose.Water==WaterMotion.Swimming) swimBudget[pose.Player]=(time,swim);
        else swimBudget.Remove(pose.Player);
    }
}
