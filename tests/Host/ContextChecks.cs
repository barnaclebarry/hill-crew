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
    }
}
