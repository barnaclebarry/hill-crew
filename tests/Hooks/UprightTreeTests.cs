#nullable enable
using System;
using System.Collections;
using System.Linq;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.V1;
using HillCrew.Winch;
using Il2Cpp;
using UnityEngine;

internal static partial class Program
{
    // Seated starter trucks, Emerald Lake 27598189. Positive stock points
    // include a 6.17 m tree with 14.1 cm between the first contact and its
    // hook. Other observed contact distances span 14–29 cm. Obstacles,
    // height changes and stale membership here are synthetic.
    private static void UprightTrees()
    {
        var forest = TerrainTreeManager.Instance = new();
        var rig = new VehicleWinchSystem { ExpectedSlot = 0, MaxWinchRange = 10, CarWinchPoints = new Transform?[] { new() } };
        var end = new Vector3(6.17f,0,0);
        var tree = new AnchorPoint { Collider = null, Position = end };
        var target = new Target(1, TargetKind.Tree, Live.Position(end));
        var port = new NativeWinchPort(_ => rig);
        var type = Live.TypeOf("HillCrew.Hooks.NativeHookPort");
        var floor = new Terrain { Height = 1.2f };
        var terrain = new TerrainCollider { transform = new Transform { position = new(0,-2,0) }, Ground = floor };
        var wall = new Collider();
        var hand = new Hand(1, new Vec(5.32f,.2f,0));
        RaycastHit Trunk(float gap) => new(terrain, new Vector3(end.x-gap,0,0), new Vector3(-1,0,0));
        var front = Trunk(.14135f);
        Collider? behind = null;
        bool blockHand = false;
        Physics.Contact = (a,_) => a == end ? new RaycastHit(behind) :
            blockHand && a.y > 0 ? new RaycastHit(wall) : front;
        HookAnchor? Sample()
        {
            var points = (IEnumerable)Live.Call(type, "Candidates", rig, default(Vector3));
            var point = points.Cast<object>().SingleOrDefault();
            if (point == null) return null;
            return Live.Call(type,"Inspect",rig,point,default(Vector3),hand,null,null) as HookAnchor?;
        }
        bool CanUse() => Sample() is { Clear:true, InNativeRange:true, Kind:TargetKind.Tree };
        try
        {
            forest.Upright.Add(tree);
            Check(Sample() == null && !port.TryClip(T1,target), "standing does not imply winchable");
            forest.Trees.Add(tree);
            // Contact relative to anchor, outward X/Z normal, terrain height
            // relative to anchor and unobstructed reverse segment. Same first
            // two trucks. The second contact had a layer 0 blocker inside.
            foreach (var (x,y,z,nx,nz,height,clear) in new[]
            {
                (-.11500f,-.00279f,-.08215f,-.81368f,-.58132f,-.75226f,true),
                ( .21800f,-.01258f,-.18289f, .76613f,-.64269f,-.80155f,false),
                ( .16060f,-.00963f, .01528f, .99550f, .09475f,-.77646f,true),
                ( .19780f,-.00694f, .07566f, .93399f, .35731f,-.76832f,true),
                (-.08260f,-.00012f,-.11465f,-.58473f,-.81123f,-.75229f,true),
                ( .00460f, .01104f,-.14126f, .03282f,-.99946f,-.74804f,true),
                (-.13500f,-.00531f,-.21705f,-.52819f,-.84912f,-.77283f,true),
                (-.15590f,-.00054f,-.15987f,-.69810f,-.71600f,-.67407f,true),
                (-.18280f,-.00045f,-.06274f,-.94580f,-.32474f,-.89771f,true),
                ( .16110f, .00094f, .00754f, .99891f, .04673f,-.77710f,true)
            })
            {
                front = new RaycastHit(terrain,new Vector3(end.x+x,y,z),new Vector3(nx,0,nz));
                floor.Height = 2+height;
                behind = clear ? null : wall;
                Check(CanUse() == clear, "stock trunk surface and interior occlusion replay");
            }
            front = Trunk(.14135f);
            floor.Height = 1.2f;
            Check(Live.Call(type,"TreeSurface",target.World,new RaycastHit(null)) is false,
                "lost hit collider cannot certify a trunk");
            forest.Upright.Clear();
            Check(!CanUse() && !port.TryClip(T1,target), "unidentified fixed point cannot use the trunk exception");
            forest.Upright.Add(tree);
            forest.Stumps.Add(tree);
            Check(!CanUse(), "stumps never waive line of sight");
            forest.Stumps.Clear();
            rig.InRange = false;
            Check(!CanUse() && !port.TryClip(T1,target), "native range remains mandatory");
            rig.InRange = true;
            blockHand = true;
            Check(!CanUse(), "separate hand-to-point cast still catches a wall");
            blockHand = false;
            var valid = front;
            foreach (var invalid in new[] {
                valid with { collider = wall },
                Trunk(.65f), valid with { normal = new(0,1,0) }, valid with { normal = new(-.996f,.089f,0) }, valid with { normal = new(0,0,1) },
                valid with { point = new(float.NaN,0,0) }, valid with { normal = default }
            })
            {
                front = invalid;
                Check(!CanUse() && !port.TryClip(T1,target), "a nearby blocker is not a verified trunk");
            }
            front = valid;
            floor.Height = 2;
            Check(!CanUse() && !port.TryClip(T1,target), "ridge of the same terrain collider blocks the rope");
            floor.Height = 1.2f;
            terrain.Ground = null;
            Check(!CanUse(), "no positive terrain height check");
            terrain.Ground = floor;
            behind = terrain;
            Check(!CanUse(), "another trunk sharing the terrain occludes this one");
            behind = wall;
            Check(!CanUse() && !port.TryClip(T1,target), "hidden wall in the short terminal segment");
            behind = null;
            Check(CanUse() && port.TryClip(T1,target) && rig.Committed == 1 && rig.IssuedAnchor == tree,
                "selection submits the exact native anchor, not the contact point");
        }
        finally
        {
            Physics.Contact = null;
            TerrainTreeManager.Instance = null;
        }
    }
}

namespace UnityEngine
{
    public sealed class Terrain : Object
    {
        public float Height;
        public float SampleHeight(Vector3 at) => Height;
    }

    public sealed class TerrainCollider : Collider
    {
        public Terrain? Ground;
        public override object? GetComponent(Type type) => type == typeof(Terrain) ? Ground : base.GetComponent(type);
    }
}
