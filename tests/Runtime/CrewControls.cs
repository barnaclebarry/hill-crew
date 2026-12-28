using System.Linq;
using HillCrew.Foot;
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

    private static void ChooseWinch()
    {
        K.qKey.isPressed=true;
        Frame();
        K.wKey.isPressed=true;
        Frame();
        K.wKey.isPressed=K.qKey.isPressed=false;
        Frame(); Frame();
    }

    private static void SeatedWheel(SeatModule seat)
    {
        // Both stock Q routes keep Driving current and active underneath the
        // wheel, then put the native tool or winch selection page on top.
        int toggles = 0;
        using var watch = Session.Host.Bus.On<ViewInput>(v => { if (v.Toggle) ++toggles; });
        bool Seated() => !seat.SuppressDriving && !Session.Picker.Open && toggles == 0 &&
            GameInput.CurrentMap == GameInput.Map.Driving && GameInput.IsMapActive(GameInput.Map.Driving);
        void Cover(GameInput.Map top)
        {
            GameInput.Overlay = new[] { top, GameInput.Map.Driving };
            K.eKey.isPressed = K.bKey.isPressed = true;
            Frame();
            Assert(Session.Paused && Session.InputMap() == top.ToString() && Seated(),
                $"stock {top} takes priority over seated E and B");
        }
        try
        {
            K.qKey.isPressed = true;
            Cover(GameInput.Map.RadialMenuNavigation);
            K.eKey.isPressed = K.bKey.isPressed = false;
            Frame();
            Cover(GameInput.Map.UIWithCameraZoomOrbitAndMouse);
            K.qKey.isPressed = false;
            Frame();
            Assert(Session.Paused && Seated(), "releasing Q leaves the stock selection page in control");
            GameInput.Overlay = null;
            Frame(); Frame();
            Assert(!Session.Paused && Seated(), "E and B held through menu close cannot exit or toggle the view");
            K.eKey.isPressed = K.bKey.isPressed = false;
            Frame();
            Plain(K.bKey);
            Assert(toggles == 1 && !seat.SuppressDriving, "a fresh B after menu close toggles the seated view once");
        }
        finally { GameInput.Overlay = null; K.qKey.isPressed = K.eKey.isPressed = K.bKey.isPressed = false; }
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
            ChooseWinch();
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
        var forest=Enumerable.Range(0,90).Select(n=>new Intent(ActionKind.Clip,new Truck(1,1),
            Target:new Target(2,TargetKind.Tree,new Vec(n,0,0)))).ToList();
        var truck=forest[0] with {Target=new Target(2,TargetKind.Vehicle,new Vec(4,0,0))
            { Destination=new Truck(2,1), DestinationSocket=3 }};
        forest.Add(truck);
        var sorted=new System.Collections.Generic.List<Intent>();
        GameSession.PrioritizeRings(forest,new[]{forest[70]},new(),sorted);
        Assert(sorted[0]==forest[70] && sorted[1]==truck && sorted.Distinct().Count()==forest.Count &&
            forest[^1]==truck, "usable offers and truck sockets precede background trees without changing stock order");
        var seat = Session.Host.Module<SeatModule>();
        var hooks = Session.Host.Module<HookModule>();
        var winch = Local.vehicleBase.winch;
        var picker = Session.Picker;
        int toggles=0, legacyClips=0;
        using var stanceWatch=Session.Host.Bus.On<CrouchToggle>(_=>++toggles);
        using var clipWatch=Session.Host.Bus.On<Input>(i=>{if(i.Kind==ActionKind.Clip && i.Held) ++legacyClips;});
        void Settle(int n=12) { for(int i=0; i<n; i++) {Frame();Sample(Local);} }
        Settle();
        Assert(Session.Offered?.Kind==ActionKind.Exit && Session.UsePrompt=="E   get out",
            "the driving HUD and resolved default Use action agree");
        // On focus return Unity can expose a reset keyboard for one update
        // before a held key becomes readable. That reset isn't a key release.
        Application.isFocused=false;
        Frame();
        Application.isFocused=true;
        K.enabled=false;
        Frame();
        bool waiting=Session.Paused;
        K.enabled=K.eKey.isPressed=true;
        Settle(4);
        Assert(!seat.SuppressDriving,"a disabled keyboard at focus return cannot arm a held E exit");
        Assert(waiting && !Session.Paused,"resume only when the current keyboard is enabled");
        K.eKey.isPressed=false;
        Frame();
        Plain(K.qKey);
        Assert(!picker.Open && !seat.SuppressDriving,"driver Q stays with the game");
        Plain(K.cKey);
        Assert(toggles==0 && !Session.Crouched,"seated C cannot request a crouch");
        SeatedWheel(seat);
        K.eKey.isPressed=true;
        Settle(15);
        Assert(seat.SuppressDriving && Session.FirstPerson && !hooks.Carrying,
            "a fresh E after menu close exits once into first person without picking up a hook");
        Assert(!Session.Lines().Any(s=>s.Contains("Brake confirmed after")),
            "a clean exit keeps brake sampling details off the player's display");
        Session.Host.Bus.Report("Seats","Park before boarding.");
        Session.Host.Bus.Report("Seats","Brake confirmed after 40 ms, speed=0.003 m/s.");
        Assert(Session.Lines().Contains("Park before boarding.") &&
            !Session.Lines().Any(s=>s.Contains("Brake confirmed after")),
            "brake telemetry cannot replace an actionable boarding message");
        K.eKey.isPressed=false;
        Frame();
        var walker=Session.Host.Module<WalkerModule>();
        K.added=false;
        Frame();
        waiting=Session.Paused;
        K.added=K.leftShiftKey.isPressed=K.spaceKey.isPressed=K.bKey.isPressed=true;
        Pose observed=default;
        using (Session.Host.Bus.On<LocalPose>(p=>observed=p.Value))
        {
            K.wKey.isPressed=true;
            Frame();
            Assert(waiting && !Session.Paused && Session.FirstPerson && walker.Grounded &&
                observed.SpeedMps is > 2 and < 2.3f,"a reconnected keyboard cannot start a held sprint, jump or view toggle");
            K.wKey.isPressed=false;
            K.sKey.isPressed=true;
            Frame();
            K.sKey.isPressed=K.leftShiftKey.isPressed=K.spaceKey.isPressed=K.bKey.isPressed=false;
            Frame();
        }
        K.spaceKey.wasPressedThisFrame=true;
        Frame();
        K.spaceKey.wasPressedThisFrame=false;
        Assert(!walker.Grounded,"a fresh Space tap between updates starts a jump after reconnect");
        Settle(36);
        Assert(walker.Grounded,"one tap lands without another jump");
        K.leftCtrlKey.isPressed=K.cKey.isPressed=true;
        Frame();
        K.leftCtrlKey.isPressed=false;
        Frame();
        K.cKey.isPressed=false;
        Frame();
        Assert(legacyClips==1 && toggles==0,"Ctrl+C remains Clip even if Ctrl comes up first");
        K.cKey.isPressed=true;
        Settle(4);
        K.cKey.isPressed=false;
        Frame();
        Assert(toggles==1,"a long C press emits one crouch request");
        Plain(K.cKey);
        Assert(toggles==2,"a new C press can ask to stand");
        Application.isFocused=false;
        Frame();
        K.cKey.isPressed=Application.isFocused=true;
        Settle(4);
        K.cKey.isPressed=false;
        Frame();
        Assert(toggles==2,"a held C cannot rearm across focus loss");
        var crew=Session.Host.Bus;
        var mine=crew.Current.Me;
        var low=new Intent(ActionKind.TakeHook,default,Target:new Target(1,TargetKind.None,new Vec(0,1.06f,1)));
        var high=low with {Target=new Target(2,TargetKind.None,new Vec(0,1.55f,1))};
        Intent? Aim() => InteractionTarget.Pick(new[]{high,low},Session.InteractionEye(default),new Vec(0,0,1),default,true);
        crew.Emit(new StanceChanged(mine,true));
        crew.Emit(new StanceChanged(mine+1,false));
        Assert(Session.Crouched && Aim()==low,"only the local accepted crouch lowers physical hook aim");
        crew.Emit(new StanceChanged(mine,false));
        Assert(!Session.Crouched && Aim()==high,"accepted standing restores the higher interaction ray");
        Plain(K.bKey);
        Assert(!Session.FirstPerson && seat.SuppressDriving,"B toggles the local follow camera on foot");
        Plain(K.bKey);
        Assert(Session.FirstPerson,"second B restores the eye view");
        Plain(K.qKey);
        Assert(!picker.Open && !hooks.SelectedSocket.HasValue && Session.FirstPerson,
            "tap Q at rest cancels without opening a hidden list");
        K.wKey.isPressed=true;
        K.qKey.isPressed=true;
        Settle(4);
        K.qKey.isPressed=false;
        Frame();
        Assert(!picker.Open && !hooks.PortableUiActive,"holding W before Q is movement, not a Winch choice");
        K.wKey.isPressed=false;
        K.qKey.isPressed=true;
        Frame();
        Assert(picker.Page==PickerPage.Radial && picker.Sector==WheelItem.Neutral &&
            GUI.Text.Any(x=>x.Contains("WINCH")) && GUI.Text.Any(x=>x.Contains("TOOLS")),
            "the held Q wheel renders both winch and tools");
        Plain(K.cKey);
        Assert(toggles==2 && picker.Page==PickerPage.Radial,"Q owns the visible wheel through a C press");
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
        ChooseWinch();
        Assert(picker.Page==PickerPage.Sockets && picker.Socket?.Index==1 &&
            !Session.Offered.HasValue,
            "choosing Winch offers the actual mounted socket and hides the physical prompt");
        Plain(K.eKey);
        Assert(picker.Page==PickerPage.Points && picker.Point?.Target.Kind==TargetKind.World &&
            hooks.SelectedSocket?.Index==1,"E selects the displayed truck and lists the stock collider endpoint");
        Plain(K.cKey);
        Assert(toggles==2 && picker.Page==PickerPage.Points,"a list never toggles crouch");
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
        ChooseWinch();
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
        var cab=Session.Offered.Value.Truck;
        Assert(Session.SeatStatus(cab)=="Driver P1 away   /   Passenger empty" &&
            GUI.Text.Any(t=>t=="Driver P1 away"),"driver door distinguishes its away owner from a vacant passenger seat");
        Plain(K.eKey);
        Settle();
        Assert(!seat.SuppressDriving && !Session.FirstPerson && !hooks.Carrying,"plain E boards the offered seat");
        Assert(Session.SeatStatus(cab)=="Driver P1   /   Passenger empty" &&
            !GUI.Text.Any(t=>t=="Driver P1 away"),"boarding removes the away marker without losing the seat labels");
        socket.position=position;
        Plain(K.eKey);
        Settle();
        Assert(Session.FirstPerson,"each exit defaults to first person");
        var original=Camera.main.transform;
        var aim=Camera.main.Marker;
        Camera.main.transform=new AimTransform { position=new Vector3(position.x,position.y,position.z-.3f) };
        try
        {
            Settle();
            Assert(Session.Offered?.Kind==ActionKind.TakeHook && Session.UsePrompt.Contains("take P1 hook 1"),
                "E is resolved to the aimed nearby socket instead of the closest door");
            // In the live cabin approach the hand was within 1.1 m, but
            // the socket was over 80 degrees to the right of the camera.
            foreach (var hidden in new[]{new Vector3(1040,270,1),new Vector3(480,270,-1),
                new Vector3(480,1,1),new Vector3(float.NaN,270,1)})
            {
                Camera.main.Marker=hidden;
                Settle();
                Assert(Session.Offered?.Kind!=ActionKind.TakeHook,"a hook outside the drawn frame cannot take E");
            }
            // At 960 x 540 the ring needs 11.05 px of clearance on each edge.
            foreach (int inset in new[]{11,12})
                foreach (var point in new[]{new Vector3(inset,270,1),new Vector3(Screen.width-inset,270,1),
                    new Vector3(480,inset,1),new Vector3(480,Screen.height-inset,1)})
                {
                    Camera.main.Marker=point;
                    Settle();
                    Assert((Session.Offered?.Kind==ActionKind.TakeHook)==(inset==12),
                        $"E follows the ring boundary at {point.x},{point.y}");
                }
            Camera.main.Marker=aim;
            Settle();
            Assert(Session.FirstPerson && Session.Offered?.Kind==ActionKind.TakeHook,
                "turning back restores the visible E target");
            Plain(K.bKey);
            Settle();
            Assert(!Session.FirstPerson && Session.Offered?.Kind==ActionKind.TakeHook,
                "a visible socket also offers E in follow view");

            // Hide the previous offer on the exact press. Do not allow the
            // stale socket or redirect the same press to the nearby door.
            Camera.main.Marker=new Vector3(480,270,-1);
            Plain(K.eKey);
            Settle();
            Assert(seat.SuppressDriving && !hooks.Carrying && !hooks.Awaiting &&
                Session.Offered?.Kind!=ActionKind.TakeHook,"an offscreen E press cannot take a hook or board");

            // Q keeps its directional cue and keyboard selection behind the
            // camera. E confirms the menu item rather than the physical offer.
            ChooseWinch();
            Assert(picker.Page==PickerPage.Sockets && picker.Socket?.Index==1 && !Session.Offered.HasValue &&
                GUI.Text.Any(t=>t.Contains("behind")),"Q still labels a socket behind the player");
            Plain(K.eKey);
            Plain(K.tabKey);
            Assert(picker.Page==PickerPage.Points && picker.Point.HasValue && hooks.SelectedSocket?.Index==1 &&
                GUI.Text.Any(t=>t.Contains("behind")) && winch.Clips==0,
                "Q confirms the hidden socket and permits browsing its points");
            Plain(K.qKey);
            Camera.main.Marker=aim;
            Settle();
            Assert(!picker.Open && !Session.FirstPerson && Session.Offered?.Kind==ActionKind.TakeHook,
                "closing Q restores the onscreen follow-view offer");
            Plain(K.eKey);
            Settle();
            Assert(hooks.Carrying && hooks.Preview.HasValue,"follow-view E picks up the visible hook");
            Plain(K.qKey);
            Assert(!picker.Open && hooks.Carrying && hooks.Preview.HasValue && !hooks.SelectedSocket.HasValue,
                "neutral Q releases the wheel without losing the carried hook or opening its points");
            Plain(K.xKey);
            Settle();
            Plain(K.bKey);
            Settle();
            Assert(Session.FirstPerson && !hooks.Carrying && !hooks.Awaiting &&
                Session.Offered?.Kind==ActionKind.TakeHook,"X drops the hook and B restores the eye-view offer");
            socket.position=new Vector3(-9,.92f,.42f);
            Plain(K.eKey);
            Assert(!hooks.Carrying && seat.SuppressDriving,"a disappearing hook cannot redirect E to another action");
            socket.position=position;
            Settle();
            Plain(K.eKey);
            Settle();
            Assert(hooks.Carrying && hooks.Preview.HasValue,"E picks up exactly the shown hook");
            // A nearby truck can already have its own attached cable. Its
            // motor remains available but X must drop the loose hook first.
            var other = new Truck(20,1);
            var bus = Session.Host.Bus;
            bus.Emit(new TruckView(other,2,default,0));
            bus.Emit(new WinchReadback(other,7,true,5,0,false,false));
            Tap(K.f9Key);
            Assert(Session.Detailed && GUI.Text.Any(s => s.Contains("P2 cable")) &&
                GUI.Text.Any(s => s.Contains("Hold Q + W")) && GUI.Text.Any(s => s.Contains("R reel") && s.Contains("T pay out")) &&
                GUI.Text.Any(s => s.Contains("X drop hook")) && !GUI.Text.Any(s => s.Contains("detach")),
                "F9 offers X only to drop the carried hook when another cable is attached");
            Plain(K.xKey);
            Settle();
            Assert(!hooks.Carrying && !hooks.Awaiting && winch.Clips==0,"X drops the hook without attaching");
            Assert(GUI.Text.Any(s => s.Contains("X detach")) && !GUI.Text.Any(s => s.Contains("X drop hook")),
                "X becomes detach after the loose hook is dropped");
            Tap(K.f9Key);
            bus.Emit(new TruckLost(other));
            bus.Emit(new MemberLeft(2,other));
        }
        finally { Camera.main.Marker=aim; Camera.main.transform=original; socket.position=position; }
        K.wKey.isPressed=K.dKey.isPressed=true;
        Tap(K.homeKey);
        Settle();
        Assert(!seat.SuppressDriving && !picker.Open && winch.Clips==0,"all controls return to driving with no latent clip");
        var held=Sample(Local);
        Assert(held.Steering==0 && held.Throttle==0 && held.Buttons.Mask==2,
            "walking keys held across recovery cannot drive the truck");
        K.dKey.isPressed=false;
        Frame();
        Assert(Sample(Local).Throttle==0 && Session.Lines().Any(s => s.Contains("Release WASD")),
            "release every walking key to resume driving");
        K.wKey.isPressed=false;
        Frame();
        Assert(Sample(Local).Throttle==.4f && Sample(Local).Steering==.73f &&
            !Session.Lines().Any(s => s.Contains("Release WASD")), "release restores the stock sample and hides guidance");
        K.wKey.isPressed=true;
        Frame();
        Assert(Sample(Local).Throttle==.4f,"a new W press after release drives normally");
        K.wKey.isPressed=false;
        Frame();
        ObstructedReturn(menu: true);
        ObstructedReturn(menu: false);
    }

    private static void ObstructedReturn(bool menu)
    {
        const string warning = "Footing blocked. Move to clear ground or use Ctrl+Home.";
        bool Held() => Sample(Local) is { Steering: 0, Throttle: 0, Buttons.Mask: 2 };
        bool Guidance() => GUI.Text.Contains("Release WASD to resume driving");
        var pause = menu ? "menu" : "focus loss";
        int logs = Mod.LoggerInstance.Lines.Count;
        Plain(K.eKey);
        K.wKey.isPressed = K.dKey.isPressed = true;
        Frame();
        // Passing the old 500 ms threshold can never trigger a seat change.
        Physics.Obstacle = true;
        for (int i = 0; i < 24; i++) Frame();
        Assert(GameInput.CurrentMap == GameInput.Map.UIWithCameraZoomAndOrbit && Held(),
            $"blocked walker remains parked at 480 ms before {pause}");
        for (int i = 0; i < 32; i++) Frame();
        Assert(GameInput.CurrentMap == GameInput.Map.UIWithCameraZoomAndOrbit && Held() &&
            GUI.Text.Contains(warning) && Mod.LoggerInstance.Lines.Skip(logs).Count(s => s.Contains(warning)) == 1,
            $"blocked walker receives one warning and stays in control before {pause}");
        Physics.Obstacle = false;
        Tap(K.homeKey);
        Assert(GameInput.CurrentMap == GameInput.Map.Driving && Held() && Guidance() &&
            Local.vehicleBase.vehicleInput.handbrakeState == VehicleInput.Brake.AutoHandbrake,
            $"deliberate return keeps held W+D neutral before {pause}");

        // Unreadable keys during a pause cannot count as a deliberate release.
        if (menu) GameInput.Covered = true;
        else Application.isFocused = false;
        K.wKey.isPressed = K.dKey.isPressed = false;
        Frame();
        Assert(Session.Paused && Held(), $"no driving while keys appear released during {pause}");
        GameInput.Covered = false;
        Application.isFocused = true;
        K.wKey.isPressed = K.dKey.isPressed = true;
        Frame();
        Assert(!Session.Paused && Held() && Guidance(), $"held W+D stays neutral after {pause}");
        K.wKey.isPressed = K.dKey.isPressed = false;
        Frame();
        Assert(!Guidance() && Sample(Local) is { Steering: .73f, Throttle: .4f, Buttons.Mask: 2 },
            $"active release restores normal driving after {pause}");
    }
}
