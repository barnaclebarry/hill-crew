// Minimal reflection fixtures shared by the foot and loader-callback suites.
// This is simulated geometry. It tests calls and cleanup, not real Unity or IL2CPP.
using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace UnityEngine.Rendering
{
    public enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly }
}

namespace UnityEngine
{
    public enum PrimitiveType { Cube, Sphere }
    public enum QueryTriggerInteraction { Ignore, Collide }
    public readonly record struct Vector3(float x,float y,float z);
    public readonly record struct Vector2(float x,float y);
    public readonly record struct Quaternion(float x,float y,float z,float w);
    public readonly record struct Color(float r,float g,float b,float a);
    public readonly record struct RaycastHit(Vector3 point, Vector3 normal,object rigidbody,object collider=null)
    {
        public float distance { get; init; } = 0;
    }
    public static class LayerMask
    {
        public static int NameToLayer(string name) => name=="Water" ? 4 : -1;
    }
    public static partial class Physics
    {
        public static Vector3 gravity=new(0,-9.81f,0);
        public static Func<Vector3,float,Vector3,float,RaycastHit?> Sweep;
        public static bool SphereCast(Vector3 from,float radius,Vector3 axis,out RaycastHit hit,
            float distance,int mask,QueryTriggerInteraction triggers)
        {
            // The shared view fixture also uses sphere casts with a camera mask.
            if (Sweep!=null && (triggers!=QueryTriggerInteraction.Ignore || (mask & 21)!=1))
                throw new ArgumentException();
            var sample=Sweep?.Invoke(from,radius,axis,distance);
            hit=sample.GetValueOrDefault();
            return sample.HasValue;
        }
        public static float Depth;
        public static Func<float> GroundHeight = () => 0;
        public static float? WallZ;
        public static float? Ceiling;
        public static bool Obstacle,Submerged,MovingFloor;
        public static object Support;
        public static Func<Vector3,Vector3,float,RaycastHit?> Exterior;
        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hit,
            float distance, int mask, QueryTriggerInteraction triggers)
        {
            if (Exterior!=null && triggers==QueryTriggerInteraction.Ignore && (mask&20)==0)
            {
                var patch=Exterior(origin,direction,distance);
                hit=patch.GetValueOrDefault();
                return patch.HasValue;
            }
            bool river=mask==16 && triggers==QueryTriggerInteraction.Collide;
            var point=new Vector3(origin.x,river ? Depth : GroundHeight(),origin.z);
            hit=new RaycastHit(point,new Vector3(0,1,0),MovingFloor ? new object() : river ? null : Support);
            if (!river && Bank!=null) { hit=Bank(origin); point=hit.point; }
            return (river ? Depth>0 : triggers==QueryTriggerInteraction.Ignore && (mask&20)==0) &&
                direction.y==-1 && origin.y-point.y>=0 && origin.y-point.y<distance;
        }
        public static bool CheckCapsule(Vector3 from,Vector3 to,float radius,int mask,QueryTriggerInteraction triggers)
            => mask==16 ? Submerged : Obstacle || from.y<radius || to.y<from.y || to.y+radius>Ceiling ||
                OverlapBank?.Invoke(from,radius)==true ||
                (WallZ is float z && (mask&1)!=0 && triggers==QueryTriggerInteraction.Ignore &&
                    from.z+radius>=z && from.z-radius<=z+.4f);
        public static Func<Vector3,RaycastHit> Bank;
        public static Func<Vector3,float,bool> OverlapBank;
    }
    public class Object
    {
        public bool Dead, Kept;
        public static void DontDestroyOnLoad(Object item) => item.Kept = true;
        public static implicit operator bool(Object obj) => obj!=null && !obj.Dead;
        public static void Destroy(Object obj)
        {
            if (obj is GameObject go)
                foreach (var child in go.transform.Children) Destroy(child);
            obj.Dead=true;
        }
    }
    public class Component : Object { public GameObject owner; }
    public class Collider : Component { public bool enabled=true; }
    public class Renderer : Component
    {
        public bool enabled=true;
        public Material material=new();
        public Material sharedMaterial;
    }
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Point, Bilinear }
    public enum SkinQuality { Bone1, Bone2 }
    public class Texture2D : Object
    {
        public FilterMode filterMode=FilterMode.Bilinear;
        public readonly Color[,] Palette;
        public bool Applied, Released;
        public Texture2D(int width,int height,TextureFormat format,bool mipmap)
        {
            if(format!=TextureFormat.RGBA32 || mipmap) throw new ArgumentException();
            Palette=new Color[width,height];
        }
        public void SetPixel(int x,int y,Color c) => Palette[x,y]=c;
        public void Apply(bool mips,bool release)
        {
            if (Released) throw new InvalidOperationException("Texture no longer readable");
            Applied=!mips;
            Released=release;
        }
    }
    public struct BoneWeight
    {
        public int boneIndex0 { get; set; }
        public int boneIndex1 { get; set; }
        public float weight0 { get; set; }
        public float weight1 { get; set; }
    }
    public struct Matrix4x4
    {
        public float m00,m11,m22,m33,m03,m13,m23;
    }
    public class Mesh : Object
    {
        public Vector3[] vertices { get; set; }
        public Vector3[] normals { get; set; }
        public Vector2[] uv { get; set; }
        public int[] triangles { get; set; }
        public Matrix4x4[] bindposes { get; set; }
        public BoneWeight[] boneWeights { get; set; }
        public void RecalculateBounds()
        {
            if(vertices.Length!=normals.Length || vertices.Length!=uv.Length ||
                vertices.Length!=boneWeights.Length || triangles.Length%3!=0 || bindposes.Length<1)
                throw new ArgumentException("Mesh stream mismatch.");
        }
    }
    public class SkinnedMeshRenderer : Renderer
    {
        public Rendering.ShadowCastingMode shadowCastingMode = Rendering.ShadowCastingMode.On;
        public Transform rootBone;
        public Transform[] bones { get; set; }
        public bool updateWhenOffscreen;
        public Mesh sharedMesh;
        public SkinQuality quality;
    }
    public partial class Material : Object
    {
        public Color color;
        public Texture2D mainTexture;
#if !CREW_LOADER_TEST
        public Material() {}
        public Material(Shader shader) {}
#endif
    }
#if !CREW_LOADER_TEST
    public class Shader : Object
    {
        public static Shader Find(string name) => new();
    }
#endif
    public class Transform
    {
        public GameObject owner;
        public Vector3 position,localScale,eulerAngles;
        public Quaternion rotation;
        public readonly List<GameObject> Children=new();
        public void SetParent(Transform parent,bool world) => parent.Children.Add(owner);
        public void SetPositionAndRotation(Vector3 point,Quaternion turn) { position=point; rotation=turn; }
    }
    public class CharacterController : Component
    {
        public float height,radius,skinWidth,stepOffset,slopeLimit,minMoveDistance;
        public Vector3 center;
        public void Move(Vector3 delta)
        {
            var p=owner.transform.position;
            owner.transform.position=new Vector3(p.x+delta.x,p.y+delta.y,p.z+delta.z);
        }
    }
    public class GameObject : Object
    {
        public static readonly List<GameObject> All=new();
        public static bool FailRender;
        public int layer;
        public readonly string Name;
        public sealed record Tyre(Vector3 At, float tireRadius);
        public sealed record WheelProbe(Tyre wheelCol);
        public WheelProbe[] wheelState;
        public Vector3 GetWheelLocalPosition(Tyre wheel) => wheel.At;
        public bool active=true;
        public Transform transform=new();
        public List<Component> Components=new();
        public GameObject(string name)
        {
            Name=name;
            transform.owner=this;
            All.Add(this);
        }
        public static GameObject CreatePrimitive(PrimitiveType kind)
        {
            var item=new GameObject(kind.ToString());
            item.AddComponent(typeof(Collider));
            if(!FailRender) item.AddComponent(typeof(Renderer));
            return item;
        }
        public Component AddComponent(Type type)
        {
            if(FailRender && typeof(Renderer).IsAssignableFrom(type)) return null;
            var c=(Component)Activator.CreateInstance(type);
            c.owner=this;
            Components.Add(c);
            return c;
        }
        public Component GetComponent(Type type) => Components.FirstOrDefault(c=>type.IsInstanceOfType(c));
        public void SetActive(bool value) => active=value;
    }
    public class Camera
    {
        public static Camera main=new();
        public Vector3 Marker=new(480,270,1);
        public Vector3 WorldToScreenPoint(Vector3 point) => Marker;
        public Transform transform=new();
    }
}

namespace UnityEngine.InputSystem
{
    public class Button { public bool isPressed; public bool wasPressedThisFrame { get; set; } }
    public class Stick
    {
        public Vector2 Value;
        public Vector2 ReadValue() => Value;
    }
    public partial class Keyboard
    {
        public static Keyboard current=new();
        public Button aKey=new(),dKey=new(),sKey=new(),wKey=new(),leftShiftKey=new(),rightShiftKey=new(),spaceKey=new();
    }
    public class Gamepad
    {
        public static Gamepad current=new();
        public Button leftStickButton=new();
        public Stick leftStick=new();
    }
}

#if !CREW_LOADER_TEST
namespace HillCrew.Foot.Tests
{
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.Rendering;

    public static partial class Program
    {
        private sealed class DeckBody : UnityEngine.Object
        {
            public Vector3 position = new(2,-1,4);
            public Quaternion rotation = new(0,.70710678f,0,.70710678f);
            public Vector3 angularVelocity = new(0,1,0);
            public Vector3 GetPointVelocity(Vector3 at) => new(2,0,position.x-at.x);
        }

        private static void ProjectionTests()
        {
            var bus=new Bus();
            var body=new DeckBody();
            var truck=new {cachedRigidbody=body};
            bus.Lookup=id=>id==T1 ? truck : null;
            using var port=new UnityFootPort(bus);
            using var walker=new WalkerModule(port);
            walker.Bind(bus);
            var at=new Vec(3,0,4);
            Physics.Support=body;
            try
            {
                Test(!port.TryDeck(at,out _),"untracked debris cannot support a walking actor");
                bus.Emit(View with {Position=new Vec(2,-1,4)});
                Test(port.TryDeck(at,out var hit) && hit.Contact.Truck==T1 &&
                    Near(hit.Contact.LocalPoint.Z,1) && Near(hit.Contact.LocalPoint.Y,1) &&
                    Near(hit.Contact.LocalPoint.X,0),"deck point in rotated rigidbody metres");
                Test(!port.TryFloor(at,out _) && port.WalkFloor(at,1.94f,out _),
                    "walkable bed never becomes a vehicle exit");
                var c=hit.Contact;
                Test(walker.ResolveSupport(c,out var p,out var n,out var v) &&
                    FootMath.DistanceSquared(p,at)<.0001f && n.Y>.999f && Near(v.Z,-1),
                    "world reconstruction uses the native angular point velocity");
                Test(!walker.ResolveSupport(c with {LocalPoint=new Vec(0,1.09f,1)},out _,out _,out _) &&
                    !walker.ResolveSupport(c with {LocalPoint=new Vec(0,1,6)},out _,out _,out _) &&
                    !walker.ResolveSupport(c with {LocalNormal=default},out _,out _,out _),
                    "forged height, excessive offset and empty normal rejected");
                Physics.Support=new object();
                Test(!walker.ResolveSupport(c,out _,out _,out _),"surface must match the tagged truck");
                Physics.Support=body;
                body.rotation=new Quaternion(1,0,0,0);
                Test(!walker.ResolveSupport(c,out _,out _,out _),"rolled truck cannot carry the walker");
                body.rotation=new Quaternion(0,.70710678f,0,.70710678f);
                bus.Emit(View with {Truck=T1 with {Generation=2}});
                Test(!walker.ResolveSupport(c,out _,out _,out _) && !port.TryDeck(at,out _),
                    "replacement generation cannot retain the old contact");
                bus.Emit(View);
                bus.Emit(new TruckLost(T1));
                Test(!walker.ResolveSupport(c,out _,out _,out _),"lost truck invalidates support before the next body lookup");
            }
            finally { Physics.Support=null; }
        }

        private static void AdapterTests()
        {
            ProjectionTests();
            CharacterChecks();
            var bus=new Bus();
            bus.SetPlayer(0,true);
            var vehicle=new GameObject("fixture");
            vehicle.transform.position=new Vector3(0,.55f,0);
            vehicle.transform.eulerAngles=new Vector3(0,90,0);
            bus.Lookup=truck=>truck==T1 ? vehicle : null;
            using var port=new UnityFootPort(bus);
            Test(port.TryLayout(View,out var layout) && layout.Yaw==90,"read vehicle heading");
            Test(!port.TryLayout(View with {Truck=T2},out _),"unresolved truck");
            vehicle.wheelState=new GameObject.WheelProbe[]{new(new(new(1.45f,0,2.6f),.46f)),
                new(new(new(-1.38f,0,-2.8f),.55f))};
            vehicle.transform.eulerAngles=new Vector3(7,110,139);
            Test(port.TryLayout(View,out var measured) && measured.Pitch==7 && measured.Roll==139 &&
                measured.Yaw==110 && measured.DoorDistance>2 && measured.RearDistance>3.8f &&
                measured.FrontDistance>3.5f,"actual tire extents in truck-local space and complete rotation");
            vehicle.wheelState=null;
            vehicle.transform.eulerAngles=new Vector3(0,90,0);
            ExitCheck Check() => ExitSolver.Find(View,1,layout,port,out _);
            Test(Check().Safe && Check().Ground.Z<-1,"reflection ground");
            Physics.Obstacle=true;
            Test(!Check().Safe,"reflection capsule blocked");
            Physics.Obstacle=false;
            Physics.MovingFloor=true;
            Test(!Check().Safe,"no standing on vehicles or moving debris");
            Physics.MovingFloor=false;
            Physics.Depth=.2f;
            Test(Check().Safe,"shallow water");
            Physics.Depth=.8f;
            Test(!Check().Safe,"deep water");
            Physics.Depth=0;
            Physics.Submerged=true;
            Test(!Check().Safe,"beneath volume");
            Physics.Submerged=false;
            Camera.main.transform.eulerAngles=new Vector3(0,90,0);
            Keyboard.current.wKey.isPressed=true;
            Keyboard.current.leftShiftKey.isPressed=true;
            Test(port.ReadAxes()==new WalkAxes(0,1,90,true),"WASD, Shift and camera yaw");
            Keyboard.current.spaceKey.isPressed=true;
            Test(port.ReadAxes().Jump,"held Space");
            Keyboard.current=new Keyboard();
            Gamepad.current.leftStick.Value=new Vector2(.7f,.5f);
            Test(port.ReadAxes()==new WalkAxes(.7f,.5f,90,false),"left stick");
            Gamepad.current=new Gamepad();

            foreach (var hz in new[]{30,60,120})
            {
                var motor=new FootMotor();
                var ledge=new Vec(0,3,0);
                port.SetBody(true,ledge);
                motor.Start(2,ledge,0);
                bool falling=false;
                for(int i=0;i<hz;i++)
                {
                    motor.Step(1f/hz,new WalkAxes(1,0,0),false,port,port);
                    falling |= motor.Traversal.Phase==TraversalPhase.Falling && motor.Pose.Position.X>.2f;
                }
                Test(falling && motor.Grounded && Near(motor.Pose.Position.Y,0) && motor.Pose.Position.X>1.5f,
                    "steer a three metre measured fall back to firm ground");
                var high=ledge with {Y=6};
                port.SetBody(true,high);
                motor.Start(2,high,0);
                for(int i=0;i<hz;i++) motor.Step(1f/hz,default,false,port,port);
                Test(motor.Traversal.Phase==TraversalPhase.Waiting && motor.Pose.Position==high,
                    "an unknown depth is not an unbounded drop");
            }

            // Observed in Unity: layer 2 ignores Default. Native Move can advance
            // the full 0.8 m despite a 27 mm gap at a 0.3 m capsule radius.
            port.SetBody(true,new Vec(0,0,2.223f));
            Physics.WallZ=2.55f;
            var before=port.MoveBody(new Vec(0,0,.8f));
            Test(before.Z==2.223f && before.Z+ExitSolver.Radius<=2.55f,"default wall blocks ignored layer pair");
            Test(port.MoveBody(new Vec(0,0,.05f))==before,"short forward contact remains blocked");
            var reverse=port.MoveBody(new Vec(0,.03f,-.07f));
            Test(MathF.Abs(reverse.Z-2.153f)<.001f && reverse.Y==.03f,"unobstructed uphill step away from wall");
            port.SetBody(true,default);
            Physics.WallZ=1;
            Test(port.CanStand(new Vec(0,0,2),ExitSolver.Radius,ExitSolver.Height),"clear destination beyond wall");
            var blocked=port.MoveBody(new Vec(1,0,2));
            Test(blocked.Z>.6f && blocked.Z+ExitSolver.Radius<1 && MathF.Abs(blocked.X*2-blocked.Z)<.001f,
                "diagonal move stops before intermediate obstruction");
            Physics.WallZ=null;
            var free=port.MoveBody(new Vec(0,0,.8f));
            Test(MathF.Abs(free.Z-blocked.Z-.8f)<.001f,"same long move allowed when clear");
            Physics.Ceiling=ExitSolver.Height+.24f;
            var clipped=port.MoveBody(new Vec(0,1,0));
            Test(clipped.Y>.16f && clipped.Y<.24f,"vertical sweep respects ceiling even when layer pair is ignored");
            Physics.Ceiling=null;
            port.SetBody(false,default);

            var state=Riding with {Player=0};
            using var module=new WalkerModule();
            module.Bind(bus);
            bus.Emit(View);
            bus.Emit(state);
            bus.Emit(new SeatPose(T1,1,View.Position,default));
            bus.Tick();
            Test(module.TryGetHuman(0,out var seated) && seated.Seated,"zero player seated");
            bus.Emit(new V1.Input(ActionKind.Exit,true));
            Test(bus.Last<ExitCheck>().Safe,"host check");
            bus.Emit(state with {Mode=Mode.Walking,Seat=-1,Position=bus.Last<ExitCheck>().Ground});
            Keyboard.current.dKey.isPressed=true;
            bus.Tick(50);
            var body=GameObject.All.Single(o=>!o.Dead && o.Name=="HillCrew.LocalWalker");
            var control=(CharacterController)body.GetComponent(typeof(CharacterController));
            Test(control.height==ExitSolver.Height && control.slopeLimit==42 && body.active &&
                control.radius==ExitSolver.Radius && body.layer==2,"capsule live and configured");
            Test(bus.Last<LocalPose>().Value.Position.Z<Check().Ground.Z,"controller motion");
            Keyboard.current.dKey.isPressed=false;
            var fixedFeet=body.transform.position;
            bus.Emit(new CrouchToggle());
            bus.Tick(50);
            Test(control.height==1.27f && control.center==new Vector3(0,.635f,0) &&
                control.radius==.30f && body.transform.position==fixedFeet && bus.Last<LocalPose>().Value.Crouched,
                "live projection shrinks height and centre together, preserving boots and shoulder width");
            Physics.Ceiling=1.50f;
            bus.Emit(new CrouchToggle());
            Keyboard.current.dKey.isPressed=true;
            bus.Tick(50);
            Test(control.height==1.27f && body.transform.position!=fixedFeet &&
                bus.Last<LocalPose>().Value.Crouched,"same projected controller walks under cover after a blocked stand");
            Physics.Ceiling=null;
            Keyboard.current.dKey.isPressed=false;
            fixedFeet=body.transform.position;
            bus.Emit(new CrouchToggle());
            for(int i=0;i<6;i++) bus.Tick(50);
            Test(ReferenceEquals(control,body.GetComponent(typeof(CharacterController))) && control.height==1.82f &&
                control.center==new Vector3(0,.91f,0) && body.transform.position==fixedFeet &&
                !bus.Last<LocalPose>().Value.Crouched,"restore full standing volume in place");
            Keyboard.current.dKey.isPressed=true;
            var root=GameObject.All.Single(o=>!o.Dead && o.Name=="HillCrew.Human.0");
            var children=root.transform.Children;
            SkinnedMeshRenderer Skin(GameObject go)=>(SkinnedMeshRenderer)go.GetComponent(typeof(Renderer));
            var skins=children.Select(Skin).ToArray();
            var meshes=skins.Select(r=>r.sharedMesh).ToArray();
            var material=skins[0].sharedMaterial;
            var atlas=material.mainTexture;
            var bones=skins[0].bones;
            Test(root.active && children.Count==4 && children.All(item=>item.layer==0) &&
                GameObject.All.All(item=>item.GetComponent(typeof(Collider))==null),
                "four skinned sections on world layer with no decorative physics bodies");
            Test(skins.All(r=>r.rootBone==bones[0] && r.bones.SequenceEqual(bones) &&
                r.updateWhenOffscreen && r.quality==SkinQuality.Bone2 && r.sharedMaterial==material) &&
                atlas.Applied && atlas.filterMode==FilterMode.Point,"one two-weight rig and atlas per player");
            Test(meshes.Distinct().Count()==4 && meshes.All(m=>m.bindposes.Length==Skeleton.Count &&
                m.bindposes[0].m13==-.925f && m.bindposes[0].m33==1 && m.uv.All(p=>
                    atlas.Palette[(int)(16*p.x),(int)(16*p.y)].a==1)),
                "shared bind space and valid palette samples");
            var glove=bones[^1].position;
            Test(bus.Last<Hand>().World==new Vec(glove.x,glove.y,glove.z),"rendered glove matches bus");
            int allocated=GameObject.All.Count;
            bus.Tick();
            Test(GameObject.All.Count==allocated,"render reuse");
            bool Visible(GameObject obj) => ((Renderer)obj.GetComponent(typeof(Renderer))).enabled;
            module.SetView(0,true,false);
            Test(children.All(Visible) && skins[1].shadowCastingMode==ShadowCastingMode.ShadowsOnly &&
                skins.Where((skin,i)=>i!=1).All(skin=>skin.shadowCastingMode==ShadowCastingMode.On),
                "in first person the head casts shadows while the torso, legs and arms remain visible");
            bus.Tick(50);
            Test(bus.Last<LocalPose>().Value.Yaw==0 && bus.Last<LocalPose>().Value.Position.X>Check().Ground.X,
                "first-person strafe follows explicit look heading");
            var start=bus.Last<LocalPose>().Value.Position;
            Time.deltaTime=0f;
            bus.Tick(100);
            Test(bus.Last<LocalPose>().Value.Position==start,"paused simulation freezes the capsule");
            Time.deltaTime=.025f;
            bus.Tick(100);
            Test(Near(bus.Last<LocalPose>().Value.Position.X-start.X,.025f*2.15f),"scaled simulation clock");
            Time.deltaTime=null;
            module.SetView(90,false,false);
            Test(children.All(Visible) && skins.All(s=>s.shadowCastingMode==ShadowCastingMode.On),
                "restore all renderers and shadows on toggle");
            module.SetView(0,true,false);
            bus.Emit(state with {Player=3,Mode=Mode.Walking,Seat=-1,Position=default});
            bus.Tick();
            var peer=GameObject.All.Single(o=>!o.Dead && o.Name=="HillCrew.Human.3");
            Test(peer.transform.Children.All(c=>Visible(c) && Skin(c).shadowCastingMode==ShadowCastingMode.On),
                "local eye view leaves remote head and torso visible");
            bus.Emit(state);
            Test(!body.active && body.Dead && root.Dead && material.Dead && atlas.Dead &&
                bones.All(b=>b.owner.Dead),"boarding clears skeleton, material and palette");
            var peerCoat=Skin(peer.transform.Children[0]).sharedMaterial;
            Test(peer.transform.Children.Select(c=>Skin(c).sharedMesh).SequenceEqual(meshes) &&
                !peerCoat.Dead && peerCoat.mainTexture.Palette[0,0]!=atlas.Palette[0,0],
                "same mesh set, distinct jacket and independent lifetime");
            bus.Tick();
            Test(GameObject.All.Single(o=>!o.Dead && o.Name=="HillCrew.Human.0").transform.Children.All(c=>!Visible(c)),
                "boarding hides all four sections and their shadows");
            module.Dispose();
            Test(GameObject.All.All(o=>o==vehicle || o.Dead) && meshes.All(m=>m.Dead) &&
                peerCoat.Dead && peerCoat.mainTexture.Dead,"no remaining character resources");

            var rig=new HumanRig(2);
            rig.Walk(new Pose(2,default,0,0,false),.1f);
            GameObject.FailRender=true;
            bool fault=false;
            try { port.Show(rig); } catch (MissingMemberException) { fault=true; }
            GameObject.FailRender=false;
            Test(fault && GameObject.All.All(o=>o==vehicle || o.Dead),"failed spawn rolls back pieces");
            port.Show(rig);
            using(var display=new UnityHumanView())
            {
                for(int i=0;i<50;i++) display.Draw(rig);
                long startBytes=GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<600;i++) display.Draw(rig);
                long steady=GC.GetAllocatedBytesForCurrentThread()-startBytes;
                Test(steady==0,$"steady projected skin allocated {steady} bytes over 600 frames");
                var scene=GameObject.All.Last(o=>o.Name=="HillCrew.Human.2" && !o.Dead);
                UnityEngine.Object.Destroy(scene);
                display.Draw(rig);
                var replacement=GameObject.All.Last(o=>o.Name=="HillCrew.Human.2" && !o.Dead);
                Test(replacement!=scene && replacement.active,"rebuild after external scene destruction");
            }
            port.Dispose();
            Test(GameObject.All.All(o=>o==vehicle || o.Dead),"recovery and final cleanup");
        }
    }
}
#endif
