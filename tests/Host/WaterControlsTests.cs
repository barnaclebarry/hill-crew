using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private static void WaterControlsTests()
    {
        var keys=new HashSet<string>();
        var panel=new Panel();
        using var session=new GameSession(new CrewSettings(),new GameWorld(),_=>true,keys.Contains,_=>{},
            bus=>bus.Register<IVehicleActions>(panel));
        Live.Set(session,"world",new World(null,1,true,true));
        Live.Call(session,"Begin",0L,1);
        var bus=session.Host.Bus;
        var walker=session.Host.Module<WalkerModule>();
        var cab=new Truck(1,1);
        var other=new Truck(2,1);
        var me=new CrewState(1,Mode.Walking,cab,cab,-1,default);
        var changes=new List<ViewInput>();
        var actions=new List<Input>();
        var rendered=new List<RenderView>();
        int toggles=0;
        bus.On<CrouchToggle>(_=>toggles++);
        bus.On<ViewInput>(changes.Add);
        bus.On<Input>(actions.Add);
        bus.On<RenderView>(rendered.Add);
        bus.Emit(new TruckView(cab,1,default,0));
        bus.Emit(new TruckView(other,2,default,0));
        bus.Emit(me);
        Live.Call(session,"Resume");
        session.MotorBound=true;
        long ms=0;
        void Frame(params string[] down)
        {
            keys.Clear();
            keys.UnionWith(down);
            Live.Set(session,"last",ms+=20);
            Live.Call(session,"BeforeFrame",true);
            Live.Call(session,"AfterFrame",true);
            session.RenderCamera();
        }
        (bool Sprint,bool Jump) Modifiers() => ((bool,bool))Live.Get(walker,"modifiers");
        void Wet(WaterMotion motion,float surface,bool crouch=false,int player=1) =>
            bus.Emit(new LocalPose(new Pose(player,default,0,0,false)
                {Water=motion,SurfaceY=surface,Crouched=crouch}));
        Frame();
        Frame("hKey","leftShiftKey");
        Check(panel.Down && Modifiers().Sprint,"land controls work before crossing the bank");
        Wet(WaterMotion.Wading,.35f,true);
        Frame("hKey","leftShiftKey");
        Check(!session.Swimming && session.Crouched && rendered[^1].Waterline==.35f && session.SwimHint=="",
            "wading passes the measured plane with the accepted crouch");
        Wet(WaterMotion.Swimming,1.35f);
        Check(!panel.Down && panel.Stopped==1,"entering deep water ends a held shove immediately");
        bus.Emit(new StanceChanged(1,true));
        Wet(WaterMotion.Dry,0,true,2);
        Frame("cKey","hKey","leftShiftKey","spaceKey","bKey","rKey");
        var deep=new[]{"cKey","hKey","leftShiftKey","spaceKey","bKey","rKey"};
        Frame(deep);
        Check(session.Swimming && !session.Crouched && toggles==0 && !panel.Down && Modifiers()==(false,true),
            "deep water suppresses crouch, push and sprint but preserves jump for an actual shelf");
        Check(rendered[^1].Waterline==1.35f && !rendered[^1].Crouched &&
            session.SwimHint=="WASD swim" && changes.Count(v=>v.Toggle)==1,
            "camera follows the local surface and B works without an unverified climb prompt");
        Wet(WaterMotion.Wading,.7f);
        Frame(deep);
        Check(!session.Swimming && !Modifiers().Sprint && !panel.Down && toggles==0,
            "held ground controls stay consumed after leaving deep water");
        Frame();
        Check(actions.Where(x=>x.Kind==ActionKind.ReelIn).Select(x=>x.Held).SequenceEqual(new[]{true,false}),
            "a continuous lever across the waterline gives one down and one release");
        Frame("leftShiftKey","cKey","hKey");
        Check(Modifiers().Sprint && toggles==1 && panel.Down,"a fresh press works on solid footing");
        Frame();
        for(int i=0;i<4;i++)
        {
            Wet(WaterMotion.Swimming,1.35f);
            Frame("qKey");
            Frame("qKey","dKey");
            Frame();
            Check(!session.Picker.Open && !actions.Any(x=>x.Kind==ActionKind.Plant),
                "Q tools never opens a ground placement in deep water");
            Wet(WaterMotion.Dry,9);
            Frame();
            Check(rendered[^1].Waterline==null && !session.Swimming,
                "dry land clears each measured plane despite an old height");
        }
        Wet(WaterMotion.Swimming,float.NaN);
        Frame();
        Check(session.Swimming && rendered[^1].Waterline==null,"invalid surface height never reaches the camera");
        bus.Emit(me with {Mode=Mode.Riding,Current=other,Seat=1});
        Wet(WaterMotion.Swimming,1.35f);
        Frame();
        Check(!session.Swimming && session.SwimHint=="" && rendered[^1].Waterline==null,
            "boarding retires swimmer controls and ignores late local poses");
        bus.Emit(me);
        Frame();
        Check(!session.Swimming && rendered[^1].Waterline==null,"a fresh exit cannot inherit the old waterline");
    }
}
