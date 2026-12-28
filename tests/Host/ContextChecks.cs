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
        using var raw = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "HillCrew.json")));
        var controls = raw.RootElement.GetProperty("Controls");
        var expected = new CrewSettings().Controls;
        Check(controls.EnumerateObject().Count()==expected.Count &&
            expected.All(p=>controls.GetProperty(p.Key).GetString()==p.Value),
            "a fresh install lists every editable control with its current default");
        Check(stock.Controls.Count == 15 && stock.Controls["Use"] == "E" && stock.Controls["Menu"] == "Q" &&
            stock.Controls["PassengerBrake"]=="G" && stock.Controls["Grip"]=="Z" && stock.Controls["BedSit"]=="J" &&
            stock.Controls["Push"]=="H" && stock.Controls["Flashlight"]=="L" && stock.Controls["Map"]=="M" &&
            stock.Controls["Crouch"] == "C" && stock.Keys["Clip"] == "Ctrl+C" &&
            stock.Controls["View"] == "B" && stock.Controls["Sprint"] == "LeftShift" &&
            stock.Controls["Jump"] == "Space" && stock.Controls["Reel"] == "R" &&
            stock.Controls["Pay"] == "T" && stock.Controls["Cancel"] == "X",
            "the local action map matches the published walking and cabin controls");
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
            (LocalButton.Pay,"tKey"), (LocalButton.Cancel,"xKey"), (LocalButton.Crouch,"cKey"),
            (LocalButton.Push,"hKey"), (LocalButton.Flashlight,"lKey"), (LocalButton.Map,"mKey"),
            (LocalButton.Grip,"zKey"), (LocalButton.PassengerBrake,"gKey"), (LocalButton.BedSit,"jKey")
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
        var custom = CrewSettings.Parse("{\"Keys\":{\"Board\":\"e\"},\"Controls\":{\"Menu\":\"Z\",\"Grip\":\"U\"}}");
        buttons = new ContextInput(custom);
        Frame();
        Frame("eKey","zKey");
        Check(!buttons.Bound(LocalButton.Use) && buttons.Conflicts == "Use" &&
            !buttons.Press(LocalButton.Use) && buttons.Press(LocalButton.Menu) &&
            custom.Keys["Board"]=="e","a plain custom legacy key wins once without breaking other controls");
        var gripRemap = new ContextInput(CrewSettings.Parse("{\"Controls\":{\"Grip\":\"U\"}}"));
        gripRemap.Sample(true,_=>false);
        gripRemap.Sample(true,key=>key=="zKey");
        Check(!gripRemap.Down(LocalButton.Grip),"a custom grip leaves Z free");
        gripRemap.Sample(true,key=>key=="uKey");
        Check(gripRemap.Press(LocalButton.Grip),"a custom grip accepts a fresh U");
        var menuClaimsGrip=new ContextInput(CrewSettings.Parse("{\"Controls\":{\"Menu\":\"Z\"}}"));
        Check(!menuClaimsGrip.Bound(LocalButton.Grip) && menuClaimsGrip.Conflicts=="Grip" &&
            menuClaimsGrip.Bound(LocalButton.Menu),"an existing Z remap wins over the inherited grip");
        Expect<InvalidDataException>(()=>new ContextInput(CrewSettings.Parse(
            "{\"Controls\":{\"Menu\":\"Z\",\"Grip\":\"Z\"}}")));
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
        var customKeys=CrewSettings.Parse("{\"Controls\":{\"Crouch\":\"M\",\"Menu\":\"H\",\"Use\":\"L\"}}");
        buttons=new ContextInput(customKeys);
        Frame();
        Frame("hKey","mKey","lKey");
        Check(buttons.Press(LocalButton.Crouch) && buttons.Press(LocalButton.Use) &&
            buttons.Press(LocalButton.Menu) && !buttons.Bound(LocalButton.Map) &&
            !buttons.Bound(LocalButton.Flashlight) && !buttons.Bound(LocalButton.Push),
            "existing bindings retain priority over all three new defaults");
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
        Check(menu.Sector==WheelItem.Music,"lower diagonal is a distinct eighth sector");
        menu.Aim(0,0,WheelItem.Release);
        Check(menu.Sector==WheelItem.Release,"the explicit S shortcut retains Release");
        menu.Aim(0,0,WheelItem.Back);
        Check(menu.Sector==WheelItem.Back,"explicit direction takes priority over drift");
        Check(menu.Order.Count==8 && menu.Order.Distinct().Count()==8,"all eight actions have unique directions");
        for(int i=0;i<8;i++)
        {
            menu.Begin();
            menu.Aim(20*MathF.Sin(i*MathF.PI/4),20*MathF.Cos(i*MathF.PI/4),null);
            Check(menu.Sector==menu.Order[i],"wheel selection agrees with painted "+menu.Order[i]);
        }
        menu.Close(null);
        menu.Cycle(-1);
        Check(!menu.Open && menu.Index<0 && menu.Point==null && menu.Socket==null,"empty picker stays closed");
        PickerChecks();
        EmergencyChecks();
        FieldButtons();
    }

    private sealed class Panel : IVehicleActions
    {
        public int Started, Stopped;
        public bool Down;
        public bool CanPush { get; set; } = true;
        public string PushPrompt => "Push P2";
        public bool ReadyToRepair => false;
        public string RepairPrompt => "";
        public bool BeginRepair() => throw new Exception("Unexpected repair");
        public void CancelRepair() => throw new Exception("Unexpected cancellation");
        public Truck? IgnitionTruck { get; set; }
        public void HoldPush(bool down)
        {
            if(!down) Stopped++;
            if(!Down && down) Started++;
            Down=down;
        }
    }

    private static void FieldButtons()
    {
        var keys=new HashSet<string>();
        var panel=new Panel();
        using var session=new GameSession(new CrewSettings(),new GameWorld(),_=>true,keys.Contains,_=>{},
            bus=>bus.Register<IVehicleActions>(panel));
        Live.Set(session,"world",new World(null,1,true,true));
        Live.Call(session,"Begin",0L,1);
        var bus=session.Host.Bus;
        var cab=new Truck(1,1);
        var other=new Truck(2,1);
        var driver=new CrewState(1,Mode.Driving,cab,cab,0,default);
        var lamps=new List<LampAim>();
        bus.On<LampAim>(lamps.Add);
        bus.Emit(new TruckView(cab,1,default,0));
        bus.Emit(new TruckView(other,2,default,0));
        bus.Emit(driver);
        Live.Call(session,"Resume");
        long ms=0;
        void Frame(params string[] down)
        {
            keys.Clear();
            keys.UnionWith(down);
            Live.Set(session,"last",ms+=20);
            Live.Call(session,"BeforeFrame",true);
            Live.Call(session,"AfterFrame",true);
        }
        var camera=UnityEngine.Camera.main;
        try
        {
            camera.transform=new {position=new {x=0f,y=1.55f,z=0f},forward=new {x=0f,y=-3f,z=4f}};
            Frame(); Frame("lKey","hKey");
            Check(!panel.Down && lamps.Count==0 && session.PushHint=="","seated driver keeps the original controls");
            bus.Emit(driver with { Mode=Mode.Walking, Seat=-1 });
            Frame();
            Check(session.PushHint=="Hold H   Push P2","the active panel advertises an independent hold");
            Frame("hKey"); Frame("hKey"); Frame("hKey");
            Check(panel.Down && panel.Started==1,"holding contributes without duplicate press edges");
            panel.CanPush=false;
            Frame("hKey");
            panel.CanPush=true;
            Frame("hKey");
            Check(!panel.Down && panel.Stopped==1,"regaining contact cannot start a held shove");
            Frame(); Frame("hKey"); Frame("hKey","qKey"); Frame("hKey"); Frame("hKey");
            Check(!panel.Down && panel.Stopped==2 && !session.Picker.Open,"Q releases exactly one contribution");
            Frame(); Frame("hKey"); Frame("hKey","eKey");
            Check(panel.Stopped==3 && !panel.Down,"E preempts the shove for the current interaction");
            Frame(); Frame("hKey");
            Live.Call(session,"Pause",false);
            Frame("hKey");
            Live.Call(session,"Resume");
            Frame("hKey");
            Check(panel.Stopped==4 && !panel.Down,"focus loss stops a held panel and demands a fresh key");
            Frame(); Frame("lKey"); Frame("lKey");
            Check(lamps.Count==1 && lamps[0]==new LampAim(true,new Vec(0,-.6f,.8f)),
                "L turns on once and normalizes the actual camera ray");
            bus.Emit(new LampState(1,lamps[0],false));
            for(int i=0;i<9;i++) Frame("lKey");
            Check(lamps.Count==3 && session.FlashlightOn,"held L maintains aim at ten hertz without retoggling");
            Frame(); Frame("qKey"); Frame("qKey","lKey"); Frame("lKey"); Frame("lKey");
            Check(lamps.All(l=>l.On),"L held through Q cannot turn the light off");
            Frame(); Frame("lKey");
            Check(!lamps[^1].On,"a fresh L switches off immediately");
            bus.Emit(new LampState(1,lamps[^1],false));
            bus.Emit(new LampState(1,lamps[0],false));
            Check(!session.FlashlightOn,"a late on echo cannot undo a more recent off press");
            var starts=new List<IgnitionRequest>();
            bus.On<IgnitionRequest>(starts.Add);
            var truckEngine=new Il2Cpp.CarIgnition();
            bus.Track(other,truckEngine);
            void AimIgnition()
            {
                Frame(); Frame("qKey"); Frame("qKey","leftArrowKey","downArrowKey");
                Check(session.Picker.Sector==WheelItem.Ignition,"diagonal arrows hit the displayed ignition sector");
            }
            AimIgnition();
            Check(session.WheelPrompt.Contains("nearby"),"no default ignition on a distant home car");
            Frame();
            panel.IgnitionTruck=other;
            AimIgnition();
            Check(session.WheelPrompt.Contains("P2") && session.WheelPrompt.Contains("off"),
                "a physical panel offers the friend's actual engine status");
            panel.IgnitionTruck=cab;
            Frame();
            panel.IgnitionTruck=other;
            AimIgnition();
            truckEngine.IsEngineStarted=true;
            Frame();
            Check(starts.Count==0,"changed engine condition or target consumes no ignition press");
            AimIgnition();
            Check(session.WheelPrompt.Contains("running"),"a fresh wheel sees the updated engine status");
            Frame(); Frame();
            Check(starts.Count==1 && starts[0].Truck==other,"one request targets the displayed panel, never the parked home car");
            bus.Forget(other);
            bus.Emit(new TruckView(other,2,default,0));
            Frame(); Frame("hKey");
            bus.Emit(driver with { Mode=Mode.Riding, Current=other, Seat=1 });
            Frame(); Frame("hKey","lKey");
            Check(!panel.Down && panel.Stopped==5 && lamps[^1].On,"passenger aims independently and cannot keep pushing");
            Frame(); Frame("qKey"); Frame("qKey","wKey");
            Check(session.Picker.Sector==WheelItem.Winch && session.WheelPrompt.Contains("Step out"),
                "passenger cannot operate the parked car using the on-foot winch shortcut");
            Frame(); Frame();
            Check(!session.Picker.Open && !session.Paused,"blocked passenger choice returns to the seat");
            bus.Emit(driver); bus.Emit(driver);
            Check(!lamps[^1].On && lamps[^2].On,"boarding as driver stows the beam exactly once");
        }
        finally { camera.transform=null; }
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
