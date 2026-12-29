using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Foot.Tests
{
    internal class Surface : IFootGround
    {
        public Func<Vec, Floor?> FloorAt = p => new Floor(0,1);
        public Predicate<Vec> Clear = _ => true;
        public Func<Vec,float,bool> Room = (_,height) => height >= 1.8f;
        public bool TryFloor(Vec near, out Floor floor)
        {
            var value = FloorAt(near);
            floor = value ?? default;
            return value.HasValue;
        }
        public bool CanStand(Vec feet,float radius,float height) =>
            radius >= .29f && Room(feet,height) && Clear(feet);
    }

    internal class Bus : ICrew
    {
        private sealed class Token : IDisposable
        {
            public Action Remove;
            public void Dispose() => Remove();
        }
        private readonly Dictionary<Type,List<Delegate>> subscriptions = new();
        private readonly Queue<Action> pending = new();
        private bool sending;
        public readonly List<object> Events = new();
        public Frame Current { get; private set; } = new(1,2,false,0,.02f);
        public IDisposable On<T>(Action<T> callback)
        {
            if (!subscriptions.TryGetValue(typeof(T), out var list))
                subscriptions.Add(typeof(T),list = new List<Delegate>());
            list.Add(callback);
            return new Token { Remove = () => list.Remove(callback) };
        }
        public void Emit<T>(T message)
        {
            pending.Enqueue(() =>
            {
                Events.Add(message);
                if (subscriptions.TryGetValue(typeof(T),out var list))
                    foreach (Action<T> action in list.ToArray()) action(message);
            });
            if (sending) return;
            sending=true;
            try { while (pending.Count != 0) pending.Dequeue()(); }
            finally { sending=false; }
        }
        public void Tick(int ms=20)
        {
            Current = Current with { NowMs = Current.NowMs + ms, DeltaSeconds = ms/1000f };
            Emit(Current);
        }
        public T Last<T>() => Events.OfType<T>().Last();
        public int Count<T>() => Events.OfType<T>().Count();
        public Func<Truck,object> Lookup = _=>null;
        public object FindTruck(Truck truck) => Lookup(truck);
        public void SetPlayer(int player, bool host) => Current=Current with {Me=player,IsHost=host};
        public void Report(string component,string message) => Events.Add(message);
    }

    public static partial class Program
    {
        private static readonly Truck T1 = new(101,1), T2 = new(102,1);
        private static readonly TruckView View = new(T1,1,new Vec(0,.55f,0),0);
        private static readonly CrewState Riding = new(2,Mode.Riding,T2,T1,1,View.Position);
        private static int count;
        private static void Test(bool pass,string name)
        {
            if (!pass) throw new Exception(name);
            count++;
        }
        private static bool Near(float a,float b) => MathF.Abs(a-b) < .001f;
        private static void GroundTests()
        {
            var surface = new Surface();
            ExitSide Check(int seat=1, float yaw=0, float speed=0)
            {
                var hit = ExitSolver.Find(View with { SpeedMps=speed },seat,new ExitLayout(View.Position,yaw),
                    surface,out var side);
                Test(hit.Safe == (side != ExitSide.None), "consistency");
                return side;
            }
            Test(Check(0)==ExitSide.Left && Check()==ExitSide.Right, "near door");
            surface.Clear = p => p.X < -1;
            Test(Check()==ExitSide.Left, "blocked right door");
            surface.Clear = p => p.Z < -2;
            Test(Check()==ExitSide.Rear, "rear fallback");
            surface.Clear = p => p.Z < -1;
            Test(Check(yaw:90)==ExitSide.Right,"turned truck");
            surface.Clear = _ => false;
            Test(Check()==ExitSide.None,"blocked all");
            surface.Clear = _ => true;
            Test(Check(speed:-.6f)==ExitSide.None && Check(speed:float.NaN)==ExitSide.None,"unsafe speed");
            foreach (var floor in new Floor?[] {null,new(-8,1),new(2,1),new(0,1,.6f),
                new(0,.5f),new(float.NaN,1),new(0,float.NaN)})
            {
                surface.FloorAt = _ => floor;
                Test(Check()==ExitSide.None,"reject missing ground, steep, drop, rise, water or bad geometry");
            }
            surface.FloorAt = p => p.X > 1.8f ? null : new(0,1);
            Test(Check()==ExitSide.Left,"partial cliff edge");
        }
        private static void EscapeTests()
        {
            var scene=new Surface();
            var flat=new ExitLayout(View.Position,0);
            foreach (int seat in new[]{0,1})
            foreach (int mask in Enumerable.Range(0,16))
            {
                int Region(Vec p)=>p.Z < -2 ? 4 : p.Z > 2 ? 8 : p.X<0 ? 1 : 2;
                scene.Clear=p=>(Region(p)&mask)!=0;
                var exit=ExitSolver.Find(View,seat,flat,scene,out var side);
                Test(exit.Safe==(mask!=0) && (!exit.Safe || (Region(exit.Ground)&mask)!=0),
                    $"open perimeter sector, seat {seat} mask {mask}");
                if (exit.Safe) Test(ExitSolver.Validate(View,seat,flat,scene,exit.Ground,false,null),
                    "local and host agree on open route");
            }
            scene.Clear=p=>true;
            foreach(float roll in new[]{-90f,90f,180f})
            foreach(float yaw in new[]{0f,68f,145f,268f})
            {
                var rolled=View with {Position=new Vec(0,roll==180 ? 1.8f : 1,0)};
                var layout=new ExitLayout(rolled.Position,yaw) { Roll=roll };
                var exit=ExitSolver.Find(rolled,0,layout,scene,out var side);
                Test(exit.Safe && exit.Ground.Y==0 && (roll!=180 || exit.Ground.X*exit.Ground.X+exit.Ground.Z*exit.Ground.Z>2),
                    "rolled cab uses another opening or inverted window");
                var shifted=layout with { Chassis=new Vec(4,1,2) };
                Test(!ExitSolver.Validate(rolled,0,shifted,scene,exit.Ground,false,null),
                    "do not accept stale points after the cab moves");
            }
            var pitched=new ExitLayout(View.Position,0) { Pitch=15, Roll=19 };
            var driver=ExitSolver.Find(View,0,pitched,scene,out _);
            Test(driver.Safe && MathF.Abs(driver.Ground.X+1.65f)>.04f &&
                MathF.Abs(driver.Ground.Z-.18f)>.06f,"pitch and roll change the projected door");
            var bad=flat with { Pitch=float.NaN };
            Test(!ExitSolver.Find(View,1,bad,scene,out _).Safe,"unknown rotation is not upright");
            Test(!ExitSolver.Validate(View,1,flat,scene,new Vec(0,0,.2f),false,null),
                "no arbitrary landing under the truck");
            Test(!ExitSolver.Validate(View,1,flat,scene,new Vec(1.65f,.25f,.18f),false,null),
                "no floating landing");
            var margin=new TruckView(T1,1,new Vec(0,.55f,0),0);
            var far=new ExitLayout(margin.Position,0,3,4);
            scene.FloorAt=p=>p.X>3.62f && p.Z < -4.35f ? new Floor(0,1) : null;
            var closer=margin with { Position=new Vec(.5f,.55f,0) };
            Test(ExitSolver.Find(closer,1,far,scene,out _,true).Safe &&
                !ExitSolver.Find(margin,1,far,scene,out _,true).Safe,"no emergency outside 6m");
            scene.FloorAt=p=>MathF.Abs(p.X)>=2 && MathF.Abs(p.Z)<.7f ? new Floor(0,1) : null;
            var alternate=ExitSolver.Find(View,1,flat,scene,out _,true);
            Test(!ExitSolver.Find(View,1,flat,scene,out _).Safe && alternate.Safe && alternate.Ground.X is >2 and <2.5f,
                "nearest supported exterior ground beyond the unusable doors");
            scene.Clear=p=>MathF.Abs(p.X)<1.84f || MathF.Abs(p.X)>2.06f;
            Test(!ExitSolver.Find(View,1,flat,scene,out _,true).Safe,"a thin wall blocks the whole escape path");
            scene.Clear=p=>true;
            foreach (var who in new[]{1,2})
            {
                var bus=new Bus();
                bus.SetPlayer(who,true);
                using var walker=new WalkerModule(scene);
                walker.Bind(bus);
                bus.Emit(View);
                var actor=who==1 ? new CrewState(1,Mode.Driving,T1,T1,0,View.Position) : Riding;
                bus.Emit(actor);
                bus.Emit(new Input(ActionKind.Exit,true));
                Test(bus.Count<Intent>()==0 && walker.EmergencyGround.HasValue,
                    "ordinary press never commits an emergency");
                scene.Clear=p=>false;
                Test(!walker.EmergencyExit() && bus.Count<Intent>()==0 && walker.EmergencyGround==null,
                    "blocked preview leaves controls intact");
                scene.Clear=p=>true;
                bus.Tick(110);
                Test(walker.EmergencyExit() && bus.Count<Intent>()==1 && !walker.EmergencyExit(),
                    "one deliberate press per emergency");
                var request=bus.Last<Intent>();
                var feet=request.Target.World;
                bool Host(bool emergency=true) => walker.ValidateExit(who,T1,actor.Seat,feet,emergency);
                Test(request.Ref==1 && Host() && !Host(false) &&
                    !walker.ValidateExit(who,T2,actor.Seat,feet,true) &&
                    !walker.ValidateExit(who,T1,1-actor.Seat,feet,true),"exact route, vehicle, seat and intent");
                bus.Emit(View with { SpeedMps=-.36f });
                Test(!Host(),"moving chassis invalidates a pending exit");
                bus.Emit(View);
                bus.Emit(new CrewState(3,Mode.Walking,new Truck(103,1),T1,-1,feet));
                Test(!Host(),"a nearby walker blocks that point even when another is open");
                bus.Emit(new RemotePose(new Pose(3,default,0,0,false)));
                Test(Host(),"new position clears the landing");
                bus.SetPlayer(who,false);
                Test(!Host(),"only authority validates");
            }
        }

        private static void ExitTests()
        {
            var bus=new Bus();
            var world=new Surface{ Clear=_=>false };
            using var module=new WalkerModule(world);
            module.Bind(bus);
            bus.Emit(View);
            bus.Emit(Riding);
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(!bus.Last<ExitCheck>().Safe && bus.Count<Intent>()==0,"blocked, no exit");
            world.Clear=_=>true;
            bus.Emit(new Input(ActionKind.Exit,false));
            Test(bus.Count<Intent>()==0,"release ignored");
            Func<Intent?> held=null;
            module.PrepareExit=(source,fresh)=>{ held=fresh; return true; };
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(held!=null && bus.Count<Intent>()==0,"No request before acquiring controls");
            world.Clear=_=>false;
            Test(held()==null && bus.Count<Intent>()==0,"Door closed while parking");
            world.Clear=_=>true;
            module.Suspend();
            Test(held()==null,"A menu or pause invalidates pending seat input");
            module.Resume();
            module.PrepareExit=null;
            bus.Emit(new Input(ActionKind.Exit,true));
            var check=bus.Last<ExitCheck>();
            var intent=bus.Last<Intent>();
            Test(check.Safe && check.Truck==T1 && check.Seat==1 && intent.Target.World==check.Ground &&
                intent.Kind==ActionKind.Exit && intent.Truck==T1 && intent.Seat==1,"T1 exit, ground sent");
            bus.Tick();
            Test(bus.Count<LocalPose>()==0,"no movement before approval");
            bus.Emit(Riding with { Mode=Mode.Walking, Seat=-1, Position=check.Ground });
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.Position==check.Ground && bus.Last<Hand>().Player==2 &&
                bus.Last<CameraTarget>().World.Y > 1.4f,"walk, hand, camera");
            bus.Emit(View with { Truck=T2, Driver=2 });
            bus.Emit(new Input(ActionKind.ReturnHome,true));
            Test(bus.Last<Intent>()==new Intent(ActionKind.ReturnHome,T2),"return to original truck");
            var poses=bus.Count<LocalPose>();
            bus.Emit(new Reset(2,"portal"));
            bus.Tick();
            Test(bus.Count<LocalPose>()==poses,"reset");
            module.Dispose();
            bus.Emit(View);
            bus.Emit(Riding);
            bus.Tick();
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(bus.Count<Intent>()==2,"dispose");
        }
        public static void Main()
        {
            GroundTests();
            SwimTests();
            ExteriorTests();
            ImpactTests();
            LoadTransferTests();
            ExitTests();
            EscapeTests();
            WalkTests();
            JumpTests();
            InputTests();
            StanceTests();
            SurfaceProbeTests();
            RigTests();
            AnimationTests();
            StandingTests();
            PlayerTests();
            RecoveryWarningTests();
            RemoteTests();
            ReplayTests();
            TraversePathTests();
            AdapterTests();
            Console.WriteLine($"PASS {count} offline Foot assertions");
        }
    }
}
