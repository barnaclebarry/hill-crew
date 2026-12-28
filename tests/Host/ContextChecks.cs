using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private static void ContextChecks()
    {
        var stock = CrewSettings.Read(AppContext.BaseDirectory);
        Check(stock.Controls.Count == 9 && stock.Controls["Use"] == "E" && stock.Controls["Menu"] == "Q" &&
            stock.Controls["Crouch"] == "C" && stock.Keys["Clip"] == "Ctrl+C" &&
            stock.Controls["View"] == "B" && stock.Controls["Sprint"] == "LeftShift" &&
            stock.Controls["Jump"] == "Space" && stock.Controls["Reel"] == "R" &&
            stock.Controls["Pay"] == "T" && stock.Controls["Cancel"] == "X",
            "the shipped Controls map avoids the stock reset and feedback buttons");
        var older = CrewSettings.Parse("{\"Keys\":{\"Board\":\"Ctrl+J\",\"Exit\":\"Ctrl+E\"}}");
        Check(older.Controls.OrderBy(x=>x.Key).SequenceEqual(stock.Controls.OrderBy(x=>x.Key)) &&
            older.Keys.SequenceEqual(stock.Keys),"a v0.3 file without Controls receives all new bindings");
        var buttons = new ContextInput(older);
        var pressed = new HashSet<string>();
        void Frame(params string[] names)
        {
            pressed.Clear();
            foreach (var name in names) pressed.Add(name);
            buttons.Sample(true,pressed.Contains);
        }
        foreach (var (key,field) in new[]
        {
            (LocalButton.Use,"eKey"), (LocalButton.Menu,"qKey"), (LocalButton.View,"bKey"),
            (LocalButton.Sprint,"leftShiftKey"), (LocalButton.Jump,"spaceKey"), (LocalButton.Reel,"rKey"),
            (LocalButton.Pay,"tKey"), (LocalButton.Cancel,"xKey"), (LocalButton.Crouch,"cKey")
        })
        {
            buttons.Reset();
            Frame(field);
            Check(!buttons.Down(key) && !buttons.Press(key),key+" held on load suppressed");
            Frame();
            Frame(field);
            Check(buttons.Press(key) && buttons.Down(key) && !buttons.Release(key),key+" pressed once");
            Frame(field);
            Check(!buttons.Press(key) && buttons.Down(key),key+" stays down without repeating");
            Frame();
            Check(buttons.Release(key) && !buttons.Down(key),key+" released once");
            Frame("rightCtrlKey",field);
            Frame(field);
            Check(!buttons.Down(key),key+" was a legacy shortcut and stays inhibited after Ctrl release");
            Frame();
            Frame(field);
            buttons.Sample(false,_=>throw new Exception("read a background key"));
            Frame(field);
            Check(!buttons.Down(key) && !buttons.Release(key),key+" cannot restart on focus regain");
        }
        Frame();
        Frame("rKey","leftShiftKey","spaceKey");
        Check(buttons.Down(LocalButton.Sprint) && buttons.Press(LocalButton.Jump) &&
            buttons.Down(LocalButton.Reel),"independent simultaneous controls");
        Frame("leftCtrlKey","rKey");
        Check(buttons.Release(LocalButton.Reel),"switching to a legacy shortcut releases motor input");
        var custom = CrewSettings.Parse("{\"Keys\":{\"Board\":\"e\"},\"Controls\":{\"Menu\":\"Z\"}}");
        buttons = new ContextInput(custom);
        Frame();
        Frame("eKey","zKey");
        Check(!buttons.Bound(LocalButton.Use) && buttons.Conflicts == "Use" &&
            !buttons.Press(LocalButton.Use) && buttons.Press(LocalButton.Menu) &&
            custom.Keys["Board"]=="e","a plain custom legacy key wins once without breaking other controls");
        buttons = new ContextInput(CrewSettings.Parse("{\"Controls\":{\"Menu\":\"C\"}}"));
        Frame();
        Frame("cKey");
        Check(buttons.Press(LocalButton.Menu) && !buttons.Bound(LocalButton.Crouch) &&
            buttons.Conflicts=="Crouch","an older remap keeps plain C and hints that crouch needs a new key");
        buttons = new ContextInput(CrewSettings.Parse("{\"Controls\":{\"Crouch\":\"Z\"}}"));
        Frame();
        Frame("cKey");
        Check(!buttons.Down(LocalButton.Crouch),"remapping crouch frees C");
        Frame("zKey");
        Check(buttons.Press(LocalButton.Crouch),"remapped crouch toggles on a single fresh press");
        Expect<InvalidDataException>(()=>new ContextInput(CrewSettings.Parse(
            "{\"Controls\":{\"Menu\":\"C\",\"Crouch\":\"C\"}}")));
        foreach (var bad in new[]{"null","{\"View\":\"Shift\"}","{\"Use\":\"Ctrl+E\"}",
            "{\"Jump\":\"T\"}","{\"Use\":\"unknown\"}","{\"Strafe\":\"Z\"}","{\"Use\":null}"})
            Expect<InvalidDataException>(()=>new ContextInput(CrewSettings.Parse("{\"Controls\":"+bad+"}")));
        Check(true,"malformed and duplicate controls cannot silently hijack actions");

        var a = new Intent(ActionKind.Board,new Truck(2,4),1,new Target(0,TargetKind.None,new Vec(1,0,.4f)));
        var b = new Intent(ActionKind.TakeHook,new Truck(3,6),0,new Target(1,TargetKind.None,new Vec(0,0,1.4f)));
        var options = new[]{a,b};
        var ahead = new Vec(0,0,1);
        Intent? Aim(Vec forward, Func<Intent,bool> test=null) =>
            InteractionTarget.Pick(options,default,forward,default,true,test);
        Check(Aim(ahead)==b && Aim(new Vec(1,0,0))==a,"aim selects between a reachable door and winch");
        Check(Aim(ahead,i=>i!=b)==a && Aim(ahead,_=>false)==null,"occlusion is checked before offering an action");
        Check(Aim(new Vec(0,0,-1))==null,"a door behind the camera is not actionable");
        Check(InteractionTarget.Pick(options,default,default,default,false)==a,"no camera uses nearest valid item");
        Check(InteractionTarget.Pick(new[]{b with { Target=b.Target with { World=new Vec(float.NaN,0,0) } }},
            default,ahead,default,true)==null,"reject a non-finite target");
        Check(InteractionTarget.Same(b,b with { Target=b.Target with {World=new Vec(.05f,0,1.4f)} }),
            "small native movement retains an offer");
        foreach (var changed in new[]{b with { Truck=new Truck(3,7) },b with { Target=b.Target with { Socket=2 }},
            b with { Target=b.Target with {World=new Vec(.3f,0,1.4f)} },b with { Target=b.Target with { ObjectId=7 }},
            b with { Kind=ActionKind.Board },b with { Ref=1 },b with { Seat=1 },b with { Cable=3 }})
            Check(!InteractionTarget.Same(b,changed),"never redirect the displayed action on a changed identity");
        var menu=new PickerMenu();
        menu.Begin();
        Check(menu.Open && menu.Sector==WheelItem.Neutral && menu.Index<0,"tap Q has no default action");
        menu.Aim(3,2,null);
        Check(menu.Sector==WheelItem.Neutral,"small mouse shake has a dead zone");
        menu.Aim(0,8,null);
        Check(menu.Sector==WheelItem.Winch,"up deliberately selects Winch");
        menu.Aim(-3,-10,null);
        Check(menu.Sector==WheelItem.Neutral,"returning to center cancels the mouse selection");
        menu.Aim(0,0,WheelItem.Winch);
        menu.Aim(1,-1,null);
        Check(menu.Sector==WheelItem.Winch,"small mouse shake cannot undo an explicit key direction");
        menu.Aim(float.NaN,17,null);
        Check(menu.Sector==WheelItem.Neutral,"a bad delta cannot carry an old selection into release");
        menu.Aim(22,0,null);
        Check(menu.Sector==WheelItem.Tools,"right opens Tools");
        menu.Aim(0,-46,null);
        Check(menu.Sector==WheelItem.Release,"down selects Release");
        menu.Aim(0,0,WheelItem.Back);
        Check(menu.Sector==WheelItem.Back,"explicit direction takes priority over drift");
        menu.Close(null);
        menu.Cycle(-1);
        Check(!menu.Open && menu.Index<0 && menu.Point==null && menu.Socket==null,"empty picker stays closed");
        PickerChecks();
        EmergencyChecks();
    }

    private static void EmergencyChecks()
    {
        var settings=CrewSettings.Parse("{\"Controls\":{\"Use\":\"Z\"}}");
        bool held=false;
        using var session=new GameSession(settings,new GameWorld(),_=>true,key=>held && key=="zKey",_=>{});
        Live.Set(session,"world",new World(null,1,true,true));
        Live.Call(session,"Begin",0L,1);
        var bus=session.Host.Bus;
        var cab=new Truck(1,1);
        var driver=new CrewState(1,Mode.Driving,cab,cab,0,default);
        bus.Emit(new TruckView(cab,1,default,0));
        bus.Emit(driver);
        bus.Emit(new ExitCheck(cab,0,false,default));
        var original=new Vec(0,.1f,-2);
        Vec? preview=original;
        int attempts=0;
        session.PreviewEmergencyExit=()=>preview;
        session.TryEmergencyExit=()=>++attempts==1;
        Live.Call(session,"Resume");
        long now=0;
        void Step(int ms,bool pressed)
        {
            held=pressed;
            now+=ms;
            Live.Set(session,"last",now);
            Live.Call(session,"BeforeFrame",true);
            Live.Call(session,"AfterFrame",true);
        }
        Step(20,false);
        Check(session.EmergencySpot==original && session.UsePrompt=="Hold Z for safe exit",
            "blocked driver sees the actual alternate point and remapped Use");
        Step(20,true);
        Step(500,true);
        Check(session.ExitPrompt.EndsWith("50%") && attempts==0,"half a hold previews progress only");
        Step(499,true);
        Step(20,false);
        Check(attempts==0,"release just short of one second cancels the fallback");
        Step(20,true);
        Step(500,true);
        preview=original with { X=.21f };
        Step(500,true);
        preview=original;
        Step(1500,true);
        Check(attempts==0,"a changed point cannot inherit an old press, even if it comes back");
        Step(20,false);
        Step(20,true);
        Step(550,true);
        Live.Call(session,"Pause",false);
        Step(20,true);
        Live.Call(session,"Resume");
        Step(1500,true);
        Check(attempts==0,"holding through loss and return of gameplay focus stays cancelled");
        Step(20,false);
        Step(20,true);
        Step(999,true);
        Check(attempts==0,"no early exit");
        Step(1,true);
        Step(1500,true);
        Check(attempts==1,"a full hold requests one fresh physical exit check");
        Step(250,false);
        Step(20,true);
        Step(1000,true);
        Step(1000,true);
        Check(attempts==2,"a failed final recheck waits for a new press");
        Step(20,false);
        Step(20,true);
        preview=null;
        Step(1000,true);
        Check(attempts==2 && session.ExitPrompt.Contains("recover"),"no fallback at a wholly blocked truck");
        preview=new Vec(float.NaN,0,0);
        Check(!session.EmergencySpot.HasValue,"reject nonfinite exit previews");
        preview=original;
        Step(20,false);
        Step(20,true);
        Step(490,true);
        bus.Emit(new CrewState(1,Mode.Walking,cab,cab,-1,original));
        bus.Emit(driver);
        bus.Emit(new ExitCheck(cab,0,false,default));
        Step(1100,true);
        Check(attempts==2,"a state change cancels an unfinished hold even on the same truck");
        bus.Emit(new ExitCheck(cab,0,true,original));
        Step(20,false);
        Check(!session.EmergencySpot.HasValue && session.UsePrompt=="Z   get out",
            "a normal exit takes precedence over an old emergency preview");
        var other=new Truck(2,1);
        bus.Emit(new TruckView(other,2,default,0));
        bus.Emit(driver with {Player=2,Current=other,Home=other});
        bus.Emit(driver with {Mode=Mode.Riding,Current=other,Seat=1});
        bus.Emit(new ExitCheck(other,1,false,default));
        Step(20,false);
        Step(20,true);
        Step(500,true);
        session.Picker.Begin();
        Step(600,true);
        Check(!session.Picker.Open && attempts==2,"a submenu cancels the passenger hold");
        Step(20,false);
        Step(20,true);
        Step(1000,true);
        Check(attempts==3,"the occupied passenger seat uses the same deliberate hold");
        Step(20,false);
        Step(20,true);
        Step(500,true);
        bus.Emit(new TruckLost(other));
        Step(600,true);
        Check(!session.EmergencySpot.HasValue && attempts==3,"a disappearing occupied truck cannot use its old preview");
    }
}
