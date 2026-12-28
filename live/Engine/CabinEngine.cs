#if HILLCREW_CABIN_LAB
using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

// The isolated engine fixture owns the entire test article. No vehicle prefab,
// cabin asset, scene lookup, inventory, camera, driver input or session writes.
internal sealed class CabinEngine : IEngineCase
{
    internal const string Passed="cases-finished synthetic-cabin=4 front-only=2 seats-moved deck=stand-walk-wall-crouch-sit-rise cargo-blocked retired";
    private const int Driver=41, Walker=44;
    private const float Floor=.65f;
    private static readonly Vec Origin=new(233,720,-511);
    private static readonly Truck First=new(801,1), Ride=new(801,2);
    private static readonly Vec[] Hips={new(-.46f,.89f,1.11f),new(.46f,.89f,1.11f),
        new(-.42f,.83f,.19f),new(.42f,.83f,.19f)};

    // Only data normally provided by the vehicle definition is synthetic.
    // Use the real Unity transform, colliders and kinematic Rigidbody for
    // all contact, obstruction, support and generation checks.
    private sealed class TestTruck
    {
        public object transform,cachedRigidbody;
        public bool Pickup;
        public object GetComponent(object _) => this;
        public object TryCast<T>() => typeof(T).FullName=="Il2Cpp.VehicleCustomizationController" ?
            new { CurrentCarInfo=new { hasBed=Pickup, CarColliderBounds=new {
                center=Live.Vector(new Vec(0,1,0)),extents=Live.Vector(new Vec(1, .86f, 2.55f)) } } } : null;
    }
    private sealed class Course : IWalkingInput,IWaterProbe
    {
        public WalkAxes Axes;
        public WalkAxes ReadAxes()=>Axes;
        public bool TryDepth(Vec point,out float depth) { depth=0; return MathF.Abs(point.Y-Origin.Y)<3; }
    }

    private readonly TestTruck truck=new();
    private readonly Course course=new();
    private readonly List<object> owned=new(),retired=new();
    private readonly CabinSeat[] slots=new CabinSeat[4];
    private readonly SeatPose[] mounts=new SeatPose[4];
    private readonly object[] roots=new object[4];
    private CrewBus people,observer;
    private UnityFootPort port;
    private SeatModule seats;
    private WalkerModule walker;
    private Pose? observed;
    private object row,rail,cargo,body;
    private string phase="create";
    private int step,frame,slotMask,mountMask,retiredAt;
    private bool disposed,failed,controllerFault;
    private float yaw,travel;
    private Vec anchor;
    private static Type Unity(string type)=>Live.TypeOf("UnityEngine."+type)??throw new MissingMemberException();
    private static Vector3 V(Vec p)=>new(p.X,p.Y,p.Z);
    private sealed class Mismatch : Exception
    {
        internal readonly int Line,Mm;
        internal Mismatch(int line,int mm) { Line=line; Mm=mm; }
    }
    private static void Require(bool ok,[CallerLineNumber] int line=0)
    { if (!ok) throw new Mismatch(line,-1); }
    private static void Near(Vec a,Vec b,float tolerance=.006f,[CallerLineNumber] int line=0)
    {
        float distance=Vector3.Distance(V(a),V(b));
        if (!(distance<=tolerance)) throw new Mismatch(line,(int)MathF.Round(distance*1000));
    }
    private static Vec AsVec(object value)=>Live.TryPosition(value,out var point)?point:throw new InvalidOperationException();
    private static object Transform(object gameObject)=>Live.Get(gameObject,"transform");
    private static void Active(object go,bool state)=>Require(Live.Invoke(go,"SetActive",out _,state));
    private static void Preserve(object go)=>Require(Live.Get(Transform(go),"parent")==null &&
        Live.Invoke(Unity("Object"),"DontDestroyOnLoad",out _,go));
    private static object Add(object go,string name)
    {
        var t=Unity(name);
        var il=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",t)??t;
        var value=Live.Call(go,"AddComponent",il);
        var component=t.IsInstanceOfType(value)?value:Live.Component(go,t);
        Require(Live.Alive(component));
        return component;
    }

    private object Item(string label,Vec point,Vec? box=null,object parent=null)
    {
        var go=Activator.CreateInstance(Unity("GameObject"),"HillCrew.Lab.Cab."+label);
        owned.Add(go);
        Active(go,false);
        var tr=Transform(go);
        if (parent==null) Preserve(go);
        else Require(Live.Invoke(tr,"SetParent",out _,parent,false));
        Require(Live.Set(tr,"localPosition",Live.Vector(point)));
        if (box.HasValue)
        {
            var collider=Add(go,"BoxCollider");
            Require(Live.Set(collider,"size",Live.Vector(box.Value)) &&
                Live.Get(collider,"enabled") is true && Live.Get(collider,"isTrigger") is false);
        }
        Active(go,true);
        return go;
    }

    private Vec World(Vec p)=>AsVec(Live.Call(truck.transform,"TransformPoint",Live.Vector(p)));
    private Vec Local(Vec p)=>AsVec(Live.Call(truck.transform,"InverseTransformPoint",Live.Vector(p)));
    private void Place(float advance,float angle)
    {
        yaw=angle;
        travel=advance;
        var rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,angle*MathF.PI/180);
        var q=Activator.CreateInstance(Unity("Quaternion"),rotation.X,rotation.Y,rotation.Z,rotation.W);
        var at=Origin with { Z=Origin.Z+advance };
        // SyncTransforms sends the fixture transform to physics. A write to
        // Rigidbody.position can leave the visual mount on the prior frame.
        Require(Live.Invoke(truck.transform,"SetPositionAndRotation",out _,Live.Vector(at),q) &&
            Live.Invoke(Unity("Physics"),"SyncTransforms",out _));
        Near(World(default),at);
        Near(AsVec(Live.Get(truck.cachedRigidbody,"position")),at);
        var axis=Vector3.Transform(Vector3.UnitZ,rotation);
        Near(World(new(0,0,1)),new(at.X+axis.X,at.Y+axis.Y,at.Z+axis.Z));
    }

    private void Setup()
    {
        var cab=Item("Frame",Origin);
        truck.transform=Transform(cab);
        truck.cachedRigidbody=Add(cab,"Rigidbody");
        Require(Live.Set(truck.cachedRigidbody,"useGravity",false) &&
            Live.Set(truck.cachedRigidbody,"isKinematic",true));
        row=Item("Rear",default,null,truck.transform);
        for (int i=0;i<4;i++)
        {
            var parent=i<2?truck.transform:Transform(row);
            Item("Seat"+i,Hips[i],null,parent);
            Item("Door"+i,Hips[i] with {X=(i%2==0?-1:1)*.98f},null,parent);
        }
        Active(row,false);
        // Open tail with a flush stationary boarding platform. A waist-high
        // rail is a real obstacle to the walking controller on both sides.
        Item("Platform",Origin with {Y=Origin.Y+Floor-.10f,Z=Origin.Z-3.60f},new(3,.2f,2.08f));
        Item("Floor",new(0,Floor-.10f,-1.475f),new(2,.2f,2.15f),truck.transform);
        Item("Partition",new(0,1.35f,-.33f),new(2,1.5f,.12f),truck.transform);
        Item("Left",new(-.95f,Floor+.37f,-1.475f),new(.1f,.74f,2.15f),truck.transform);
        rail=Item("Right",new(.95f,Floor+.37f,-1.475f),new(.1f,.74f,2.15f),truck.transform);
        cargo=Item("Box",new(0,Floor+.28f,-1.95f),new(.5f,.56f,.28f),truck.transform);
        Active(cargo,false);
        Place(0,0);

        people=new(new Frame(1,Walker,false,0,0));
        people.Register<IWaterProbe>(course);
        people.Register<IWalkingInput>(course);
        port=new UnityFootPort(people);
        walker=new WalkerModule(port);
        walker.Bind(people);
        walker.PrepareEquipment=(rig,p)=>
        {
            if (p.Support.Truck==Ride && walker.ResolveSupport(p.Support,out _,out var n,out _))
                rig.SetDeck(p.Support,n,AsVec(Live.Get(truck.transform,"eulerAngles")));
        };
        walker.SetContacts=static(rig,f)=>rig.SetFooting(f.LeftRise,f.RightRise,f.Climb,f.Mantle,f.Height,f.Heading,f.Lip);
        people.On<LocalPose>(p=>observed=p.Value);
        people.On<Intent>(_=>controllerFault=true);

        // The seat service never receives its own local driver. Only the
        // second, movement-only bus sees a local occupant and synthetic axes.
        observer=new(new Frame(1,90,false,0,0));
        seats=new SeatModule();
        seats.Bind(observer);
        observer.On<CabinSeat>(s=>
        {
            if (s.Truck!=Ride) return;
            slots[s.Seat]=s;
            slotMask|=1<<s.Seat;
            people.Emit(s);
        });
        observer.On<SeatPose>(s=>
        {
            if (s.Truck!=Ride) return;
            mounts[s.Seat]=s;
            mountMask|=1<<s.Seat;
            people.Emit(s);
        });
    }

    private static void Advance(CrewBus bus)=>bus.Advance(bus.Current with {
        NowMs=bus.Current.NowMs+50, DeltaSeconds=.05f });
    private void RigState(CrewState state) { people.Emit(state); observer.Emit(state); }
    private void Publish()
    {
        var v=new TruckView(Ride,Driver,World(default),travel>0?.8f:0);
        people.Emit(v);
        observer.Emit(v);
        mountMask=0;
        Advance(observer);
        walker.FixedSupport();
        observed=null;
        Advance(people);
        Require(!controllerFault);
    }

    private void Measure()
    {
        phase="front-only";
        observer.Track(First,truck);
        observer.Emit(new TruckView(First,Driver,Origin,0));
        Require(seats.Capacity(First)==2);
        Active(row,true);
        observer.Emit(new TruckView(First,Driver,Origin,0));
        Require(seats.Capacity(First)==2);
        observer.Forget(First);
        phase="derived-cabin";
        people.Track(Ride,truck);
        observer.Track(Ride,truck);
        Publish();
        Require(seats.Capacity(Ride)==4 && slotMask==15);
        for (int i=0;i<4;i++)
        {
            var s=slots[i];
            Near(s.LocalPosition,Hips[i]);
            Near(s.LocalView,Hips[i] with {Y=Hips[i].Y+.65f});
            Require(MathF.Abs(s.LocalDoor.X-(i%2==0?-.98f:.98f))<.005f && MathF.Abs(s.LocalDoor.Z-Hips[i].Z)<.005f);
            var home=i==0?Ride:new Truck((uint)(810+i),1);
            RigState(new(Driver+i,i==0?Mode.Driving:Mode.Riding,home,Ride,i,Origin));
        }
    }

    private HumanRig Model(int slot,bool seated)
    {
        int id=Driver+slot;
        Require(walker.TryGetHuman(id,out var rig) && rig.Seated==seated);
        var models=(IDictionary)Live.Get(Live.Get(port,"view"),"models");
        var model=models[id];
        var root=Live.Get(model,"Root");
        Require(Live.Get(root,"activeInHierarchy") is true);
        if (!Live.Same(root,roots[slot]))
        {
            Preserve(root);
            roots[slot]=root;
            retired.Add(root);
        }
        var parts=(object[])Live.Get(model,"Bones");
        var skins=(object[])Live.Get(model,"Skins");
        Require(parts.Length==55 && skins.Length==4);
        Near(AsVec(Live.Get(parts[0],"position")),rig.Pelvis.World);
        foreach (var skin in skins)
            Require(Live.Get(skin,"enabled") is bool on && on!=seated && Live.Alive(Live.Get(skin,"sharedMesh")));
        return rig;
    }

    private void Cabin()
    {
        Publish();
        Require(mountMask==15);
        for (int i=0;i<4;i++)
        {
            var rig=Model(i,true);
            var expected=World(Hips[i]);
            Near(mounts[i].World,expected);
            Near(rig.Pelvis.World,expected);
            for (int j=0;j<i;j++)
                Require(!Live.Same(roots[j],roots[i]) && Vector3.Distance(V(mounts[j].World),V(expected))>.7f);
        }
    }

    private Pose Move(WalkAxes axes,bool advance=true)
    {
        if (advance) Place(travel+.04f,yaw+.25f);
        course.Axes=axes;
        Publish();
        Require(mountMask==7 && observed.HasValue && observed.Value.Player==Walker && walker.Grounded);
        var p=observed.Value;
        var current=Live.Get(port,"body");
        if (body==null) { body=current; Preserve(body); retired.Add(body); }
        Require(Live.Same(current,body) && Live.Get(body,"activeInHierarchy") is true &&
            Live.Get(Live.Get(port,"controller"),"enabled") is true);
        Near(AsVec(Live.Get(Transform(body),"position")),p.Position);
        var rig=Model(3,false);
        if (advance)
        {
            Require(p.Support.Truck==Ride);
            Require(walker.ResolveSupport(p.Support,out var at,out var normal,out _) && normal.Y>.99f);
            Near(World(p.Support.LocalPoint),at);
            Near(p.Position,at,.05f);
            Require(Live.Get(rig,"OnDeck") is true);
            Near(Model(2,true).Pelvis.World,World(Hips[2]));
        }
        return p;
    }

    private void StepCase(int tick)
    {
        var at=new RideContact(Ride,new Vec(0,Floor,-1.32f),new Vec(0,1,0));
        void Next() { step++;frame=0; }
        int n=frame++;
        switch (step)
        {
            case 0:
                Setup();
                Next(); break;
            case 1:
                Measure();
                Next(); break;
            case 2:
                phase="four-occupants";
                Cabin();
                Next(); break;
            case 3:
                phase="rotated-seats";
                Place(2,31);
                Cabin();
                Place(0,0);
                Next(); break;
            case 4:
                phase="metadata-and-colliders";
                Cabin();
                Require(!walker.IsBed(at));
                truck.Pickup=true;
                Require(walker.IsBed(at));
                Active(cargo,true);
                Next(); break;
            case 5:
                phase="cargo";
                Require(!walker.IsBed(at));
                Active(cargo,false);
                Active(rail,false);
                Next(); break;
            case 6:
                phase="missing-rail";
                Require(!walker.IsBed(at));
                Active(rail,true);
                Next(); break;
            case 7:
                phase="boarding-platform";
                Require(walker.IsBed(at));
                RigState(new(Walker,Mode.Walking,new Truck(813,1),Ride,-1,World(new(0,Floor,-3.3f))));
                Require(Move(default,false).Support==default);
                Next(); break;
            case 8:
                phase="walk-on";
                var entry=Move(new(0,1,0),false);
                Require(n<28);
                if (Local(entry.Position).Z>=-1.38f)
                {
                    Require(entry.Support.Truck==Ride);
                    anchor=entry.Support.LocalPoint;
                    Next();
                }
                break;
            case 9:
                phase="standing";
                var standing=Move(default);
                Require(!standing.Crouched && !standing.BedSeated);
                Near(anchor,standing.Support.LocalPoint,.018f);
                if (n==7) { Require(walker.BedAvailable);Next(); }
                break;
            case 10:
                phase="rail-contact";
                var blocked=Move(new(1,0,yaw));
                Require(blocked.Support.LocalPoint.X<.65f);
                if (n==10)
                {
                    // The rail face is .90 m away. A .30 m capsule can
                    // approach it but cannot complete 1.18 m of input.
                    Require(blocked.Support.LocalPoint.X>.42f);
                    Next();
                }
                break;
            case 11:
                phase="walk-back";
                var back=Move(new(-1,0,yaw));
                Require(n<10);
                if (back.Support.LocalPoint.X<=.09f)
                {
                    anchor=back.Support.LocalPoint;
                    people.Emit(new CrouchToggle());
                    Next();
                }
                break;
            case 12:
                phase="crouch";
                var low=Move(default);
                Near(anchor,low.Support.LocalPoint,.018f);
                Require(low.Crouched && !low.BedSeated);
                if (n==7)
                {
                    Require(walker.BedAvailable && Model(3,false).Crouch>.99f);
                    people.Emit(new BedToggle());
                    Next();
                }
                break;
            case 13:
                phase="seated-in-bed";
                var sitting=Move(default);
                Near(anchor,sitting.Support.LocalPoint,.018f);
                Require(sitting.Crouched && sitting.BedSeated && sitting.SpeedMps==0);
                if (n>=9)
                {
                    var rig=Model(3,false);
                    Require(Live.Get(rig,"BedWeight") is float weight && weight>.99f);
                    Require(MathF.Abs(MathF.IEEERemainder(sitting.Yaw-yaw-180,360))<.3f);
                    var hip=Local(rig.Pelvis.World);
                    Require(hip.Y-Floor is >.07f and <.19f &&
                        MathF.Abs(hip.X-anchor.X)<.05f && MathF.Abs(hip.Z-anchor.Z)<.08f);
                }
                if (n==19)
                {
                    people.Emit(new BedToggle());
                    Next();
                }
                break;
            case 14:
                phase="stand-up";
                var risen=Move(default);
                Require(!risen.BedSeated);
                Near(anchor,risen.Support.LocalPoint,.018f);
                if (n==14)
                {
                    var rig=Model(3,false);
                    Require(!risen.Crouched && rig.Crouch<.01f && Local(rig.Pelvis.World).Y-Floor>.78f);
                    Require(travel>2 && yaw>12 && walker.IsBed(risen.Support));
                    phase="support-retired";
                    people.Forget(Ride);
                    Require(!walker.ResolveSupport(risen.Support,out _,out _,out _) && !walker.IsBed(risen.Support));
                    Dispose();
                    retiredAt=tick;
                    Next();
                }
                break;
        }
    }

    public bool Step(int tick,Action<string,bool,string> report)
    {
        if (tick<8) return false;
        try
        {
            if (step<15)
            {
                Require(tick<154);
                StepCase(tick);
                return false;
            }
            if (tick-retiredAt<3) return false;
            phase="cleanup";
            Require(!failed && retired.Count>=6 && retired.TrueForAll(o=>!Live.Alive(o)) &&
                owned.TrueForAll(o=>!Live.Alive(o)));
            return true;
        }
        catch (Exception e)
        {
            string diagnostic=e is Mismatch m ? $" line={m.Line} mm={m.Mm}" : " binding";
            if (observed is Pose p)
                diagnostic+=$" deck={p.Support.Truck.Generation} x={MathF.Round(p.Support.LocalPoint.X*1000)} z={MathF.Round(p.Support.LocalPoint.Z*1000)}";
            report("engine-error",false,$"synthetic-cabin {phase} frame={frame}"+diagnostic);
            return true;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        void Attempt(Action act) { try { act(); } catch (Exception) { failed=true; } }
        Attempt(()=>walker?.Dispose());
        Attempt(()=>port?.Dispose());
        Attempt(()=>seats?.Dispose());
        Attempt(()=>observer?.Dispose());
        Attempt(()=>people?.Dispose());
        foreach (var go in owned) Attempt(()=>
        {
            if (!Live.Alive(go)) return;
            Active(go,false);
            Require(Live.Invoke(Unity("Object"),"Destroy",out _,go) ||
                Live.Invoke(Unity("Object"),"Destroy",out _,go,0f));
        });
    }
}
#endif
