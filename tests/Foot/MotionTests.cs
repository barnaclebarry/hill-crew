using System;
using System.Linq;
using HillCrew.V1;

namespace HillCrew.Foot.Tests
{
    internal sealed class Scene : Surface, IFootPort
    {
        public bool Active, LayoutMissing, Fault;
        public int Starts,Stops;
        public Vec Feet;
        public WalkAxes Axes;
        public readonly System.Collections.Generic.Dictionary<int,HumanRig> Visible=new();
        public bool TryLayout(TruckView truck,out ExitLayout layout)
        {
            layout=new ExitLayout(truck.Position,0);
            return !LayoutMissing;
        }
        public void SetBody(bool active,Vec feet)
        {
            if (active) Starts++; else Stops++;
            Active=active;
            Feet=feet;
        }
        public WalkAxes ReadAxes() => Axes;
        public Vec MoveBody(Vec delta)
        {
            if (Fault || !Active) throw new InvalidOperationException("Controller lost");
            return Feet=new Vec(Feet.X+delta.X,Feet.Y+delta.Y,Feet.Z+delta.Z);
        }
        public void Show(HumanRig actor) => Visible[actor.Player]=actor;
        public void Hide(int player) => Visible.Remove(player);
        public void Dispose() { }
    }

    public static partial class Program
    {
        private static void WalkTests()
        {
            var ground=new Surface();
            var motor=new FootMotor();
            Pose Move(WalkAxes axes,bool loaded=false,float dt=.1f) => motor.Step(dt,axes,loaded,ground,null);
            void Start() => motor.Start(2,default,0);
            Start();
            var diagonal=Move(new WalkAxes(1,1,0));
            Test(Near(diagonal.SpeedMps,2.15f) && Near(diagonal.Position.X,diagonal.Position.Z),"diagonal cap");
            Start();
            var forward=new WalkAxes(0,1,90,true);
            Test(Near(Move(forward).Position.X,.425f) && Near(motor.Pose.Position.Z,0),"camera-relative jog");
            Test(Near(Move(forward,true).SpeedMps,2.15f),"carrying disables jog");
            Test(Move(default).SpeedMps==0 && Move(new WalkAxes(.07f,0,0)).SpeedMps==0,"stick drift");
            Test(Move(new WalkAxes(float.NaN,1,0)).SpeedMps==0,"bad device sample");
            Test(Move(forward,dt:float.NaN).SpeedMps==0,"bad delta");
            Test(Near(Move(forward,dt:8).Position.X,1.065f),"hitch movement capped");
            Start();
            ground.FloorAt=p=>p.X>.1f ? new Floor(.24f,1) : new Floor(0,1);
            Test(Near(Move(forward).Position.Y,.24f),"small step up");
            foreach(var block in new Floor?[]{null,new(.4f,1),new(-2,1),new(0,.65f),new(0,1,.7f)})
            {
                Start();
                ground.FloorAt=p=>p.X>.1f ? block : new Floor(0,1);
                Test(Move(forward).Position.X<=.1f,"reject void, tall steps, drops, steep slope or water");
            }
            Start();
            ground.FloorAt=p=>new Floor(0,1);
            ground.Clear=p=>p.X<=.01f;
            var slide=Move(new WalkAxes(1,1,0));
            Test(slide.Position.X<=.01f && slide.Position.Z>.1f,"wall slide");
            Start();
            ground.Clear=p=>true;
            ground.FloorAt=p=>new Floor(-.65f,1);
            var falling=Move(default);
            Test(falling.Position.Y<0 && falling.Position.Y>-.2f,"gravity");
            Test(Near(Move(default).Position.Y,-.39f) && Near(Move(default).Position.Y,-.65f),"grounded");
            ground.FloorAt=p=>null;
            for (int i=0;i<4;i++) Move(default);
            bool lost=false;
            try { Move(default); } catch(InvalidOperationException) { lost=true; }
            Test(lost,"controller cannot float indefinitely after terrain unload");
        }

        private static void RigTests()
        {
            var human=new HumanRig(1);
            var p=new Pose(1,default,0,0,false);
            human.Walk(p,.1f);
            var parts=human.Pieces.ToArray();
            Test(parts.Length>=32 && parts.All(a=>a.Size.X>0 && Near(a.Rotation.Length(),1)),"rig pieces");
            Test(human.Jacket!=new HumanRig(2).Jacket,"crew colors");
            Test(parts.Any(a=>a.Center.Y>1.6f) && parts.Any(a=>a.Center.Y<.08f),"head and boots");
            var resting=human.Hand;
            human.Walk(p with {SpeedMps=2},.1f);
            Test(human.Hand!=resting && human.Pieces.Length==parts.Length,"walking swing");
            human.Walk(p with {Carrying=true},.1f);
            var glove=human.Pieces[^1].Center;
            Test(human.Hand==new Vec(glove.X,glove.Y,glove.Z) && human.Hand.Z>resting.Z+.2f,"actual glove");
            var held=human.Hand;
            human.Reach();
            human.Walk(p with {Carrying=true},.1f);
            Test(human.Hand.Z>held.Z,"reach");
            human.Sit(new SeatPose(T1,1,new Vec(10,1,0),new Vec(6,90,12)),.1f);
            Test(human.Seated && !human.Carrying && Near(human.Pieces[0].Center.X,10) &&
                Near(human.Pieces[0].Center.Y,1) && human.Hand.X>10,"seat root and orientation");
            foreach(float speed in new[]{0,1.5f,2.15f,4.25f})
            {
                bool planted=true;
                for(int frame=0;frame<100;frame++)
                {
                    human.Walk(p with {SpeedMps=speed},.016f);
                    var soles=human.Pieces.ToArray().Where(a=>a.Rgb==0x282523).ToArray();
                    planted &= soles.Length==2 && Near(soles.Min(a=>a.Center.Y-a.Size.Y/2),0);
                }
                Test(planted,"grounded stance foot");
            }
        }

        private static void PlayerTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var module=new WalkerModule(world);
            module.Bind(bus);
            bus.Emit(View);
            bus.Emit(View with { Truck=T2,Driver=2 });
            bus.Emit(Riding);
            var seat=new SeatPose(T1,1,new Vec(.44f,1,0),default);
            bus.Emit(seat);
            bus.Tick();
            Test(!world.Active && world.Visible[2].Seated,"riding no collider");
            bus.Emit(seat with {World=new Vec(3,1,8)});
            Test(Near(world.Visible[2].Pieces[0].Center.Z,8),"seat tracks current frame");
            bus.Emit(seat with {World=new Vec(float.NaN,1,8)});
            Test(!world.Visible.ContainsKey(2),"invalid transform hidden");
            bus.Emit(seat);
            bus.Tick();
            world.LayoutMissing=true;
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(bus.Count<Intent>()==0 && !bus.Last<ExitCheck>().Safe,"missing truck");
            world.LayoutMissing=false;
            bus.Emit(new Input(ActionKind.Exit,true));
            bus.Emit(new Input(ActionKind.Exit,true));
            Test(bus.Count<Intent>()==1 && !world.Active,"one pending intent");
            var walking=Riding with { Mode=Mode.Walking, Seat=-1, Position=bus.Last<ExitCheck>().Ground };
            bus.Emit(walking);
            world.Axes=new WalkAxes(0,1,0);
            bus.Tick(100);
            var moved=world.Feet;
            Test(world.Active && moved.Z>walking.Position.Z && !world.Visible[2].Seated,"approved walk");
            bus.Emit(Riding with {Seat=-1});
            Test(world.Active,"invalid mode and seat combination ignored");
            bus.Emit(walking);
            bus.Tick(100);
            Test(world.Starts==1 && world.Feet.Z>moved.Z,"no snap on repeated state");
            moved=world.Feet;
            module.Suspend();
            bus.Tick(100);
            Test(world.Feet==moved,"menus");
            module.Resume();
            void Action(ActionKind action,bool accepted=true,uint epoch=1) =>
                bus.Emit(new Decision(new Request(epoch,2,1,new Intent(action,T1)),accepted,""));
            Action(ActionKind.TakeHook,false);
            Action(ActionKind.TakeHook,epoch:99);
            bus.Tick();
            Test(!world.Visible[2].Carrying && world.Feet!=moved,"resume, rejected and stale take");
            Action(ActionKind.TakeHook);
            bus.Tick();
            Test(bus.Last<LocalPose>().Value.Carrying && world.Visible[2].Carrying &&
                bus.Last<Hand>().World==world.Visible[2].Hand,"carry relayed");
            Action(ActionKind.Clip);
            bus.Emit(new WinchReadback(T2,3,true,3,0,false,false));
            bus.Tick();
            Test(world.Visible[2].Carrying,"wait for correct truck readback");
            bus.Emit(new WinchReadback(T1,3,true,3,0,false,false));
            bus.Tick();
            Test(!world.Visible[2].Carrying,"drop on attached");
            Action(ActionKind.TakeHook);
            Action(ActionKind.CancelHook);
            bus.Tick();
            Test(!world.Visible[2].Carrying,"cancel");
            bus.Emit(Riding);
            Test(!world.Active && world.Stops==1,"release before boarding");
            bus.Tick();
            Test(world.Visible[2].Seated,"ride after exit");
            bus.Emit(walking);
            bus.Tick();
            world.Fault=true;
            bus.Tick();
            bus.Tick();
            Test(!world.Active && bus.Count<Intent>()==2 && bus.Last<Intent>().Kind==ActionKind.ReturnHome,
                "controller loss cleans and requests home once");
            world.Fault=false;
            bus.Emit(Riding);
            bus.Emit(walking);
            bus.Tick();
            bus.Emit(new Reset(2,"scene unload"));
            Test(!world.Active && world.Starts==world.Stops && world.Visible.Count==0,"reset resources");
            bus.Emit(walking);
            world.Clear=_=>false;
            bus.Tick();
            Test(!world.Active && bus.Count<Intent>()==3,"collision on approval");
            world.Clear=_=>true;
            bus.Emit(Riding);
            bus.Emit(walking);
            bus.Tick();
            module.Dispose();
            Test(!world.Active && world.Visible.Count==0 && world.Starts==world.Stops,"plugin unload");
        }

        private static void RemoteTests()
        {
            var world=new Scene();
            var bus=new Bus();
            using var module=new WalkerModule(world);
            module.Bind(bus);
            var walking=Riding with { Player=1,Home=T1,Mode=Mode.Walking,Seat=-1,Position=default };
            bus.Emit(walking);
            var pose=new Pose(1,default,179,1,false);
            bus.Emit(new RemotePose(pose));
            bus.Tick(100);
            void Hook(ActionKind action,uint sequence,bool accepted=true) =>
                bus.Emit(new Decision(new Request(1,1,sequence,new Intent(action,T1)),accepted,""));
            Hook(ActionKind.TakeHook,1);
            bus.Emit(new RemotePose(pose with {Position=new Vec(1,0,0),Yaw=-179,Carrying=false}));
            bus.Tick(50);
            Test(module.TryGetHuman(1,out var rig) && rig.Carrying && MathF.Abs(rig.Pieces[0].Center.X-.5f)<.025f &&
                MathF.Abs(rig.Pieces[0].Rotation.Y)>.99f,"remote lerp and shortest yaw");
            Test(!world.Active && bus.Count<LocalPose>()==0 && bus.Count<CameraTarget>()==0 &&
                bus.Last<Hand>().World==rig.Hand,"remote visual only");
            bus.Emit(new RemotePose(pose with {Position=new Vec(float.NaN,0,0)}));
            bus.Tick(500);
            Test(Near(rig.Pieces[0].Center.X,1),"invalid pose ignored, stale idle");
            Test(rig.Carrying,"a late idle pose cannot reverse an approved pickup");
            bus.Emit(new RemotePose(pose with {Position=new Vec(20,0,0),SpeedMps=0}));
            bus.Tick();
            Test(Near(rig.Pieces[0].Center.X,20),"warp snap");
            bus.Tick(3100);
            Test(world.Visible.Count==0,"stale remote hidden");
            bus.Emit(new RemotePose(pose));
            bus.Tick();
            Test(world.Visible.ContainsKey(1),"remote visibility restored");
            Hook(ActionKind.CancelHook,2);
            bus.Emit(new RemotePose(pose with {Carrying=true}));
            bus.Tick();
            Test(!rig.Carrying,"a late carry pose cannot reverse a cancellation");
            Hook(ActionKind.TakeHook,3,false);
            bus.Tick();
            Test(!rig.Carrying,"a refused pickup cannot activate a stale carry pose");
            Hook(ActionKind.TakeHook,4);
            bus.Tick();
            Test(rig.Carrying,"remote pickup survives missing movement packets");
            bus.Emit(new WinchReadback(T1,3,true,3,0,false,false));
            bus.Emit(new RemotePose(pose with {Carrying=true}));
            bus.Tick();
            Test(!rig.Carrying,"attached readback clears remote carry even after a delayed pose");
            bus.Emit(View);
            bus.Emit(new SeatPose(T1,0,View.Position,default));
            bus.Emit(walking with {Mode=Mode.Driving,Seat=0});
            bus.Emit(new RemotePose(pose));
            bus.Tick();
            Test(rig.Seated && !world.Active,"late walk packet ignored");
            bus.Emit(View with {Truck=new Truck(T1.NetworkId,2)});
            bus.Tick();
            Test(!module.TryGetHuman(1,out _) && world.Visible.Count==0,"retire stale seat");
        }
    }
}
