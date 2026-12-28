using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot
{
    // Optional override for rivers represented by game-specific volumes or shaders.
    public interface IWaterProbe
    {
        bool TryDepth(Vec ground, out float metres);
    }

    // Resolve only the Unity projections already loaded by the host. No game files required.
    public sealed partial class UnityFootPort : IFootPort, ISurfaceProbe, IWaterSurface
    {
        private readonly ICrew bus;
        private readonly IWaterProbe water;
        private readonly UnityHumanView view = new();
        private readonly Type physics=Live.TypeOf("UnityEngine.Physics");
        private readonly Type character=Live.TypeOf("UnityEngine.CharacterController");
        private readonly Type keyboard=InputType("Keyboard"), gamepad=InputType("Gamepad");
        private readonly Type camera=Live.TypeOf("UnityEngine.Camera");
        private readonly Type time=Live.TypeOf("UnityEngine.Time");
        private readonly Type hitType=Live.TypeOf("UnityEngine.RaycastHit");
        private readonly Type layers=Live.TypeOf("UnityEngine.LayerMask");
        private readonly Type waterRegistry=Live.TypeOf("Il2Cpp.WaterBodyRegistry");
        private readonly object ignore=EnumValue("QueryTriggerInteraction","Ignore");
        private readonly object collide=EnumValue("QueryTriggerInteraction","Collide");
        private int waterMask, floorMask;
        private object body, transform, controller;
        private bool inputWarning, scrambling;
        private float contactUp=1,bodyHeight=ExitSolver.Height;

#if HILLCREW_MELON
        internal static bool InGame => true;
#else
        internal static bool InGame => Live.TypeOf("UnityEngine.Object") != null ||
            Live.TypeOf("MelonLoader.MelonMod") != null;
#endif
        private static Type InputType(string name) =>
            Live.TypeOf("UnityEngine.InputSystem."+name) ?? Live.TypeOf("Il2CppUnityEngine.InputSystem."+name);

        public UnityFootPort(ICrew bus)
        {
            this.bus=bus;
            surfaces=new SurfaceProbe(bus);
            water=(bus as IServiceProvider)?.GetService(typeof(IWaterProbe)) as IWaterProbe;
        }

        internal static object EnumValue(string typeName,string member)
        {
            var type=Live.TypeOf("UnityEngine."+typeName);
            return type != null && type.IsEnum && Enum.TryParse(type,member,false,out var item) ? item : null;
        }

        internal static object Create(string name) =>
            Activator.CreateInstance(Live.TypeOf("UnityEngine.GameObject") ??
                throw new MissingMemberException("UnityEngine.GameObject"),name);
        internal static void Require(bool success,string member)
        {
            if (!success) throw new MissingMemberException("Missing Unity binding for "+member);
        }

        internal static void Destroy(object item)
        {
            if (!Live.Alive(item)) return;
            Live.Invoke(item,"SetActive",out _,false);
            var unity=Live.TypeOf("UnityEngine.Object");
            Require(Live.Invoke(unity,"Destroy",out _,item) || Live.Invoke(unity,"Destroy",out _,item,0f),"Object.Destroy");
        }

        private bool Masks()
        {
            if (floorMask!=0) return true;
            int layer=Live.Call(layers,"NameToLayer","Water") is int w ? w : -1;
            if (layer<0 && water==null && waterRegistry==null) return false;
            waterMask=layer<0 ? 0 : 1<<layer;
            // The controller lives on Ignore Raycast. Cosmetic meshes have no colliders.
            floorMask=~((1<<2)|waterMask);
            return true;
        }

        public bool TryLayout(TruckView truck,out ExitLayout layout)
        {
            layout=default;
            var vehicle=bus.FindTruck(truck.Truck);
            if (!Live.Alive(vehicle)) return false;
            Require(character!=null && hitType!=null && ignore!=null && physics!=null && Masks(),
                "CharacterController, Physics, RaycastHit or Water layer");
            var tr=Live.Get(vehicle,"transform");
            if (!Live.TryPosition(Live.Get(tr,"position"),out var position) ||
                !Live.TryPosition(Live.Get(tr,"eulerAngles"),out var angles) ||
                FootMath.DistanceSquared(position,truck.Position)>4) return false;
            // As with hood look, measure in the vehicle's own frame so a
            // rotated world AABB cannot expand the step. PhysX still checks
            // the actual body, wheels and any oversized load at every sample.
            float side=1.65f,front=2.8f,rear=2.8f;
            foreach (var state in Live.Elements(Live.Get(vehicle,"wheelState"),24))
            {
                var wheel=Live.Get(state,"wheelCol");
                if (!Live.Alive(wheel) || !Live.TryPosition(Live.Call(vehicle,"GetWheelLocalPosition",wheel),out var p) ||
                    Live.Get(wheel,"tireRadius") is not float r || !(r>.1f && r<1.5f)) continue;
                side=MathF.Max(side,MathF.Abs(p.X)+Math.Clamp(r*.43f,.1f,.32f)+ExitSolver.Radius+.2f);
                front=MathF.Max(front,p.Z+r+ExitSolver.Radius+.2f);
                rear=MathF.Max(rear,-p.Z+r+ExitSolver.Radius+.2f);
            }
            layout=new ExitLayout(position,angles.Y,side,rear)
                { Pitch=angles.X,Roll=angles.Z,FrontDistance=front };
            return true;
        }

        private bool Ray(Vec top,float distance,int mask,object triggers,out object hit) =>
            Ray(top,new Vec(0,-1,0),distance,mask,triggers,out hit);

        private bool Ray(Vec top,Vec direction,float distance,int mask,object triggers,out object hit)
        {
            hit=null;
            if (physics==null || hitType==null || triggers==null) return false;
            object[] args={Live.Vector(top),Live.Vector(direction),Activator.CreateInstance(hitType),
                distance,mask,triggers};
            Require(Live.Invoke(physics,"Raycast",out var result,args) && result is bool,"Physics.Raycast");
            hit=args[2];
            return result is true;
        }

        public bool TryWaterSurface(Vec near,out float y)
        {
            y=0;
            if (!FootMath.Valid(near)) return false;
            if (water is IWaterSurface provider)
                return provider.TryWaterSurface(near,out y) && float.IsFinite(y);
            return ReadSurface(waterRegistry,near,out y)==true && float.IsFinite(y);
        }

        // false is an explicit dry result. null means no binding, which
        // still permits the conservative layer fallback for exit tests.
        internal static bool? ReadSurface(Type registry,Vec near,out float y)
        {
            y=float.NaN;
            if (registry==null) return null;
            object[] query={Live.Vector(near),0f};
            if (!Live.Invoke(registry,"TryGetWaterSurface",out var result,query)) return null;
            if (result is false) return false;
            if (result is true && query[1] is float level) y=level;
            return true;
        }

        private bool WaterDepth(Vec feet,out float depth)
        {
            depth=0;
            if (water!=null) return water.TryDepth(feet,out depth);
            if (ReadSurface(waterRegistry,feet,out float y) is bool present)
            {
                if (!present) return true;
                if (!float.IsFinite(y)) return false;
                depth=MathF.Max(0,y-feet.Y);
                return float.IsFinite(depth);
            }
            if (waterMask==0 || collide==null) return false;
            // A ray catches surface meshes. A short overlap also catches fully submerged volumes.
            if (Ray(feet with {Y=feet.Y+3},3.01f,waterMask,collide,out var hit))
            {
                if (!Live.TryPosition(Live.Get(hit,"point"),out var surface)) return false;
                depth=MathF.Max(0,surface.Y-feet.Y);
            }
            var start=feet with {Y=feet.Y+ExitSolver.MaxWaterDepth+.021f};
            var end=feet with {Y=feet.Y+bodyHeight};
            return Live.Call(physics,"CheckCapsule",Live.Vector(start),Live.Vector(end),.02f,waterMask,collide) is false;
        }

        public bool TryFloor(Vec near,out Floor floor) => FloorAt(near,1.94f,out floor);
        internal bool TryDrop(Vec near,out Floor floor) => FloorAt(near,4.49f,out floor);

        internal bool WalkFloor(Vec near,float range,out Floor floor) => FloorAt(near,range,out floor,true);

        private bool FloorAt(Vec near,float range,out Floor floor,bool allowDeck=false)
        {
            floor=default;
            if (!Masks() || !Ray(near with {Y=near.Y+.48f},range,floorMask,ignore,out var hit) ||
                !Live.TryPosition(Live.Get(hit,"point"),out var point) ||
                !Live.TryPosition(Live.Get(hit,"normal"),out var normal) ||
                !WaterDepth(point,out float depth)) return false;
            var support=Live.Get(hit,"rigidbody");
            if (support!=null && (!allowDeck || !Identify(support,point,normal,out _))) return false;
            floor=new Floor(point.Y,normal.Y,depth);
            return true;
        }

        public bool CanStand(Vec feet,float radius,float height)
        {
            if (!Masks() || physics==null || ignore==null) return false;
            // Lift the lower sphere just enough to clear a supporting 42 degree slope.
            var bottom=Live.Vector(feet with {Y=feet.Y+radius+.115f});
            var top=Live.Vector(feet with {Y=feet.Y+height-radius});
            var overlap=Live.Call(physics,"CheckCapsule",bottom,top,radius,floorMask,ignore);
            if (overlap is false) return true;
            // A capsule tangent to a bank sits r/cos(angle) above the point
            // beneath its centre. Keep the ordinary exit and wall bound unless
            // the ground under the body is an independently supported bank.
            if (overlap is not true || !TryFloor(feet,out var floor) || MathF.Abs(feet.Y-floor.Height)>.24f) return false;
            if (floor.WaterDepth>ExitSolver.MaxWaterDepth && TryWaterSurface(feet,out var level))
                floor=Trail.ForWalker(floor,level);
            if (ExitSolver.Walkable(floor) || !Trail.Standable(this,feet,floor)) return false;
            if (BankClearance(feet,radius,height,floor.NormalY)) return true;
            // A 43.5 to 46.4 degree transition on the cabin hill contacts
            // the steeper surface about 6 cm before the centre ray crosses
            // it. Recheck the full capsule using that verified tangent.
            return Trail.SteeperBank(this,feet,floor,out var high) &&
                BankClearance(feet,radius,height,high.NormalY);
        }

        internal bool BankClearance(Vec feet,float radius,float height,float up)
        {
            // The sphere stays full size, with the same top and mask. Only
            // the tangent height changes, bounded by the verified slope.
            if (!Masks() || up<.6156f || up>.744f) return false;
            var bottom=Live.Vector(feet with {Y=feet.Y+radius/up+.012f});
            var top=Live.Vector(feet with {Y=feet.Y+height-radius});
            return Live.Call(physics,"CheckCapsule",bottom,top,radius,floorMask,ignore) is false;
        }

        // Network time keeps running while the simulation is paused. The capsule and
        // gait must advance on the same scaled clock as the parked truck.
        internal float ScaledDelta(float fallback) => Live.Get(time,"deltaTime") is float dt ? dt : fallback;
        internal bool StickSprint { get; private set; }

        public WalkAxes ReadAxes()
        {
            var keys=Live.Get(keyboard,"current");
            var pad=Live.Get(gamepad,"current");
            if (keys==null && pad==null && !inputWarning)
            {
                bus.Report("Foot","No movement device. Check the Input System or supply IWalkingInput.");
                inputWarning=true;
            }
            bool Press(object device,string binding) => Live.Get(Live.Get(device,binding),"isPressed") is true;
            float x=(Press(keys,"dKey") ? 1 : 0)-(Press(keys,"aKey") ? 1 : 0);
            float y=(Press(keys,"wKey") ? 1 : 0)-(Press(keys,"sKey") ? 1 : 0);
            if (x==0 && y==0 && pad!=null)
            {
                var stick=Live.Call(Live.Get(pad,"leftStick"),"ReadValue");
                if (Live.Get(stick,"x") is float sx && Live.Get(stick,"y") is float sy) { x=sx; y=sy; }
            }
            var tr=Live.Get(Live.Get(camera,"main"),"transform");
            float yaw=Live.Position(Live.Get(tr,"eulerAngles")).Y;
            StickSprint=Press(pad,"leftStickButton");
            return new WalkAxes(x,y,yaw,
                Press(keys,"leftShiftKey") || Press(keys,"rightShiftKey") || StickSprint,Press(keys,"spaceKey"));
        }

        public void SetBody(bool active,Vec feet) => SetBody(active,feet,ExitSolver.Height);

        internal void Resize(float height)
        {
            if (height==bodyHeight) return;
            // Shrink before lowering the centre. On the way up move the
            // centre first. Neither intermediate shape dips through the floor.
            bool Center(float h) => Live.Set(controller,"center",Live.Vector(new Vec(0,h/2,0)));
            bool Size(float h) => Live.Set(controller,"height",h);
            bool Apply(float h,bool lower) => lower ? Size(h) && Center(h) : Center(h) && Size(h);
            if (Live.Alive(controller) && Apply(height,height<bodyHeight) &&
                Live.Get(controller,"height") is float actual && MathF.Abs(height-actual)<.001f &&
                Live.TryPosition(Live.Get(controller,"center"),out var center) &&
                FootMath.DistanceSquared(center,new Vec(0,height/2,0))<.000001f)
            {
                bodyHeight=height;
                return;
            }
            if (Live.Alive(controller)) Apply(bodyHeight,height>bodyHeight);
            throw new InvalidOperationException("Character capsule could not change stance.");
        }

        internal void SetBody(bool active,Vec feet,float height)
        {
            var prior=body;
            bodyHeight=height;
            scrambling=false;
            contactUp=1;
            body=transform=controller=null;
            Destroy(prior);
            if (!active) return;
            try
            {
                body=Create("HillCrew.LocalWalker");
                transform=Live.Get(body,"transform");
                Require(Live.Invoke(body,"SetActive",out _,false) && Live.Set(body,"layer",2) &&
                    Live.Set(transform,"position",Live.Vector(feet)),"walker transform");
                var type=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",character) ?? character;
                var added=Live.Call(body,"AddComponent",type);
                controller=character.IsInstanceOfType(added) ? added : Live.Component(body,character);
                Require(Live.Alive(controller) &&
                    Live.Set(controller,"height",bodyHeight) &&
                    Live.Set(controller,"center",Live.Vector(new Vec(0,bodyHeight/2,0))) &&
                    Live.Set(controller,"radius",ExitSolver.Radius) &&
                    Live.Set(controller,"stepOffset",ExitSolver.MaxStep) &&
                    Live.Set(controller,"slopeLimit",ExitSolver.SlopeLimitDegrees) &&
                    Live.Set(controller,"skinWidth",.03f) &&
                    Live.Set(controller,"minMoveDistance",0f) &&
                    Live.Invoke(body,"SetActive",out _,true),"CharacterController");
            }
            catch
            {
                SetBody(false,default);
                throw;
            }
        }

        internal void SetBank(bool enabled,float normal=1)
        {
            contactUp=enabled ? normal : 1;
            if (scrambling==enabled) return;
            Require(Live.Alive(controller) && Live.Set(controller,"slopeLimit",
                enabled ? Trail.MaxSlope : ExitSolver.SlopeLimitDegrees),"controller slope");
            scrambling=enabled;
        }

        public Vec MoveBody(Vec delta)
        {
            // The game's collision matrix can ignore layer 2 against Default even
            // though explicit overlap queries see its walls. Check the same standing
            // capsule as the motor, including intermediate points on longer moves.
            const float spacing = .075f;
            float horizontal = MathF.Sqrt(delta.X*delta.X + delta.Z*delta.Z);
            float span=MathF.Max(horizontal,MathF.Abs(delta.Y));
            if (!FootMath.Valid(delta) || span > 64*spacing)
                throw new ArgumentOutOfRangeException(nameof(delta));
            if (span > 0)
            {
                Require(Live.TryPosition(Live.Get(transform,"position"),out var start),"controller position");
                int count = (int)MathF.Ceiling(span/spacing);
                Vec Scale(float f) => new(delta.X*f,delta.Y*f,delta.Z*f);
                for (int i=1; i<=count; i++)
                {
                    var d=Scale((float)i/count);
                    var sample=new Vec(start.X+d.X,start.Y+d.Y,start.Z+d.Z);
                    if (CanStand(sample,ExitSolver.Radius,bodyHeight)) continue;
                    if (scrambling && BankClearance(sample,ExitSolver.Radius,bodyHeight,contactUp)) continue;
                    if (i==1) return start;
                    delta=Scale((float)(i-1)/count);
                    break;
                }
            }
            return MoveController(delta);
        }

        private Vec MoveController(Vec delta)
        {
            Require(Live.Alive(controller) && Live.Invoke(controller,"Move",out _,Live.Vector(delta)),
                "CharacterController.Move");
            Require(Live.TryPosition(Live.Get(transform,"position"),out var feet),"controller position");
            return feet;
        }

        internal void SetEyeView(int player,bool active) => view.SetEyeView(player,active);
        public void Show(HumanRig human) => view.Draw(human);
        public void Hide(int player) => view.Remove(player);
        public void Dispose()
        {
            try { SetBody(false,default); }
            finally { surfaces.Dispose(); view.Dispose(); }
        }
    }
}
