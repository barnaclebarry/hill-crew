using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Lab;

/// <summary>Owned geometry and private buses only. The seat observer never has a local actor.</summary>
public sealed class PeopleEngine : IEngineCase
{
    private const int Actor = 17;
    private static readonly Truck Home = new(71,1), Ride = new(72,1);
    private static readonly Vec Origin = new(-317, 640, 411);
    private static readonly string[] Ids = { "engine-people-ground", "engine-people-avatar",
        "engine-people-walk", "engine-people-wall", "engine-people-sprint", "engine-people-jump",
        "engine-people-eye", "engine-people-seat", "engine-people-cleanup" };

    // Explicit services prevent input, camera and game water lookups during motion.
    private sealed class Course : IWalkingInput, IWaterProbe
    {
        public WalkAxes Axes = new(0,1,0);
        public WalkAxes ReadAxes() => Axes;
        public bool TryDepth(Vec ground, out float metres)
        {
            metres = 0;
            return MathF.Abs(ground.Y - Origin.Y) < .1f;
        }
    }

    private readonly List<object> owned = new();
    private readonly List<object> retired = new();
    private readonly Course course = new();
    private CrewBus bus, observer;
    private UnityFootPort port;
    private WalkerModule walker;
    private SeatModule seats;
    private object vehicle, body, walkRoot, seatedRoot;
    private TruckView view;
    private Vec feet;
    private Pose? pose;
    private Hand? hand;
    private SeatPose? seat;
    private int start = -1, next, sample, releasedAt;
    private Vec sprintStart, takeoff;
    private float peak, clippedPeak;
    private object beam, jumpController;
    private Vec pinned;
    private int blockedAt, blockedMs;
    private bool setBack;
    private bool landed;
    private bool finished, released, releaseFailed;
    private bool recovery;
    private string portFault = "none";
    private Vec? lastPosition;
    private string fault = "Course creation or Unity bindings failed";
    private int defaultLayer;
    private object wallCollider;
    private string wallDetails;

    private static Type Unity(string name) => Live.TypeOf("UnityEngine." + name) ??
        throw new MissingMemberException();
    private static void Check(bool value) { if (!value) throw new InvalidOperationException(); }
    private static Vector3 V(Vec p) => new(p.X,p.Y,p.Z);
    private static Vec Position(object transform)
    {
        Check(Live.TryPosition(Live.Get(transform,"position"),out var value));
        return value;
    }
    private static void Near(Vec actual, Vec expected, float tolerance = .025f) =>
        Check(Vector3.Distance(V(actual),V(expected)) <= tolerance);

    // The harness may run while the boot scene is unloading. Keep only our own
    // unparented roots alive until Release. Never enumerate or move scene contents.
    private static void KeepRoot(object root)
    {
        Check(Live.Alive(root) && Live.Get(Live.Get(root,"transform"),"parent") == null &&
            Live.Invoke(Unity("Object"),"DontDestroyOnLoad",out _,root));
    }

    private static int Layer(object item) => Live.Get(item,"layer") is int i && i is >= 0 and < 32
        ? i : throw new MissingMemberException();
    private static int Flag(object value) => value is bool yes ? (yes ? 1 : 0) : -1;
    private static int Millimetres(float delta) => (int)MathF.Round(Math.Clamp(delta*1000f,-9999,9999));

    private object Create(string label, Vec center, Vec? size = null, bool wall = false)
    {
        var item = Activator.CreateInstance(Unity("GameObject"), "HillCrew.Lab.People." + label);
        owned.Add(item);
        KeepRoot(item);
        var tr = Live.Get(item,"transform");
        Check(Live.Invoke(item,"SetActive",out _,false) && Live.Set(tr,"position",Live.Vector(center)));
        if (wall) Check(Layer(item) == 0);
        if (size is Vec dimensions)
        {
            var box = Unity("BoxCollider");
            var type = Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",box) ?? box;
            var added = Live.Call(item,"AddComponent",type);
            var collider = box.IsInstanceOfType(added) ? added : Live.Component(item,box);
            Check(Live.Alive(collider) && Live.Set(collider,"size",Live.Vector(dimensions)));
            if (wall) wallCollider = collider;
        }
        Check(Live.Invoke(item,"SetActive",out _,true));
        return item;
    }

    private void Setup()
    {
        Create("Floor",Origin with { Y=Origin.Y-.25f },new Vec(14,.5f,12));
        fault = "Physics layer inspection or wall creation failed";
        defaultLayer = Layer(owned[0]);
        Create("Wall",Origin with { Y=Origin.Y+1.25f, Z=Origin.Z+2.75f },new Vec(12,2.5f,.4f),true);
        fault = "Course cab or private bus setup failed";
        vehicle = Create("Cab",Origin);
        view = new TruckView(Ride,18,Origin,0);
        bus = new CrewBus(new Frame(1,Actor,false,0,0), (_,message) =>
        {
            // Map production diagnostics to a fixed vocabulary. Never echo exception text.
            portFault = message switch
            {
                "Footing blocked. Move to clear ground or use Ctrl+Home." => "surface",
                "Controller moved outside walking bounds." => "bounds",
                "Waiting for the approved exit to clear. Ctrl+Home returns to your truck." => "exit",
                "Missing Unity binding for CharacterController.Move" => "move",
                "Missing Unity binding for controller position" => "position",
                _ => "other"
            };
        });
        bus.Register<IWaterProbe>(course);
        bus.Register<IWalkingInput>(course);
        bus.Track(Ride,vehicle);
        port = new UnityFootPort(bus);
        walker = new WalkerModule(port);
        walker.Bind(bus);
        bus.On<LocalPose>(p => pose = p.Value);
        bus.On<Hand>(h => { if (h.Player == Actor) hand = h; });
        bus.On<Intent>(i => { if (i.Kind == ActionKind.ReturnHome) recovery = true; });
        bus.Emit(view);

        // Production SeatModule samples the moving Unity transform for a remote actor only.
        // No local crew state is ever delivered to this bus, so no camera or brake lease exists.
        observer = new CrewBus(new Frame(1,18,false,0,0));
        observer.Track(Ride,vehicle);
        seats = new SeatModule();
        seats.Bind(observer);
        observer.On<SeatPose>(s => { seat = s; bus.Emit(s); });
    }

    private void Ground()
    {
        fault = "Exit layout or ground ray failed";
        Check(port.TryLayout(view,out var layout));
        Check(port.TryFloor(Origin,out var hit) && ExitSolver.Walkable(hit) &&
            MathF.Abs(hit.Height-Origin.Y) < .025f && hit.NormalY >= .99f);
        Check(!port.TryFloor(Origin with { X=Origin.X+9 },out _));
        fault = "Capsule clearance or passenger exit failed";
        var exit = ExitSolver.Find(view,1,layout,port,out var side);
        Check(exit.Safe && side == ExitSide.Right);
        feet = exit.Ground;
        Check(port.CanStand(feet,ExitSolver.Radius,ExitSolver.Height));
        Check(!port.CanStand(feet with { Z=Origin.Z+2.75f },ExitSolver.Radius,ExitSolver.Height));
        bus.Emit(new CrewState(Actor,Mode.Walking,Home,Ride,-1,feet));
    }

    private static void Advance(CrewBus target) =>
        target.Advance(target.Current with { NowMs=target.Current.NowMs+50, DeltaSeconds=.05f });

    private Vec Walk(bool jumping = false)
    {
        fault = "walker advance";
        pose = null;
        hand = null;
        Advance(bus);
        fault = "local pose missing or recovery";
        Check(!recovery && pose.HasValue && pose.Value.Player == Actor);
        fault = "walker body missing or replaced";
        var current = Live.Get(port,"body");
        if (body == null)
        {
            body = current;
            KeepRoot(body);
        }
        Check(Live.Alive(body) && ReferenceEquals(body,current) && Live.Get(body,"activeInHierarchy") is true);
        var controller = Live.Get(port,"controller");
        fault = "controller missing or disabled";
        Check(Live.Alive(controller) && Unity("CharacterController").IsInstanceOfType(controller) &&
            Live.Get(controller,"enabled") is true);
        fault = "controller position unavailable";
        var actual = Position(Live.Get(body,"transform"));
        lastPosition = actual;
        fault = "pose disagrees with controller";
        Near(actual,pose.Value.Position);
        fault = "vertical drift";
        if (!jumping) Check(MathF.Abs(actual.Y-feet.Y) < .09f);
        fault = "lateral drift";
        Check(MathF.Abs(actual.X-feet.X) < .04f);
        fault = "walker visual or hand missing";
        Check(walker.TryGetHuman(Actor,out var rig) && !rig.Seated && hand?.Player == Actor);
        Check(rig.Airborne != walker.Grounded);
        Near(hand.Value.World,rig.Hand);
        return actual;
    }

    private object Avatar(bool sitting, bool eye = false, int player = Actor)
    {
        fault = "Avatar rig, hand or Unity model missing";
        Check(walker.TryGetHuman(player,out var rig) && rig.Seated == sitting && rig.Pieces.Length >= 20);
        if (player == Actor)
        {
            Check(hand?.Player == Actor);
            Near(hand.Value.World,rig.Hand);
        }
        // Only inspect the private port's own model. Never search for a scene object by name.
        var models = (IDictionary)Live.Get(Live.Get(port,"view"),"models");
        var model = models[player];
        var root = Live.Get(model,"Root");
        if (player != Actor || (sitting ? seatedRoot == null : walkRoot == null)) KeepRoot(root);
        var parts = (object[])Live.Get(model,"Bones");
        var skins = (object[])Live.Get(model,"Skins");
        fault = $"Missing active player {player}, bones {parts?.Length}, layers {skins?.Length}";
        Check(Live.Get(root,"activeInHierarchy") is true && parts.Length == 55 && skins.Length == 4);
        fault = $"Missing palette for player {player}";
        Check(Live.Alive(Live.Get(model,"Atlas")));
        int total = 0;
        for (int i = 0; i < skins.Length; ++i)
        {
            fault = $"Skin {i} missing mesh, inactive or missing shader";
            var renderer = skins[i];
            var go = Live.Get(renderer,"gameObject");
            var mesh = Live.Get(renderer,"sharedMesh");
            var hit = Live.Component(go,Unity("Collider"));
            var visible = Live.Get(renderer,"enabled");
            var shadow=Live.Get(renderer,"shadowCastingMode")?.ToString();
            bool headOnly = eye && i == 0;
            if (visible is not bool enabled || enabled == sitting ||
                (!sitting && (shadow==null || shadow=="Off" || (shadow=="ShadowsOnly")!=headOnly)))
            {
                fault = $"Eye mask actor={player} skin={i} enabled={Flag(visible)}";
                throw new InvalidOperationException();
            }
            Check(Live.Get(go,"activeInHierarchy") is true &&
                Live.Alive(mesh) && Live.Get(mesh,"vertexCount") is int count && count >= 100 &&
                Live.Same(Live.Get(renderer,"rootBone"),parts[0]) &&
                Live.Same(Live.Get(renderer,"sharedMaterial"),Live.Get(model,"Material")) &&
                (!Live.Alive(hit) || Live.Get(hit,"enabled") is false));
            total += (int)Live.Get(mesh,"vertexCount");
        }
        fault = $"Vertex count {total}";
        Check(total is >= 5000 and <= 65535);
        fault = "Displayed grip out of pose";
        Near(Position(parts[^1]),rig.CarryDisplay.World);
        fault = "Rendered pelvis out of pose";
        Near(Position(parts[0]),rig.Pelvis.World);
        fault = "Wrist L out of pose";
        Near(Position(parts[20]),rig.LeftWrist.World);
        fault = "Wrist R out of pose";
        Near(Position(parts[23]),rig.RightWrist.World);
        if (sitting) Near(Position(parts[0]),seat.Value.World);
        else if (player == Actor)
        {
            float height=Position(parts[0]).Y-pose.Value.Position.Y;
            fault = $"Pelvis height {Millimetres(height)} mm";
            Check(MathF.Abs(height-.925f) < .075f);
            fault = "Rendered pelvis heading disagrees with body yaw";
            Check(Live.TryPosition(Live.Get(parts[0],"eulerAngles"),out var rotation) &&
                MathF.Abs(MathF.IEEERemainder(rotation.Y-pose.Value.Yaw,360)) < .2f);
        }
        return root;
    }

    private Vec Sit(bool move)
    {
        fault = "Seat transition or passenger transform failed";
        var tr = Live.Get(vehicle,"transform");
        if (!move)
        {
            var state = new CrewState(Actor,Mode.Riding,Home,Ride,1,Origin);
            bus.Emit(state);
            observer.Emit(state);
            Check(!Live.Alive(body) || Live.Get(body,"activeSelf") is false);
            Check(Live.Get(port,"controller") == null);
        }
        else
        {
            var translated = Origin with { X=Origin.X+3 };
            Check(Live.Set(tr,"position",Live.Vector(translated)) &&
                Live.Set(tr,"eulerAngles",Live.Vector(new Vec(0,90,0))));
            view = view with { Position=translated };
            bus.Emit(view);
        }
        hand = null;
        seat = null;
        observer.Emit(view);
        Advance(observer);
        Check(seat is { Truck: var key, Seat: 1 } && key == Ride);
        var expected = Live.Call(tr,"TransformPoint",Live.Vector(seats.Layout.Passenger));
        Check(Live.TryPosition(expected,out var anchor));
        Near(seat.Value.World,anchor);
        seatedRoot = Avatar(true);
        return anchor;
    }

    private void TestWall(Vec actual)
    {
        fault = "wall geometry";
        var controller = Live.Get(port,"controller");
        int bodyLayer = Layer(body), obstacle = Layer(owned[1]);
        var physics = Unity("Physics");
        int ignore = Flag(Live.Call(physics,"GetIgnoreLayerCollision",bodyLayer,obstacle));
        int pair = Flag(Live.Call(physics,"GetIgnoreCollision",controller,wallCollider));
        int detect = Flag(Live.Get(controller,"detectCollisions"));
        wallDetails = $"body={bodyLayer} def={defaultLayer} box={obstacle} i20={ignore} pair={pair} detect={detect}";
        Check(bodyLayer == 2 && obstacle == 0 && defaultLayer == 0 && Live.Get(wallCollider,"enabled") is true &&
            Live.Get(wallCollider,"isTrigger") is false);
        float radius = (float)Live.Get(controller,"radius");
        float skin = (float)Live.Get(controller,"skinWidth");
        var bounds = Live.Get(wallCollider,"bounds");
        Check(Live.TryPosition(Live.Get(bounds,"min"),out var min));
        float gap = min.Z - actual.Z - radius;
        wallDetails += $" r={Millimetres(radius)} skin={Millimetres(skin)} gap={Millimetres(gap)}";
        Check(MathF.Abs(radius-ExitSolver.Radius) < .001f && MathF.Abs(min.Z-Origin.Z-2.55f) < .01f);
        fault = "wall stop";
        Check(actual.Z-Origin.Z is > 2 and < 2.38f);
        Check(port.CanStand(actual,ExitSolver.Radius,ExitSolver.Height) &&
            !port.CanStand(actual with { Z=min.Z },ExitSolver.Radius,ExitSolver.Height));
        fault = "direct move";
        var contact = port.MoveBody(new Vec(0,0,.8f));
        lastPosition = contact;
        float delta = contact.Z-actual.Z;
        var flags = Live.Get(controller,"collisionFlags");
        int hit = flags == null ? -1 : Convert.ToInt32(flags);
        wallDetails += $" dz={Millimetres(delta)} hit={hit}";
        // Ignore flags describe the native filter. The production port must still
        // prevent contact penetration even when the engine ignores this exact pair.
        Near(Position(Live.Get(body,"transform")),contact,.001f);
        Check(delta < .12f && delta >= -.05f && detect != 0 && contact.Z+radius <= min.Z+.001f &&
            port.CanStand(contact,ExitSolver.Radius,ExitSolver.Height));
    }

    private bool Sprint()
    {
        // Back away from the wall on the same controller. The 50 ms course
        // clock is independent of the number of host frames rendered per second.
        if (++sample == 1)
        {
            sprintStart = lastPosition.Value;
            walker.SetView(0,true,false);
        }
        bool moving = sample <= 8;
        course.Axes = moving ? new WalkAxes(0,-1,0,true) : default;
        var actual = Walk();
        fault = "Backpedal sprint, first-person yaw or stop";
        Check(walker.Grounded && MathF.Abs(pose.Value.Yaw) < .1f);
        Check(MathF.Abs(sprintStart.Z-actual.Z-Math.Min(sample,8)*.27f) < .07f);
        Check(moving ? pose.Value.SpeedMps is > 5.1f and <= 5.41f : pose.Value.SpeedMps < .05f);
        if (sample == 4) Avatar(false,true);
        if (moving) return false;
        takeoff = actual;
        return true;
    }

    private bool Jump()
    {
        // Keep Jump pressed for 1.15 s. The free arc takes roughly 0.62 s.
        // Give a new low beam three frames to enter the broadphase before
        // pressing again. All contacts use the production Unity adapter.
        ++sample;
        if (sample > 39) return BlockedLanding(sample-42);
        bool low = sample > 26;
        course.Axes = new WalkAxes(0,0,0,Jump:sample <= 23 || low);
        var actual = Walk(true);
        float rise = actual.Y-takeoff.Y;
        fault = "Stationary jump drift";
        Check(MathF.Abs(actual.Z-takeoff.Z) < .04f && pose.Value.SpeedMps < .05f);
        if (!low)
        {
            float t = sample*.05f;
            fault = $"Free flight or repeated takeoff n={sample} y={Millimetres(rise)}";
            Check(MathF.Abs(rise-MathF.Max(0,5.6f*t-9*t*t)) < .08f);
            if (!walker.Grounded) Check(!landed && sample <= 14);
            else
            {
                Check(sample >= 12);
                landed = true;
            }
            peak = MathF.Max(peak,rise);
            if (sample == 6) Avatar(false,true);
            if (sample == 23)
            {
                Check(landed && peak is > .79f and < .94f);
                beam = Create("Beam",takeoff with { Y=takeoff.Y+ExitSolver.Height+.44f },new Vec(2,.2f,2));
            }
            if (sample == 26)
            {
                fault = "Low beam clearance";
                Check(port.CanStand(takeoff,ExitSolver.Radius,ExitSolver.Height) &&
                    !port.CanStand(takeoff with { Y=takeoff.Y+.4f },ExitSolver.Radius,ExitSolver.Height));
            }
            return false;
        }
        fault = $"Ceiling or landing n={sample} y={Millimetres(rise)}";
        Check(rise is >= -.07f and <= .35f);
        clippedPeak = MathF.Max(clippedPeak,rise);
        if (sample < 39) return false;
        Check(clippedPeak > .15f && walker.Grounded && MathF.Abs(rise) < .07f);
        fault = "Prepare landing obstacle";
        Check(Live.Invoke(beam,"SetActive",out _,false));
        jumpController = Live.Get(port,"controller");
        // A 200 ms walking jump followed by air braking travels ~0.70 m.
        // The box begins 0.12 m ahead of that mark, outside the floor ray
        // but overlapping the leading edge of the descending capsule.
        Create("Toe",takeoff with { Y=takeoff.Y+.19f, Z=takeoff.Z+.87f },new Vec(1,.38f,.10f));
        return false;
    }

    private bool BlockedLanding(int step)
    {
        // Release the previous jump and let the new collider settle for three frames.
        course.Axes = new WalkAxes(0,step is >= 1 and <= 4 ? 1 : 0,0,Jump:step==1);
        var actual = Walk(true);
        var trace = walker.Traversal;
        float forward = actual.Z-takeoff.Z, rise = actual.Y-takeoff.Y;
        fault = $"Toe n={step} dz={Millimetres(forward)} y={Millimetres(rise)} blocked={blockedAt}";
        Check(step <= 30 && ReferenceEquals(jumpController,Live.Get(port,"controller")));
        Check(port.TryFloor(actual,out var floor) && ExitSolver.Walkable(floor) &&
            MathF.Abs(floor.Height-takeoff.Y)<.025f && rise>=-.04f &&
            port.CanStand(actual,ExitSolver.Radius,ExitSolver.Height));
        if (step <= 0)
        {
            Near(actual,takeoff);
            if (step == 0)
            {
                var toe = takeoff with { Z=takeoff.Z+.70f };
                Check(port.TryFloor(toe,out var under) && MathF.Abs(under.Height-takeoff.Y)<.025f &&
                    !port.CanStand(toe,ExitSolver.Radius,ExitSolver.Height) &&
                    port.CanStand(toe with { Y=toe.Y+.34f },ExitSolver.Radius,ExitSolver.Height));
            }
            return false;
        }
        if (step==6) Check(rise is > .79f and < .94f);
        if (trace.Phase==TraversalPhase.Airborne && trace.Reason=="Clearance")
        {
            Check(!setBack && step>=11 && !walker.Grounded && forward is > .62f and < .78f &&
                rise is > .19f and < .34f && pose.Value.SpeedMps<.05f);
            Near(trace.LastSafeFeet,takeoff);
            if (blockedAt==0) { blockedAt=step; pinned=actual; }
            Near(actual,pinned,.005f);
            blockedMs=(step-blockedAt)*50;
            return false;
        }
        if (blockedAt==0)
        {
            Check(!walker.Grounded && trace.Phase==TraversalPhase.Airborne && step<=14);
            return false;
        }
        Check(blockedMs>=400 && pose.Value.SpeedMps<.05f);
        Near(actual,takeoff,.045f);
        Check(ReferenceEquals(walkRoot,Avatar(false,true)));
        if (!setBack)
        {
            setBack=true;
            return false;
        }
        Check(walker.Grounded && trace.Phase==TraversalPhase.Grounded);
        return true;
    }

    private bool CrouchCourse()
    {
        // Walk back under the middle beam, away from the previous toe test.
        // Side bays check both limits without changing the actor's position.
        int n=++sample;
        var middle=takeoff with { Z=takeoff.Z-1.30f };
        var low=middle with { X=middle.X-2.40f };
        var high=middle with { X=middle.X+2.40f };
        if (n==1)
        {
            void Beam(string name,Vec at,float height) =>
                Create(name,at with { Y=at.Y+height+.06f },new Vec(2,.12f,1.40f));
            Beam("Low",low,1.18f);
            Beam("Crawl",middle,1.50f);
            Beam("Clear",high,1.95f);
        }
        if (n==4)
        {
            fault="Crouch bay clearance";
            bool Fits(Vec at,float height) => port.CanStand(at,ExitSolver.Radius,height);
            Check(!Fits(low,1.27f) && !Fits(low,1.82f) && Fits(middle,1.27f) &&
                !Fits(middle,1.82f) && Fits(high,1.27f) && Fits(high,1.82f));
            bus.Emit(new CrouchToggle());
        }
        if (n==21 || n==41) bus.Emit(new CrouchToggle());
        course.Axes=new WalkAxes(0,n is >=4 and <=19 ? -1 : n is >=24 and <=39 ? 1 : 0,0,
            Sprint:n==21,Jump:n==21);
        var actual=Walk();
        var controller=Live.Get(port,"controller");
        fault=$"Crouch n={n} dz={Millimetres(actual.Z-takeoff.Z)}";
        Check(ReferenceEquals(controller,jumpController) && walker.Grounded);
        if (n is >=4 and <=40) Check(pose.Value.Crouched);
        if (n is >=20 and <=23) Check(actual.Z-takeoff.Z is < -.85f and > -1.15f && pose.Value.SpeedMps<.05f);
        float height=pose.Value.Crouched ? 1.27f : 1.82f;
        Check(Live.Get(controller,"height") is float h && MathF.Abs(h-height)<.002f &&
            Live.Get(controller,"radius") is float radius && MathF.Abs(radius-.30f)<.002f &&
            Live.TryPosition(Live.Get(controller,"center"),out var center) &&
            MathF.Abs(center.Y-height/2)<.002f);
        if (n<47) return false;
        Near(actual,takeoff,.05f);
        Check(!pose.Value.Crouched && !recovery);
        return true;
    }

    private void TestEyes()
    {
        const int peer = 19;
        var friend = new Truck(73,1);
        var nearby = takeoff with { X=takeoff.X-2 };
        bus.Emit(new CrewState(peer,Mode.Walking,friend,friend,-1,nearby));
        bus.Emit(new RemotePose(new Pose(peer,nearby,90,0,false)));
        course.Axes = default;
        walker.SetView(90,true,false);
        Walk();
        fault = "Standing turn or local eye mask";
        Check(MathF.Abs(pose.Value.Yaw-90) < .1f);
        Check(ReferenceEquals(walkRoot,Avatar(false,true)));
        retired.Add(Avatar(false,false,peer));
        walker.SetView(90,false,false);
        Check(ReferenceEquals(walkRoot,Avatar(false)));
        bus.Emit(new MemberLeft(peer,friend));
        walker.SetView(90,true,false);
        Check(ReferenceEquals(walkRoot,Avatar(false,true)));
    }

    private string Failure(int frame)
    {
        string detail = $"f={frame} {fault}";
        if (next == 3 && wallDetails != null) return detail + " " + wallDetails;
        if (next is < 1 or > 6) return detail;
        try
        {
            var controller = Live.Get(port,"controller");
            detail += $" err={portFault} home={Flag(recovery)} pose={Flag(pose.HasValue)} hand={Flag(hand.HasValue)}";
            detail += $" floor={Flag(Live.Alive(owned[0]))} wall={Flag(Live.Alive(owned[1]))}";
            detail += $" body={Flag(Live.Alive(body))} ctl={Flag(Live.Alive(controller))}";
            if (lastPosition is Vec p)
                detail += $" mm={Millimetres(p.X-feet.X)}/{Millimetres(p.Y-feet.Y)}/{Millimetres(p.Z-feet.Z)}";
        }
        catch (Exception) { detail += " flags unavailable"; }
        return detail.Length <= 160 ? detail : detail[..160];
    }

    public bool Step(int frame, Action<string,bool,string> report)
    {
        if (finished) return true;
        void Pass(string detail)
        {
            report(Ids[next++],true,detail);
            sample = 0;
        }
        try
        {
            if (start < 0) { start = frame; Setup(); return false; }
            int elapsed = frame-start;
            if (elapsed < 3) return false;
            if (next == 0)
            {
                Ground();
                Pass("Floor and void rays, clear right exit and blocked wall capsule verified");
            }
            if (next <= 3)
            {
                var actual = Walk();
                if (next == 1)
                {
                    walkRoot = Avatar(false);
                    Pass("Walking rig, glove, active renderers and disabled decorative colliders verified");
                }
                if (next == 2 && elapsed >= 15)
                {
                    fault = "Controller did not advance on level ground";
                    Check(actual.Z-feet.Z > 1 && actual.Z-feet.Z < 1.8f);
                    Pass("Production walker and Unity controller advanced over 1 m on the floor");
                }
                if (elapsed < 37) return false;
                TestWall(actual);
                Pass("Port blocked 0.8m move " + wallDetails);
                return false;
            }
            if (next == 4)
            {
                if (Sprint()) Pass($"Backward sprint mm={Millimetres(sprintStart.Z-takeoff.Z)} in 400 ms, fixed facing and stop");
                return false;
            }
            if (next == 5)
            {
                if (Jump()) Pass($"Jump mm={Millimetres(peak)}, beam mm={Millimetres(clippedPeak)}, toe mm={Millimetres(pinned.Y-takeoff.Y)} blocked {blockedMs} ms, same controller grounded at takeoff");
                return false;
            }
            if (next == 6)
            {
                if (!CrouchCourse()) return false;
                TestEyes();
                Pass("Three clearances, crouch, blocked stand and rise. Local head shadow only, jacket and peer visible");
                var before = Sit(false);
                var after = Sit(true);
                Check(Vector3.Distance(V(before),V(after)) > 2);
                Pass("Seated pelvis followed translated and rotated Unity cab, walking body released");
                Release();
                releasedAt = frame;
                return false;
            }
            if (frame-releasedAt < 3) return false;
            fault = "Owned walker, avatar or course cleanup failed";
            Check(!releaseFailed && retired.Count >= 8 && retired.TrueForAll(o => !Live.Alive(o)));
            Pass("Walker, local and remote rigs, seated root and owned course objects destroyed");
            finished = true;
        }
        catch (Exception)
        {
            if (next < Ids.Length)
            {
                string detail = Failure(frame);
                report(Ids[next++],false,detail);
            }
            while (next < Ids.Length) report(Ids[next++],false,"Prerequisite failed, check could not complete");
            finished = true;
            Release();
        }
        return finished;
    }

    private void Release()
    {
        if (released) return;
        released = true;
        retired.AddRange(owned);
        if (body != null) retired.Add(body);
        if (walkRoot != null) retired.Add(walkRoot);
        if (seatedRoot != null) retired.Add(seatedRoot);
        void Attempt(Action action)
        {
            try { action(); } catch (Exception) { releaseFailed = true; }
        }
        Attempt(() => walker?.Dispose());
        Attempt(() => port?.Dispose());
        Attempt(() => seats?.Dispose());
        Attempt(() => observer?.Dispose());
        Attempt(() => bus?.Dispose());
        foreach (var item in owned) Attempt(() =>
        {
            if (!Live.Alive(item)) return;
            Live.Invoke(item,"SetActive",out _,false);
            Check(Live.Invoke(Unity("Object"),"Destroy",out _,item) ||
                Live.Invoke(Unity("Object"),"Destroy",out _,item,0f));
        });
    }

    public void Dispose() { finished = true; Release(); }
}
