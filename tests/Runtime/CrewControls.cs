using System.Linq;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

internal static partial class Program
{
    private sealed class AimTransform : Transform
    {
        public Vector3 forward = new(0,0,1);
    }

    private static void Plain(Button button)
    {
        button.isPressed = true;
        Frame();
        button.isPressed = false;
        Frame(); Frame();
    }

    private static void ClipByMenu()
    {
        var winch=Local.vehicleBase.winch;
        var anchor=winch.WorldAnchorPoints[0];
        var old=anchor.Position;
        var clips=winch.Clips;
        var releases=winch.Releases;
        void Settle() {for(int i=0;i<15;i++) {Frame();Sample(Local);} }
        try
        {
            anchor.Position=new Vector3(-8,1,.5f);
            Settle();
            Plain(K.qKey);
            Plain(K.eKey);
            Assert(Session.Picker.Point is { Ref:1 } selected && selected.Target.World.X==-8,
                "Q can display a stock anchor well beyond hand reach");
            K.eKey.isPressed=true;
            Settle();
            K.eKey.isPressed=false;
            Settle();
            Assert(!Session.Picker.Open && winch.Clips==clips+1 && winch.WinchIsAttached &&
                !Session.Host.Module<HookModule>().Carrying,"one held E commits one native manual clip with no hand carry");
            Plain(K.xKey);
            Settle();
            Assert(!winch.WinchIsAttached && winch.Releases==releases+1,"plain X detaches once through native input");
        }
        finally { anchor.Position=old; }
    }

    private static void CrewControls()
    {
        var seat = Session.Host.Module<SeatModule>();
        var hooks = Session.Host.Module<HookModule>();
        var winch = Local.vehicleBase.winch;
        var picker = Session.Picker;
        void Settle(int n=12) { for(int i=0; i<n; i++) {Frame();Sample(Local);} }
        Settle();
        Assert(Session.Offered?.Kind==ActionKind.Exit && Session.UsePrompt=="E   get out",
            "the driving HUD and resolved default Use action agree");
        Plain(K.qKey);
        Assert(!picker.Open && !seat.SuppressDriving,"driver Q stays with the game");
        K.eKey.isPressed=true;
        Settle(15);
        Assert(seat.SuppressDriving && Session.FirstPerson && !hooks.Carrying,
            "holding plain E exits once into first person without picking up a hook");
        K.eKey.isPressed=false;
        Frame();
        Plain(K.bKey);
        Assert(!Session.FirstPerson && seat.SuppressDriving,"B toggles the local follow camera on foot");
        Plain(K.bKey);
        Assert(Session.FirstPerson,"second B restores the eye view");
        K.qKey.isPressed=true;
        Frame();
        Assert(picker.Page==PickerPage.Radial && picker.Sector==WheelItem.Winch &&
            GUI.Text.Any(x=>x.Contains("WINCH")) && GUI.Text.Any(x=>x.Contains("TOOLS")),
            "the held Q wheel renders both winch and tools");
        K.dKey.isPressed=true;
        Frame();
        Assert(picker.Sector==WheelItem.Tools,"a direction after Q selects Tools");
        K.dKey.isPressed=false;
        K.xKey.isPressed=true;
        Frame();
        K.qKey.isPressed=K.xKey.isPressed=false;
        Settle();
        Assert(!picker.Open && !hooks.PortableUiActive && winch.Clips==0,
            "cancel before releasing Q opens no native screen and sends no clip");
        Plain(K.qKey);
        Assert(picker.Page==PickerPage.Sockets && picker.Socket?.Index==1 &&
            !Session.Offered.HasValue,
            "tapping Q offers the actual mounted socket and hides the physical prompt");
        Plain(K.eKey);
        Assert(picker.Page==PickerPage.Points && picker.Point?.Target.Kind==TargetKind.Tree &&
            hooks.SelectedSocket?.Index==1,"E selects the displayed truck and lists its stock endpoints");
        Plain(K.tabKey);
        Assert(picker.Point.HasValue && winch.Clips==0,"cycling the endpoint cannot activate it");
        Application.isFocused=false;
        Frame();
        K.eKey.isPressed=true;
        Application.isFocused=true;
        Settle();
        Assert(!picker.Open && !hooks.SelectedSocket.HasValue && !hooks.Carrying && winch.Clips==0 &&
            seat.SuppressDriving,"focus loss cancels the selected truck and inhibits held E on return");
        K.eKey.isPressed=false;
        Frame();
        Plain(K.qKey);
        Plain(K.eKey);
        Plain(K.qKey);
        Assert(!picker.Open && !hooks.SelectedSocket.HasValue && winch.Clips==0,
            "pressing Q again backs out without attaching or reopening on release");

        var socket = winch.CarWinchPoints[0];
        var position = socket.position;
        socket.position = new Vector3(-9,.92f,.42f);
        Settle();
        Assert(Session.Offered?.Kind==ActionKind.Board && Session.UsePrompt.Contains("drive"),
            "a nearby free driver door offers E to board");
        Plain(K.eKey);
        Settle();
        Assert(!seat.SuppressDriving && !Session.FirstPerson && !hooks.Carrying,"plain E boards the offered seat");
        socket.position=position;
        Plain(K.eKey);
        Settle();
        Assert(Session.FirstPerson,"each exit defaults to first person");
        var original=Camera.main.transform;
        Camera.main.transform=new AimTransform { position=new Vector3(position.x,position.y,position.z-.3f) };
        try
        {
            Settle();
            Assert(Session.Offered?.Kind==ActionKind.TakeHook && Session.UsePrompt.Contains("take P1 hook 1"),
                "E is resolved to the aimed nearby socket instead of the closest door");
            socket.position=new Vector3(-9,.92f,.42f);
            Plain(K.eKey);
            Assert(!hooks.Carrying && seat.SuppressDriving,"a disappearing hook cannot redirect E to another action");
            socket.position=position;
            Settle();
            Plain(K.eKey);
            Settle();
            Assert(hooks.Carrying && hooks.Preview.HasValue,"E picks up exactly the shown hook");
            Plain(K.xKey);
            Settle();
            Assert(!hooks.Carrying && !hooks.Awaiting && winch.Clips==0,"X drops the hook without attaching");
        }
        finally { Camera.main.transform=original; socket.position=position; }
        Tap(K.homeKey);
        Settle();
        Assert(!seat.SuppressDriving && !picker.Open && winch.Clips==0,"all controls return to driving with no latent clip");
    }
}
