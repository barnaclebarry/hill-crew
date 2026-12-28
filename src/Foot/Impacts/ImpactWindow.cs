using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot;

internal interface IImpactProbe
{
    bool ReadPoint(Truck truck,Vec local,out Vec contact,out Vec velocity,out Vec angular);
    bool ReadImpact(Truck truck,Vec local,out ChassisReading reading);
}

internal readonly record struct ChassisReading(Truck Truck,Vec Local,Vec Contact,Vec Velocity,Vec Angular,
    Vec Up,Vec Forward,float Brake,float Travel,float Compression,float ImpactTime,float ImpactSpeed,bool Hard);

public readonly record struct ImpactReading(Truck Truck,Vec Contact,Vec Velocity,Vec Angular,
    float Up,float Brake,float Travel,float Compression,float Delta,float Deceleration,
    bool Hard,bool Gripped,bool Seated,FallCause Cause);

// A discontinuity, a support change and ordinary suspension travel are
// not collision impulses. Compare a short history at this rider's anchor.
// Values are conservative testable HC policy pending vehicle calibration.
internal sealed class ImpactWindow
{
    private readonly Queue<(double Time,ChassisReading Point)> history = new();
    private ChassisReading previous;
    private double last;
    private static Vector3 V(Vec p) => new(p.X,p.Y,p.Z);
    private static float Speed(Vec p) => V(p).Length();
    internal static bool Unit(Vec value) => FootMath.DistanceSquared(value,default) is >=.98f and <=1.02f;
    internal static bool Valid(ChassisReading r) =>
        r.Truck.NetworkId!=0 && r.Truck.Generation!=0 && FootMath.DistanceSquared(default,r.Local)<=36 &&
        FootMath.Valid(r.Contact) && Speed(r.Velocity)<=100 && Speed(r.Angular)<=40 &&
        Unit(r.Up) && Unit(r.Forward) && MathF.Abs(Vector3.Dot(V(r.Up),V(r.Forward)))<.02f &&
        r.Compression is >=0 and <=1 && r.Travel is >=0 and <=3 && r.Brake is >=0 and <=1 &&
        float.IsFinite(r.ImpactTime) && r.ImpactSpeed is >=0 and <=250;

    internal void Clear() => history.Clear();

    internal bool Test(double time,ChassisReading now,Pose pose,out ImpactReading observed,out ChassisReading launch)
    {
        observed=default;
        launch=now;
        var grip=pose.Grip!=default;
        if (!double.IsFinite(time) || !Valid(now) || pose.Water!=WaterMotion.Dry ||
            pose.Support==default && (!grip || !pose.Hanging) || pose.Support!=default && pose.Support.Truck!=now.Truck ||
            grip && pose.Grip.Truck!=now.Truck || FootMath.DistanceSquared(pose.Position,now.Contact)>6.25f)
        { Clear(); return false; }
        if (history.Count!=0)
        {
            if (time<=last) return false;
            float dt=(float)(time-last);
            float slack=.20f+dt*(MathF.Max(Speed(previous.Velocity),Speed(now.Velocity))+7);
            if (dt>.10f || now.Truck!=previous.Truck || FootMath.DistanceSquared(now.Local,previous.Local)>.49f ||
                FootMath.DistanceSquared(now.Contact,previous.Contact)>slack*slack) Clear();
        }
        while (history.Count>0 && (time-history.Peek().Time>.125 || history.Count>=32)) history.Dequeue();
        FallCause cause=FallCause.None;
        float change=0,decel=0;
        bool fresh=false;
        if (history.Count!=0)
        {
            var first=history.Peek();
            var prior=first.Point;
            float span=(float)(time-first.Time);
            float strain=grip ? 1.45f : pose.BedSeated ? 1.25f : 1f;
            var dv=V(now.Velocity)-V(prior.Velocity);
            change=dv.Length();
            float toward=Vector3.Dot(V(prior.Forward),V(prior.Velocity));
            float slowdown=-MathF.Sign(toward)*Vector3.Dot(V(prior.Forward),dv);
            decel=slowdown/MathF.Max(span,.005f);
            float dropping=-Vector3.Cross(V(now.Angular),V(now.Up)).Y;
            float vertical=MathF.Abs(dv.Y);
            fresh=now.Hard && now.ImpactTime>previous.ImpactTime && now.ImpactSpeed>=2;
            // Predict a lost deck only if the tilt itself is increasing.
            // A stationary side slope and a rapid yaw are both insufficient.
            if (!ExitSolver.Walkable(new(0,now.Up.Y)) && ExitSolver.Walkable(new(0,prior.Up.Y)) ||
                now.Up.Y<.94f && dropping>.7f*strain && now.Up.Y<prior.Up.Y &&
                    !ExitSolver.Walkable(new(0,now.Up.Y-dropping*(.18f/strain))))
                cause=FallCause.Rollover;
            else if (fresh && change>=1.8f*strain && now.ImpactSpeed>=3.2f*strain)
                cause=FallCause.Impact;
            else if (now.Brake>=.45f && MathF.Abs(toward)>=3*strain &&
                slowdown>=1.6f*strain && decel>=13*strain)
                cause=FallCause.Brake;
            else if (vertical>=2.6f*strain && vertical>=change*.7f &&
                MathF.Abs(now.Compression-prior.Compression)*MathF.Max(now.Travel,prior.Travel)>=.055f*strain)
                cause=FallCause.Bump;
            // Preserve incoming inertia on a sudden stop. An upward kick
            // instead uses the velocity just measured at the moving support.
            if (cause is FallCause.Brake or FallCause.Impact) launch=previous;
        }
        observed=new(now.Truck,now.Contact,now.Velocity,now.Angular,now.Up.Y,now.Brake,now.Travel,
            now.Compression,change,decel,fresh,grip,pose.BedSeated,cause);
        previous=now;
        last=time;
        history.Enqueue((time,now));
        return cause!=FallCause.None;
    }
}
