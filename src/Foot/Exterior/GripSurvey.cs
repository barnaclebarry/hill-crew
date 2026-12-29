using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class UnityFootPort : IGripSurvey
{
    internal IReadOnlyDictionary<(Truck,int),CabinSeat> Doors { get; set; }

    // A generic body collider is not a ladder. Only use an accessory
    // identified on the struck child, a measured sill or a bumper face.
    private GripPart Part(object hit,FrameOfBody frame,RideContact sample)
    {
        var tr=Live.Get(Live.Get(hit,"collider"),"transform");
        var root=Live.Get(frame.Body,"transform");
        for (int i=0;i<5 && Live.Alive(tr) && !Live.Same(tr,root);i++,tr=Live.Get(tr,"parent"))
        {
            if (Live.Get(tr,"name") is not string raw) continue;
            string name=raw.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant();
            if (name.Contains("doorhandle") || name.Contains("doorlatch")) return GripPart.Door;
            if (name.Contains("bumper")) return GripPart.Bumper;
            if (name.Contains("ladder")) return GripPart.Ladder;
            if (name.Contains("rollbar") || name.Contains("rollcage")) return GripPart.RollBar;
            if (name.Contains("roofrack") || name.Contains("roofrail")) return GripPart.RoofRack;
        }

        var local=sample.LocalPoint;
        var normal=sample.LocalNormal;
        if (Doors!=null && MathF.Abs(normal.X)>.65f)
            for (int seat=0;seat<=3;seat++)
            {
                if (!Doors.TryGetValue((frame.Truck,seat),out var row)) continue;
                var sill=row.LocalDoor;
                if (sill.X*normal.X>0 && MathF.Abs(local.X-sill.X)<.35f &&
                    MathF.Abs(local.Z-sill.Z)<=.27f && MathF.Abs(local.Y-sill.Y-.85f)<=.22f) return GripPart.Door;
            }
        if (MathF.Abs(normal.Z)<.72f) return GripPart.None;
        var bounds=Live.Get(Info(frame.Truck),"CarColliderBounds");
        if (!Live.TryPosition(Live.Get(bounds,"center"),out var c) ||
            !Live.TryPosition(Live.Get(bounds,"extents"),out var r) || r.Z is <1.25f or >5 ||
            r.Y is <.30f or >2.5f || r.X is <.55f or >2.5f) return GripPart.None;
        var q=DeckPoint.Subtract(local,c);
        return q.Z*normal.Z>0 && MathF.Abs(MathF.Abs(q.Z)-r.Z)<=.22f &&
            MathF.Abs(q.X)<r.X-.16f && q.Y>=-r.Y-.12f && q.Y<-.1f*r.Y ?
            GripPart.Bumper : GripPart.None;
    }

    private static bool GripHit(object hit,FrameOfBody frame,out RideContact sample)
    {
        sample=default;
        if (!Live.Same(frame.Body,Live.Get(hit,"rigidbody")) ||
            !Live.TryPosition(Live.Get(hit,"point"),out var world) ||
            !Live.TryPosition(Live.Get(hit,"normal"),out var n)) return false;
        sample=frame.Local(world,n);
        return true;
    }

    private bool Inspect(FrameOfBody frame,GripContact contact,out GripPoint grip)
    {
        grip=default;
        if (!GripPoint.Plausible(contact)) return false;
        var point=frame.World(contact.LocalPoint);
        var normal=frame.Direction(contact.LocalNormal);
        if (MathF.Abs(normal.Y)>=.65f) return false;
        var inward=new Vec(-normal.X,-normal.Y,-normal.Z);
        var outward=new Vec(.25f*normal.X,.25f*normal.Y,.25f*normal.Z);
        var origin=DeckPoint.Add(point,outward);
        if (!Ray(origin,inward,.31f,floorMask,ignore,out var hit) ||
            !GripHit(hit,frame,out var sample) ||
            FootMath.DistanceSquared(sample.LocalPoint,contact.LocalPoint)>.0025f ||
            FootMath.DistanceSquared(sample.LocalNormal,contact.LocalNormal)>.06f ||
            Part(hit,frame,sample)!=(contact.Part==GripPart.RoofEdge ? GripPart.None : contact.Part)) return false;
        bool edge=contact.Part==GripPart.RoofEdge;
        if (edge && !RoofLip(frame,sample,false,out _)) return false;
        // Both palms must reach the same body, even on a compound collider.
        float yaw=MathF.Atan2(inward.X,inward.Z)*180/MathF.PI;
        float span=edge ? .17f : .16f;
        for (int side=-1;side<=1;side+=2)
        {
            if (!Ray(FootMath.Offset(origin,yaw,side*span,0,0),inward,.34f,floorMask,ignore,out var palm) ||
                !Live.Same(frame.Body,Live.Get(palm,"rigidbody")) ||
                !Live.TryPosition(Live.Get(palm,"point"),out var touch) ||
                FootMath.DistanceSquared(touch,FootMath.Offset(point,yaw,side*span,0,0))>(edge ? .0036f : .0081f) ||
                edge && (!GripHit(palm,frame,out var surface) ||
                    FootMath.DistanceSquared(surface.LocalNormal,contact.LocalNormal)>.12f)) return false;
        }
        if (!Live.TryPosition(Live.Call(frame.Body,"GetPointVelocity",Live.Vector(point)),out var velocity))
            return false;
        grip=new(contact,point,normal,velocity);
        if (edge && !grip.SteadyForHop &&
            Live.TryPosition(Live.Get(frame.Body,"linearVelocity"),out var bodySpeed) &&
            FootMath.DistanceSquared(bodySpeed,default)<=.08f*.08f)
            grip=grip with {SettledBody=true};
        return grip.Valid;
    }

    bool IGripSurvey.Read(GripContact contact,out GripPoint grip)
    {
        grip=default;
        return GripPoint.Plausible(contact) && Masks() && ReadBody(contact.Truck,null,out var frame) &&
            Inspect(frame,contact,out grip);
    }

    bool IGripSurvey.Find(Pose actor,float yaw,bool high,out GripPoint grip)
    {
        grip=default;
        if (Tracked==null || !float.IsFinite(yaw) || !FootMath.Valid(actor.Position) || !Masks()) return false;
        var dir=FootMath.Offset(default,yaw,0,0,1);
        ReadOnlySpan<float> rows=high ? stackalloc float[]{1.77f} :
            actor.Crouched ? stackalloc float[]{.70f,.98f,.50f,1.14f} :
            stackalloc float[]{1.02f,1.28f,.87f,1.52f};
        foreach (float row in rows)
        {
            var origin=actor.Position with {Y=actor.Position.Y+row};
            if (!Ray(origin,dir,high ? .44f : .64f,floorMask,ignore,out var hit)) continue;
            var body=Live.Get(hit,"rigidbody");
            if (!Live.Alive(body)) continue;
            foreach (var key in Tracked.Keys)
            {
                if (!ReadBody(key,body,out var frame) || !GripHit(hit,frame,out var p)) continue;
                var kind=Part(hit,frame,p);
                if (kind!=GripPart.None && Inspect(frame,new(key,kind,p.LocalPoint,p.LocalNormal),out grip)) return true;
            }
        }
        return false;
    }
}
