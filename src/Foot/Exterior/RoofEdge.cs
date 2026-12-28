using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

// A roof needs two distinct contacts at each palm, a side face and an
// upward return behind it. An unbroken wall or a flat panel alone is not
// a handhold. All distances used for the lip are in the truck's frame.
public sealed partial class UnityFootPort
{
    private static Vec ScaleGrip(Vec v,float scale) => new(v.X*scale,v.Y*scale,v.Z*scale);

    private bool RoofLip(FrameOfBody frame,RideContact edge,bool searching,out float height)
    {
        height=0;
        var p=edge.LocalPoint;
        var n=edge.LocalNormal;
        if (p.Y<1.35f || MathF.Abs(n.Y)>.40f || frame.Direction(new(0,1,0)).Y<.72f) return false;
        float flat=MathF.Sqrt(n.X*n.X+n.Z*n.Z);
        if (!(flat>.8f)) return false;
        Vec outward=new(n.X/flat,0,n.Z/flat);
        Vec down=frame.Direction(new(0,-1,0));
        for (int i=-1;i<=1;i++)
        {
            var palm=new Vec(p.X+i*.17f*outward.Z,p.Y,p.Z-i*.17f*outward.X);
            var above=DeckPoint.Add(palm,ScaleGrip(outward,-.065f));
            above=above with {Y=above.Y+(searching ? .32f : .16f)};
            if (!Ray(frame.World(above),down,searching ? .38f : .22f,floorMask,ignore,out var hit) ||
                !GripHit(hit,frame,out var top) || top.LocalNormal.Y<.80f ||
                !searching && top.LocalPoint.Y-palm.Y is < -.015f or >.070f) return false;
            // An exterior drop beside the cap distinguishes the lip from a
            // seam across a larger roof or a face blocked by another body.
            var outside=DeckPoint.Add(palm,ScaleGrip(outward,.13f));
            outside=outside with {Y=top.LocalPoint.Y+.08f};
            if (Ray(frame.World(outside),down,.32f,floorMask,ignore,out _)) return false;
            height+=top.LocalPoint.Y/3;
        }
        height-=.027f;
        return searching || MathF.Abs(height-p.Y)<=.018f;
    }

    private bool LipGrip(FrameOfBody frame,RideContact seed,out GripPoint grip)
    {
        grip=default;
        if (!RoofLip(frame,seed,true,out var height)) return false;
        var p=seed.LocalPoint with {Y=height};
        var n=seed.LocalNormal with {Y=0};
        n=ScaleGrip(n,1/MathF.Sqrt(n.X*n.X+n.Z*n.Z));
        var from=frame.World(DeckPoint.Add(p,ScaleGrip(n,.19f)));
        return Ray(from,frame.Direction(ScaleGrip(n,-1)),.30f,floorMask,ignore,out var hit) &&
            GripHit(hit,frame,out var edge) && Part(hit,frame,edge)==GripPart.None &&
            Inspect(frame,new(frame.Truck,GripPart.RoofEdge,edge.LocalPoint,edge.LocalNormal),out grip);
    }

    internal bool FindOverhead(Pose actor,float yaw,out GripPoint grip)
    {
        grip=default;
        if (Tracked==null || !float.IsFinite(yaw) || !FootMath.Valid(actor.Position) || !Masks()) return false;
        var dir=FootMath.Offset(default,yaw,0,0,1);
        // Prefer a named handle on the struck body. A high face without a
        // named accessory qualifies only with a verified return at the top.
        ReadOnlySpan<float> samples=stackalloc float[]{1.96f,1.88f,2.04f,1.82f};
        GripPoint lip=default;
        foreach (float y in samples)
        {
            var from=actor.Position with {Y=actor.Position.Y+y};
            // An uphill panel can put the rider farther out from the lip.
            // TryReach still requires the feet at the measured launch point.
            if (!Ray(from,dir,.76f,floorMask,ignore,out var hit)) continue;
            var body=Live.Get(hit,"rigidbody");
            if (!Live.Alive(body)) return false;
            foreach (var key in Tracked.Keys)
            {
                if (!ReadBody(key,body,out var frame) || !GripHit(hit,frame,out var at)) continue;
                var kind=Part(hit,frame,at);
                if (kind!=GripPart.None && y>=1.87f && FootMath.DistanceSquared(from,frame.World(at.LocalPoint))<=.43f*.43f &&
                    Inspect(frame,new(key,kind,at.LocalPoint,at.LocalNormal),out grip)) return true;
                if (kind==GripPart.None && lip.Contact==default) LipGrip(frame,at,out lip);
                break;
            }
        }
        grip=lip;
        return grip.Contact.Part==GripPart.RoofEdge && grip.Valid;
    }
}
