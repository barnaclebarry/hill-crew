using System.Linq;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using UnityEngine.InputSystem;

internal static partial class Program
{
    // Exercise the normal water registry projection through the movement,
    // camera and hand input paths. No manual pose or injected grant.
    private static void WaterInteractionTests()
    {
        var keys=new UnityKeys();
        var stock=new PreviewPort();
        using var session=new GameSession(new CrewSettings(),new GameWorld(),keys.Active,keys.Pressed,
            _=>{},bus=>bus.Register<IPortablePort>(stock)) {InputMap=()=>keys.ModeName};
        var camera=Camera.main;
        var original=camera.transform;
        var winch=Local.vehicleBase.winch;
        var socket=winch.CarWinchPoints[0];
        var position=socket.position;
        var water=WaterBodyRegistry.Surface;
        long time=0;
        void Tick(int count=1)
        {
            for(int i=0;i<count;i++)
            {
                session.Tick(time+=20);
                session.RenderCamera();
            }
        }
        bool Activity(string label)=>session.Lines().Any(line=>line.Contains("   /   "+label+"     "));
        void Press(Button button)
        {
            button.isPressed=true;
            Tick();
            button.isPressed=false;
            Tick(15);
        }
        try
        {
            WaterBodyRegistry.Surface=1.5f;
            Tick(10);
            var host=session.Host;
            var hooks=host.Module<HookModule>();
            var seats=host.Module<SeatModule>();
            var walker=host.Module<WalkerModule>();
            Pose pose=default;
            RenderView view=default;
            using var movement=host.Bus.On<LocalPose>(p=>pose=p.Value);
            using var cameraState=host.Bus.On<RenderView>(p=>view=p);
            Press(K.eKey);
            Assert(!seats.SuppressDriving && !session.Swimming && view.Waterline==null,
                "a submerged exit still requires safe footing");
            WaterBodyRegistry.Surface=null;
            Tick(16);
            Press(K.eKey);
            Assert(seats.SuppressDriving && walker.Grounded && session.FirstPerson,
                "normal dry exit starts in first person");
            Assert(Activity("Walking"),"a dry exit clears submerged activity hints");
            camera.transform=new AimTransform {position=new(position.x,position.y,position.z-.3f)};
            WaterBodyRegistry.Surface=.45f;
            Tick(8);
            Assert(!session.Swimming && pose.Water==WaterMotion.Wading && view.Waterline==.45f &&
                session.Offered?.Kind==ActionKind.TakeHook,"wading retains the aimed E socket");
            Assert(Activity("Wading") && !Activity("Swimming"),"shallow feet show Wading without losing interactions");
            Press(K.eKey);
            Assert(hooks.Carrying && hooks.Preview.HasValue,"the offered hook can be held at the waterline");
            for(int i=0;i<3;i++)
            {
                WaterBodyRegistry.Surface=1.45f;
                Tick(10);
                Assert(session.Swimming && !walker.Grounded && view.Waterline==1.45f &&
                    pose.Carrying && hooks.Carrying && hooks.Preview.HasValue && session.SwimHint=="WASD swim",
                    "submersion retains the real hook without promising an unsupported shore");
                Assert(Activity("Swimming") && !Activity("Walking") &&
                    session.Lines().Any(line=>line=="WASD swim"),"the waterline and swim controls agree in the HUD");
                // Include a sudden 15 cm surface drop with a bed still
                // deep enough to maintain the existing swim.
                foreach(float level in new[]{1.30f,1.35f,1.30f})
                {
                    WaterBodyRegistry.Surface=level;
                    Tick(6);
                    Assert(session.Swimming && view.Waterline==level,"small ripples do not toggle shore input");
                }
                WaterBodyRegistry.Surface=.55f;
                Tick(10);
                Assert(!session.Swimming && view.Waterline==.55f && hooks.Carrying && walker.Grounded,
                    "the hand remains occupied when feet find the bed");
            }
            WaterBodyRegistry.Surface=1.45f;
            Tick(12);
            var before=pose.Position;
            K.leftShiftKey.isPressed=K.wKey.isPressed=K.spaceKey.isPressed=true;
            Tick(8);
            Assert(session.Swimming && pose.Position!=before && pose.SpeedMps is >0 and <2 &&
                pose.Position.Y==before.Y && hooks.Carrying,
                "swimming with the cable follows movement without kicking into a sprint or air jump");
            K.leftShiftKey.isPressed=K.wKey.isPressed=K.spaceKey.isPressed=false;
            K.sKey.isPressed=true; Tick(8); K.sKey.isPressed=false;
            Tick(3);
            Press(K.bKey);
            Assert(!session.FirstPerson && hooks.Carrying,"B toggles the swimmer view independently of the hand");
            Press(K.bKey);
            K.qKey.isPressed=true; Tick();
            K.dKey.isPressed=true; Tick();
            K.qKey.isPressed=K.dKey.isPressed=false; Tick(3);
            Assert(!session.Picker.Open && stock.Screen==PortableScreen.Gameplay && hooks.Carrying,
                "Q Tools is denied in deep water without dropping the held line");
            K.qKey.isPressed=true; Tick();
            K.wKey.isPressed=true; Tick();
            K.qKey.isPressed=K.wKey.isPressed=false; Tick(3);
            Assert(session.Picker.Page==PickerPage.Points && hooks.Carrying,
                "Q Winch still selects points for the swimmer's active socket");
            Press(K.qKey);
            Press(K.xKey);
            Assert(!session.Picker.Open && !hooks.Carrying && !hooks.Awaiting && session.Swimming,
                "swimming can cancel the selection then drop the physical hook");
            Assert(session.Offered?.Kind==ActionKind.TakeHook,"swimmer sees the same nearby shackle");
            Press(K.eKey);
            Assert(hooks.Carrying && hooks.Preview.HasValue && session.Swimming,"fresh E can take a reachable hook afloat");
            Press(K.xKey);
            Assert(session.Offered?.Kind==ActionKind.TakeHook,"after drop the socket remains the selected interaction");
            socket.position=new(-9,.92f,.42f);
            camera.transform=original;
            K.eKey.isPressed=true; Tick(); K.eKey.isPressed=false;
            Tick(12);
            Assert(seats.SuppressDriving && session.Swimming && !hooks.Carrying,
                "losing a shackle during a swim cannot redirect the same E press to a door");
            Assert(session.Offered?.Kind==ActionKind.Board && session.UsePrompt.Contains("drive"),
                "a near parked door in reach still offers E from the water");
            Assert(Activity("Swimming") && session.Lines().Contains(session.UsePrompt), "an actual boarding prompt remains visible afloat");
            Press(K.eKey);
            Assert(!seats.SuppressDriving && !session.Swimming && view.Waterline==null,
                "boarding clears the swim controls and camera surface");
            Assert(Activity("Driving") && !Activity("Swimming"),"boarding restores the cabin activity label");
        }
        finally
        {
            WaterBodyRegistry.Surface=water;
            socket.position=position;
            camera.transform=original;
            K.wKey.isPressed=K.dKey.isPressed=K.qKey.isPressed=K.eKey.isPressed=K.xKey.isPressed=K.bKey.isPressed=false;
            K.leftShiftKey.isPressed=K.sKey.isPressed=K.spaceKey.isPressed=false;
        }
    }
}
