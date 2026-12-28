#nullable enable
using System;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using Il2Cpp;
using UnityEngine;
using V = System.Numerics.Vector3;

namespace UnityEngine
{
    public static class Application
    {
        public static bool isFocused = true;
    }
    public enum CursorLockMode { None, Confined, Locked }
    public static class Cursor
    {
        private static CursorLockMode mode = CursorLockMode.Confined;
        private static bool showing = true;
        public static int Locks, Visibility;
        public static CursorLockMode lockState { get => mode; set { Locks++; mode=value; } }
        public static bool visible { get => showing; set { Visibility++; showing=value; } }
    }

    // Null leaves the frame clock unavailable to tests that do not step it.
    public static class Time
    {
        public static int? frameCount { get; set; }
    }

    public sealed class Camera : Object
    {
        public static Camera main { get; } = new();
        public Transform transform { get; } = new();
        public float fieldOfView = 52;
        public float nearClipPlane = .3f;
    }
}

namespace UnityEngine.InputSystem
{
    public sealed class Mouse
    {
        public static Mouse current { get; } = new();
        public sealed class Control
        {
            public Vector3 Value;
            public Vector3 ReadValue() => Value;
            public bool isPressed { get; set; }
        }
        public Control delta { get; } = new();
        public Control scroll { get; } = new();
        public Control leftButton { get; } = new();
        public Control rightButton { get; } = new();
    }
}

internal static partial class Spec
{
    private static readonly ViewInput Play = new(true, false, false);
    private static void EyeTest(CrewBus bus, CameraFollowUpdater chase)
    {
        // Synthetic reduction of 0.3.0: sending travel yaw 70 turned the chase
        // target by 70 degrees in one update. Repeat without any mouse motion.
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var camera = Camera.main;
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(2, 3, 4) &&
            camera.transform.eulerAngles == default && camera.fieldOfView == 68 &&
            Cursor.lockState == CursorLockMode.Locked && !Cursor.visible, "Eye pass owns only local lens and cursor");
        var locks=Cursor.Locks;
        var changes=Cursor.Visibility;
        var radial=Play with { Focused=false, Radial=true };
        mouse.delta.Value=new(730,590,0);
        bus.Emit(radial);
        bus.Emit(radial);
        bus.Emit(Play with { Picking=true });
        mouse.delta.Value=default;
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.eulerAngles==default && locks==Cursor.Locks && changes==Cursor.Visibility &&
            Cursor.lockState==CursorLockMode.Locked && !Cursor.visible,
            "Eye, wheel, picker and return share one lock and suppress the stale delta");
        Cursor.lockState=CursorLockMode.Confined; // Host 2991 after Q on 26.12.22
        locks=Cursor.Locks;
        bus.Emit(new RenderView());
        Check(Cursor.lockState==CursorLockMode.Locked && !Cursor.visible,
            "Host 2763, restore late confinement in the same frame");
        bus.Emit(Play);
        bus.Emit(Play);
        Check(Cursor.lockState==CursorLockMode.Locked && Cursor.Locks==locks+1 &&
            changes==Cursor.Visibility && !Cursor.visible, "Recover one hidden native reset after Q");
        Cursor.lockState=CursorLockMode.Confined;
        locks=Cursor.Locks;
        bus.Emit(Play);
        Check(Cursor.Locks==locks && changes==Cursor.Visibility,
            "A recurring native writer never starts a tug of war");
        Cursor.lockState=CursorLockMode.Locked;
        locks=Cursor.Locks;
        mouse.delta.Value = new(100, -50, 0);
        bus.Emit(Play);
        mouse.delta.Value = default;
        foreach (float yaw in new[] { 14, 194, -76, 104, 59, -121, 14 })
        {
            bus.Emit(new CameraTarget(new(3, 4, 5), yaw));
            bus.Emit(Play);
            bus.Emit(new RenderView());
            Check(chase.parent!.eulerAngles.y == 14 && camera.transform.eulerAngles == new Vector3(7, 14, 0),
                "W/S, A/D and diagonal reversal leave render yaw unchanged");
        }
        bus.Emit(Play with { Ui = true });
        camera.transform.position = new(7, 8, 9);
        bus.Emit(new RenderView());
        Check(camera.transform.position == new Vector3(7, 8, 9) && camera.fieldOfView == 52 &&
            camera.nearClipPlane == .3f && Cursor.visible && Cursor.lockState == CursorLockMode.Confined,
            "UI owns the camera and cursor");
        bus.Emit(Play with { Ui=true });
        Check(Cursor.Locks==locks+1 && Cursor.Visibility==changes+1,
            "native UI restores both fields once, including duplicate pause");
        bus.Emit(Play);
        Cursor.lockState=CursorLockMode.None;
        Cursor.visible=true;
        locks=Cursor.Locks;
        changes=Cursor.Visibility;
        bus.Emit(Play);
        bus.Emit(Play with { Ui=true });
        Check(locks==Cursor.Locks && changes==Cursor.Visibility && Cursor.lockState==CursorLockMode.None &&
            Cursor.visible,"an early native cursor handoff is not overwritten by a repeated sample or exit");
        Cursor.lockState=CursorLockMode.Confined;
        bus.Emit(Play with { AllowCursor=false });
        bus.Emit(radial with { AllowCursor=false });
        Check(Cursor.Locks==locks+1 && changes==Cursor.Visibility && Cursor.visible,
            "scripted views cannot hide or lock the real pointer");
        mouse.delta.Value = new(522, 520, 0);
        bus.Emit(Play);
        bus.Emit(new RenderView());
        Check(camera.transform.eulerAngles == new Vector3(7, 14, 0), "No jump on UI close");
        mouse.delta.Value = default;
    }

    // Exercise the actual input projection and final camera writer on a fresh walker.
    private static void FollowAdapter(int hz)
    {
        using var bus = new CrewBus(new(3, 2, false, 0, 1f / hz));
        using var seats = new SeatModule();
        seats.Bind(bus);
        bus.Track(T2, new Vehicle());
        bus.Emit(Truck2);
        bus.Emit(Drive);
        bus.Emit(Walk);
        bus.Emit(new CameraTarget(new(0, 1.55f, 0), 0));
        var heading = default(LocalView);
        bus.On<LocalView>(v => heading = v);
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var lens = Camera.main.transform;
        int frame = 0;
        float Step(float dx = 0, bool left = false, bool right = false, float wheel = 0)
        {
            Time.frameCount = ++frame;
            mouse.leftButton.isPressed = left;
            mouse.rightButton.isPressed = right;
            mouse.delta.Value = new(dx, 0, 0);
            mouse.scroll.Value = new(0, wheel, 0);
            bus.Emit(Play with { Toggle = frame == 1, AllowCursor = false });
            bus.Emit(new RenderView());
            var p = lens.position;
            return new V(p.x, p.y - 1.4f, p.z).Length();
        }

        try
        {
            Step();
            // 1,800 pixels over one second turns +252 degrees, wrapping to -108.
            Step(left: true);
            for (int i = 0; i < hz; i++) Step(1800f / hz, left: true);
            Check(!heading.FirstPerson && !heading.Steer && MathF.Abs(heading.Yaw + 108) < .002f &&
                lens.eulerAngles.y == heading.Yaw, $"Left drag orbits across the yaw wrap at {hz} Hz");
            Step();
            Step(right: true);
            for (int i = 0; i < hz; i++) Step(-1800f / hz, right: true);
            Check(heading.Steer && MathF.Abs(heading.Yaw) < .002f && lens.eulerAngles.y == heading.Yaw,
                $"Right drag turns the walker at {hz} Hz");

            float arm = Step(wheel: -120);
            for (int i = 1; i < hz; i++) arm = Step();
            Check(MathF.Abs(arm - 4.8f) < .002f, $"Wheel sets the follow distance at {hz} Hz");
            Physics.FollowHit = new(.77f, new(new()));
            Check(MathF.Abs(Step() - .745f) < .001f, $"Follow arm stops short of a wall at {hz} Hz");
            Physics.FollowHit = null;
            arm = Step();
            var restored = lens.position;
            lens.position = default; // A later stock pass has rewritten the camera.
            bus.Emit(new RenderView());
            Check(arm is > .745f and < 2 && lens.position == restored,
                $"A second render restores the pose without advancing recovery at {hz} Hz");
            for (int i = 1; i < hz; i++) arm = Step();
            Check(MathF.Abs(arm - 4.8f) < .002f, $"Wall recovery retains the wheel setting at {hz} Hz");
        }
        finally
        {
            Time.frameCount = null;
            Physics.FollowHit = null;
            mouse.delta.Value = mouse.scroll.Value = default;
            mouse.leftButton.isPressed = mouse.rightButton.isPressed = false;
        }
    }

    private static void StanceViews(int rate)
    {
        const float up=1.55f, down=1.06f;
        float dt=1f/rate;
        var high = new Vec(2,up,3);
        var low = high with { Y=down };
        static float Open(V _, V __, float length) => length;
        var view = new WalkingView();
        view.Exit(90);
        view.Read(Play, default);
        view.Place(high,dt,Open);
        var first = view.Place(low,dt,Open,true);
        Check(first.Position.Y<up && first.Position.Y>1.48f &&
            view.Place(low,0,Open,true)==first,"lowering blends once even on a repeated final render");
        float prior=first.Position.Y;
        for(int i=1;i<MathF.Ceiling(.22f*rate)+1;i++)
        {
            var frame=view.Place(low,dt,Open,true);
            Check(frame.Position.Y<=prior && frame.Yaw==90 && frame.Pitch==0,
                "changing height preserves aim and settles monotonically");
            prior=frame.Position.Y;
        }
        Check(MathF.Abs(prior-down)<.0001f,"accepted crouch lowers eye by 49 cm");
        // Rejected stand has no accepted stance change. Motion still follows
        // terrain and leaves both the camera and current aim under control.
        var step=view.Place(low with { Y=down+.14f },dt,Open,true);
        Check(MathF.Abs(step.Position.Y-down-.14f)<.0001f && step.Yaw==90,
            "blocked stand cannot raise or freeze a mobile crouch");
        view.Read(Play,new Pointer(0,-250,0,false,false));
        var overCollar = view.Place(low,dt,Open,true);
        Check(overCollar.Position.X is >2.08f and <2.11f && overCollar.Pitch==35,
            "clear the jacket at the measured bumper pickup angle");
        var limited = view.Place(low,dt,(_,_,_)=>.011f,true);
        Check(MathF.Abs(limited.Position.X-2.011f)<.0001f && limited.Pitch==35,
            "never advance the eye into a close panel to see the hook");
        view.Read(Play,new Pointer(0,-350,0,false,false));
        var tilt=view.Place(low,dt,Open,true);
        Check(MathF.Abs(tilt.Position.X-2.255f)<.0001f && tilt.Yaw==90 && tilt.Pitch>80,
            "looking down clears the jacket in the direction of the current aim");
        var stopped=view.Place(low,dt,(_,_,_)=>.08f,true);
        Check(MathF.Abs(stopped.Position.X-2.08f)<.0001f && stopped.Yaw==tilt.Yaw && stopped.Pitch==tilt.Pitch,
            "a close wall limits only the eye advance");
        var halfway=view.Place(high,.11f,Open);
        Check(MathF.Abs(halfway.Position.Y-(up+down)/2)<.0001f && halfway.Pitch==tilt.Pitch,
            "standing blends for 220 ms without changing pitch");
        var reverse=view.Place(low,0,Open,true);
        Check(reverse==halfway,"rapid reversal starts at the actual blended height");
        var safe=view.Place(low,dt,Open,true,(_,_,_)=>0);
        Check(safe.Position.Y==down && safe.Position.X==low.X,"a low ceiling limits residual head and forward motion");
        view.Exit(0);
        Check(view.Place(low,dt,Open,true).Position.Y==down,"late crouch attachment snaps to the accepted eyes");
        var bed = low with { Y=.77f };
        int frames=(int)MathF.Round(.4f*rate);
        for(int i=1;i<=frames;i++)
        {
            var at = bed with { X=bed.X+i*.03f, Y=bed.Y+i*.01f };
            var rendered = view.Place(at,dt,Open,true,bedSeated:true);
            float offset=rendered.Position.Y-at.Y;
            Check(MathF.Abs(rendered.Position.X-at.X)<.001f && offset>=-.001f && offset<.291f,
                "bed eye blends without delaying deck motion");
            if(i==frames/2) Check(MathF.Abs(offset-.145f)<.015f,"halfway down after 200 ms");
            if(i==frames) Check(MathF.Abs(offset)<.001f,"seated eyes settle after 400 ms");
        }
        var bedRise = view.Place(low,dt,Open,true);
        Check(bedRise.Position.Y>.77f && bedRise.Position.Y<.8f,"standing from a bed starts smoothly");
        for(int i=1;i<frames;i++) bedRise=view.Place(low,dt,Open,true);
        Check(MathF.Abs(bedRise.Position.Y-down)<.001f,"bed to crouch finishes on the accepted eye");
        view.Read(Play with {Toggle=true},default);
        for(int i=0;i<rate;i++) view.Place(low,dt,Open,true);
        var thirdLow=view.Place(low,dt,Open,true);
        var rising=view.Place(high,dt,Open);
        for(int i=0;i<rate;i++) view.Place(high,dt,Open);
        var thirdHigh=view.Place(high,dt,Open);
        Check(rising.Position.Y>thirdLow.Position.Y && rising.Position.Y<thirdHigh.Position.Y &&
            MathF.Abs(thirdHigh.Position.Y-thirdLow.Position.Y-(up-down))<.002f &&
            thirdHigh.Yaw==thirdLow.Yaw,"follow pivot rises smoothly through the same height change");

        view.Exit(15);
        view.Place(low,dt,Open,true);
        var surfaced=view.Place(high,dt,Open,waterline:1.35f);
        Check(surfaced.Position.Y>=1.47f && surfaced.Position.Y<=up && surfaced.Yaw==15,
            "automatic rise at swim depth cannot leave the eyes submerged");
        view.Read(Play,default);
        view.Read(Play,new Pointer(0,330,0,false,false));
        view.Read(Play with {Toggle=true},default);
        var dry=view.Place(high,dt,Open,waterline:float.NaN);
        Check(dry.Position.Y<1.35f && dry.Pitch<0,"missing surface leaves follow free to tilt");
        var wall=view.Place(high,dt,(_,_,_)=>.10f,waterline:1.35f);
        var anchor=new V(high.X,1.47f,high.Z);
        Check(wall.Position.Y>=1.47f && V.Distance(wall.Position,anchor)<=.1001f &&
            wall.Pitch==dry.Pitch && wall.Yaw==dry.Yaw && view.Distance==4.25f,
            "follow waterline and solid clearance both hold without zoom or aim changes");
        for(int i=0;i<rate;i++)
        {
            var follow=view.Place(high,dt,Open,waterline:1.35f);
            Check(follow.Position.Y>=1.47f && follow.Pitch==dry.Pitch,
                "recovery stays above the current, not smoothed, water plane");
        }
        Check(view.Place(high,dt,Open).Position.Y<1.35f,"dry shore releases the follow limit");
    }

    private static void DeckViews(int rate)
    {
        float dt=1f/rate;
        var camera=new WalkingView();
        camera.Exit(34);
        camera.Read(Play,default);
        camera.Read(Play,new Pointer(100,-50,0,false,false));
        float yaw=camera.Yaw,pitch=camera.Pitch;
        for (int i=0;i<rate*2;i++)
        {
            // The motor supplies eyes after the rigid contact has moved.
            // The truck's turn and heave must not supply extra mouse motion.
            float t=i*dt, bend=1.6f*t;
            var eye=new Vec(2*MathF.Sin(bend),3+.14f*MathF.Cos(9*t),3*(t<1 ? t : 2-t)+MathF.Cos(bend));
            camera.Read(Play with {Toggle=i==rate},default);
            var lens=camera.Place(eye,dt,(_,_,distance)=>MathF.Min(distance,1.5f));
            var origin=new V(eye.X,eye.Y-(camera.FirstPerson ? 0 : .15f),eye.Z);
            Check(lens.Yaw==yaw && lens.Pitch==pitch &&
                V.Distance(lens.Position,origin)<=(camera.FirstPerson ? .0001f : 1.501f),
                "deck bend, bump and reverse preserve independent aim and collision distance");
        }
    }

    private static void ViewTests()
    {
        OccupancyTests();
        foreach (int rate in new[] { 30, 60, 120 })
        {
            FollowAdapter(rate);
            StanceViews(rate);
            DeckViews(rate);
            float dt = 1f / rate;
            var view = new WalkingView();
            view.Exit(17);
            view.Read(Play, default);
            static float Clear(V point, V dir, float distance) => distance;
            Vec eye = new(0, 1.55f, 0);
            var turn = new Pointer(600f / rate, 0, 0, false, false);
            for (int f = 0; f < rate; f++) view.Read(Play, turn);
            Check(MathF.Abs(view.Yaw - 101) < .002f, "Rapid mouse turn has the same rate across frame rates");
            view.Read(Play with { Toggle = true }, default);
            var left = turn with { Left = true };
            view.Read(Play, left);
            view.Read(Play, left);
            Check(!view.FirstPerson && !view.Heading.Steer && view.Grab && view.Yaw > 101, "Left drag orbits");
            view.Read(Play, turn with { Right = true });
            Check(view.Heading.Steer, "Right drag steers");
            view.Read(Play, new(0, 0, -120, false, false));
            float yaw = view.Yaw, distance = view.Distance;
            Check(!view.Grab && MathF.Abs(distance - 4.8f) < .001f, "Scroll changes third-person distance");
            var stale = new Pointer(600, 700, 120, true, false);
            view.Read(new(false, false, true), stale);
            view.Read(Play, stale);
            view.Read(Play, stale);
            Check(view.Yaw == yaw && view.Distance == distance && !view.FirstPerson && !view.Grab,
                "Blur blocks toggles, held drags and wheel jumps");
            view.Read(Play, default);
            var picking = Play with { Picking = true };
            view.Read(picking, stale);
            view.Read(picking, stale);
            view.Read(Play, stale with { Wheel = 0 });
            view.Read(Play, stale with { Wheel = 0 });
            Check(!view.Grab && view.Yaw == yaw && view.Distance == distance,
                "Point picker owns left and wheel, including the confirming press");
            var right = turn with { Right = true, Wheel = 120 };
            view.Read(picking, right);
            view.Read(picking, right);
            Check(view.Heading.Steer && view.Yaw > yaw && view.Distance == distance,
                "Right look remains available while the picker owns zoom");
            yaw = view.Yaw;
            view.Read(Play, default);
            for (int f = 0; f < rate * 5; f++)
            {
                eye = (f / rate) switch
                {
                    0 => eye with { Z = eye.Z + dt }, 1 => eye with { Z = eye.Z - dt },
                    2 => eye with { X = eye.X + dt }, 3 => eye with { X = eye.X - dt }, _ => eye
                };
                view.Read(Play, default);
                Check(view.Place(eye, dt, Clear).Yaw == yaw, "No five-second unintended rotation");
            }
            var pivot = new V(eye.X, 1.4f, eye.Z);
            var wall = view.Place(eye, dt, (_, _, _) => .38f);
            Check(V.Distance(pivot, wall.Position) <= .381f, "Shorten immediately at corners");
            var next = view.Place(eye, dt, Clear);
            Check(V.Distance(pivot, next.Position) > .38f && V.Distance(pivot, next.Position) < distance * .5f,
                "Ease away from the corner");
            for (int f = 1; f < rate; f++) next = view.Place(eye, dt, Clear);
            float error = MathF.Abs(V.Distance(pivot, next.Position) - distance);
            Check(error < .002f, "Recover zoom without overshooting");
            view.Read(Play with { Toggle = true }, default);
            view.Read(picking, turn);
            Check(view.Yaw > yaw, "Picker in first person keeps mouse aim");
            view.Read(Play, new(0, 10000, 0, false, false));
            Check(view.Pitch == -82, "Eye pitch cannot invert");
            view.Exit(-61);
            Check(view.FirstPerson && view.Yaw == -61 && view.Pitch == 0 && view.Distance == distance,
                "Each exit levels the horizon and remembers third-person zoom");
            Console.WriteLine($"Synthetic walk {rate} Hz. Five-second drift {next.Yaw - yaw:F4} deg. " +
                $"Zoom error one second after clearing wall {error:F4} m.");
        }
    }
}
