using System;
using System.Collections.Generic;
using HillCrew.Hooks;
using HillCrew.V1;

namespace HillCrew.Host;

// A candidate retains the exact truck generation, seat, socket and world point.
// Ranking is local. The seat or hook module validates the offer again on press.
public static class InteractionTarget
{
    public static bool Same(Intent a, Intent b) =>
        a.Kind==b.Kind && a.Truck==b.Truck && a.Seat==b.Seat && a.Ref==b.Ref && a.Cable==b.Cable &&
        a.Target.Kind==b.Target.Kind && a.Target.Socket==b.Target.Socket && a.Target.ObjectId==b.Target.ObjectId &&
        (a.Target.Kind==TargetKind.Vehicle || Distance(a.Target.World,b.Target.World)<=HookPoints.MatchTolerance) &&
        (a.Kind!=ActionKind.Clip || HookModule.SamePoint(a.Target,b.Target));

    private static float Length(float x,float y,float z) => MathF.Sqrt(x*x+y*y+z*z);
    public static float Distance(Vec a,Vec b) => Length(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static float Dot(Vec at,Vec direction,Vec point)
    {
        float x=point.X-at.X,y=point.Y-at.Y,z=point.Z-at.Z;
        float d=Length(x,y,z);
        if(d<.001f) return 1;
        return (x*direction.X+y*direction.Y+z*direction.Z)/d;
    }

    public static Intent? Pick(IReadOnlyList<Intent> choices, Vec eye, Vec forward, Vec origin,
        bool hasLook, Func<Intent,bool> clear = null)
    {
        Intent? best=null;
        float top=float.NegativeInfinity;
        foreach(var choice in choices)
        {
            var to=choice.Target.World;
            float metres=Distance(origin,to);
            float aim=hasLook ? Dot(eye,forward,to) : 0;
            if(!float.IsFinite(metres) || !float.IsFinite(aim) || hasLook && aim<-.08f) continue;
            float rank=aim-.05f*metres;
            if(rank<=top || clear!=null && !clear(choice)) continue;
            top=rank;
            best=choice;
        }
        return best;
    }

    public static bool Look(out Vec eye, out Vec direction)
    {
        eye=direction=default;
        var tr=Live.Get(Live.Get(Live.TypeOf("UnityEngine.Camera"), "main"), "transform");
        return Live.TryPosition(Live.Get(tr,"position"),out eye) &&
            Live.TryPosition(Live.Get(tr,"forward"),out direction) &&
            Length(direction.X,direction.Y,direction.Z)>.8f;
    }

    // Check from the character's eyes as well as prioritizing the rendered aim.
    // A third-person camera around a fence cannot operate a hidden socket.
    public static bool Clear(Vec from, Intent intent, object truck)
    {
        if (intent.Kind==ActionKind.Clip) return true; // stock line and hand checked by HookModule
        return Visible(from,intent.Target.World,truck,false);
    }

    // Do not show far-side sockets through the truck. Accept the first hit at
    // the end itself (a body shell, the tree surface or an exposed shackle).
    internal static bool MarkerClear(Vec from, Vec end, object truck, bool terrainTree=false) =>
        Visible(from,end,truck,true,terrainTree);

    internal static bool DoorClear(Vec from,Vec end,object truck) =>
        Visible(from,end,truck,true,false,door:true);

    private static bool Visible(Vec from, Vec end, object truck, bool marker, bool terrainTree=false,bool door=false)
    {
        var physics=Live.TypeOf("UnityEngine.Physics");
        if (physics==null) return true; // pure managed fixtures
        var query=Live.TypeOf("UnityEngine.QueryTriggerInteraction");
        object[] args={Live.Vector(from),Live.Vector(end),null,~(1<<2),
            query==null ? null : Enum.Parse(query,"Ignore")};
        if(query==null || !Live.Invoke(physics,"Linecast",out var result,args))
        {
            args=new object[]{Live.Vector(from),Live.Vector(end),null};
            if(!Live.Invoke(physics,"Linecast",out result,args)) return false;
        }
        if(result is false) return true;
        if(result is not true) return false;
        if (marker)
        {
            if (!Live.TryPosition(Live.Get(args[2],"point"),out var contact)) return false;
            float gap=Distance(contact,end);
            // A tree contact must match its own trunk. The tolerance for
            // exposed hardware does not make an intervening surface a tree.
            if (terrainTree) return NativeHookPort.TreeSurface(end,args[2]);
            if (!door && gap<=.22f) return true;
            if (gap>.67f) return false;
        }
        var hit=Live.Get(args[2],"transform") ?? Live.Get(Live.Get(args[2],"collider"),"transform");
        var root=Live.Get(truck,"transform");
        if (!Live.Alive(hit) || !Live.Alive(root)) return false;
        return Live.Same(hit,root) || Live.Call(hit,"IsChildOf",root) is true;
    }
}
