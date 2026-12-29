using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Foot
{
    // Synthetic ground for the shared offline fixture only.
    public sealed class FlatGround : IFootGround
    {
        private float? height;

        public bool TryFloor(Vec near, out Floor floor)
        {
            // A synthetic course may be far above sea level. Anchor its plane
            // once so a jumping actor cannot pull the floor up with their feet.
            height ??= near.Y;
            floor = new Floor(height.Value, 1);
            return true;
        }
        public bool CanStand(Vec feet, float radius, float height) => true;
    }

    public sealed partial class WalkerModule : IModule
    {
        private sealed class Actor
        {
            public CrewState State;
            public readonly HumanRig Rig;
            public readonly RemoteMotion Remote = new();
            public bool Visible;
            public Truck? Hook;
            public long RetryBody;
            public bool Started,Warned,Crouched;
            public long LastCheck = -1000;
            public long LastPose;
            public Vec WalkFeet;
            public Pose Displayed;
            public Flight Fall;
            public uint LastFall;
            public Vec? BedBoots;
            public long RetryVisual;

            public Actor(int player) => Rig = new HumanRig(player);
        }
        private readonly List<IDisposable> subscriptions = new();
        private readonly Dictionary<Truck, TruckView> trucks = new();
        private readonly Dictionary<int, Actor> actors = new();
        private readonly Dictionary<(Truck, int), SeatPose> seats = new();
        private readonly Dictionary<(Truck, int), CabinSeat> cabin = new();
        private readonly FootMotor motor = new();
        private readonly IFootGround configured;
        private IFootGround ground,trail;
        private IWalkingInput input;
        private IFootPort port;
        private ICrew crew;
        private bool ownsPort, suspended;
        private (float Yaw,bool FirstPerson,bool Steer)? view;
        private (bool Sprint,bool Jump)? modifiers;
        private bool blockSprint, blockJump;
        private int? bodyOwner;
        private long pendingUntil;
        private string lastError;

        public WalkerModule() { }
        public WalkerModule(IFootGround ground) => configured = ground;

        public void Bind(ICrew bus)
        {
            if (crew != null) throw new InvalidOperationException("Walker already bound.");
            crew = bus ?? throw new ArgumentNullException(nameof(bus));
            var services = bus as IServiceProvider;
            ground = configured ?? services?.GetService(typeof(IFootPort)) as IFootPort ??
                services?.GetService(typeof(IFootGround)) as IFootGround;
            if (ground == null)
            {
                if (UnityFootPort.InGame)
                {
                    ground = new UnityFootPort(bus);
                    ownsPort = true;
                }
                else ground = new FlatGround();
            }
            port = ground as IFootPort;
            trail=ground;
            if (port is UnityFootPort unity)
            {
                unity.Tracked=trucks;
                unity.Doors=cabin;
                trail=new WalkTerrain(unity);
            }
            motor.Dropped=bus.Emit;
            motor.SeatClear=SeatClear;
            motor.Moved=bus.Emit;
            motor.Released=bus.Emit;
            input = services?.GetService(typeof(IWalkingInput)) as IWalkingInput ?? port;
            subscriptions.Add(bus.On<Reset>(_ => Clear()));
            subscriptions.Add(bus.On<TruckView>(Track));
            subscriptions.Add(bus.On<TruckLost>(lost => Forget(lost.Truck)));
            subscriptions.Add(bus.On<SeatPose>(PlaceSeat));
            subscriptions.Add(bus.On<CabinSeat>(LearnDoor));
            subscriptions.Add(bus.On<CrewState>(UpdateState));
            subscriptions.Add(bus.On<MemberLeft>(left =>
            {
                Forget(left.Home);
                if (!actors.TryGetValue(left.Player, out var actor) || actor.State.Home != left.Home) return;
                if (bodyOwner == left.Player) ReleaseBody();
                CancelFall(actor);
                Hide(actor);
                actors.Remove(left.Player);
            }));
            subscriptions.Add(bus.On<RemotePose>(Receive));
            subscriptions.Add(bus.On<FallStart>(BeginRemote));
            subscriptions.Add(bus.On<FallSample>(CorrectRemote));
            subscriptions.Add(bus.On<RedrawFall>(RedrawRemote));
            subscriptions.Add(bus.On<FallRecovery>(EndRemote));
            subscriptions.Add(bus.On<FallDeclined>(DeclineFall));
            // HookModule drops the local line at cancel time. A round trip for
            // the decision must not re-draw a held hook without its line.
            subscriptions.Add(bus.On<Intent>(intent =>
            {
                if (intent.Kind == ActionKind.CancelHook &&
                    actors.TryGetValue(bus.Current.Me, out var me) && me.Hook == intent.Truck)
                    me.Hook = null;
            }));
            subscriptions.Add(bus.On<Decision>(Decide));
            subscriptions.Add(bus.On<WinchReadback>(Cable));
            subscriptions.Add(bus.On<Input>(Handle));
            subscriptions.Add(bus.On<CrouchToggle>(_ => Toggle()));
            subscriptions.Add(bus.On<BedToggle>(_ => ToggleBed()));
            subscriptions.Add(bus.On<GripHold>(GripInput));
            subscriptions.Add(bus.On<Frame>(Tick));
        }

        private void Toggle()
        {
            if (suspended || bodyOwner!=crew.Current.Me || !actors.TryGetValue(crew.Current.Me,out var actor) ||
                actor.State.Mode!=Mode.Walking || crew.Current.NowMs<pendingUntil) return;
            try
            {
                if (motor.Pose.BedSeated || motor.Pose.Grip!=default) return;
                if (!motor.Toggle(trail,port))
                {
                    Notify(motor.Pose.Crouched ? "Not enough headroom to stand." : "Wait for stable footing.");
                    return;
                }
                AcceptStance(actor,motor.Pose.Crouched);
            }
            catch (Exception error)
            {
                ReleaseBody();
                actor.RetryBody=crew.Current.NowMs+250;
                Report(error);
            }
        }

        private void AcceptStance(Actor actor,bool crouched)
        {
            if (actor.Crouched==crouched) return;
            actor.Crouched=crouched;
            crew.Emit(new StanceChanged(actor.State.Player,crouched));
        }

        public bool Grounded => bodyOwner.HasValue && motor.Grounded;
        public bool ResolveSupport(RideContact contact,out Vec world,out Vec normal,out Vec velocity)
        {
            world=normal=velocity=default;
            if (trail is not IRideGround deck || !trucks.ContainsKey(contact.Truck) ||
                !DeckPoint.Plausible(contact) || !deck.Locate(contact,out var point) ||
                point.Contact.Truck!=contact.Truck || !FootMath.Valid(point.World) ||
                !ExitSolver.Walkable(new Floor(point.World.Y,point.Normal.Y)) ||
                !(FootMath.DistanceSquared(point.Velocity,default)<=10000)) return false;
            world=point.World;
            normal=point.Normal;
            velocity=point.Velocity;
            return true;
        }

        public bool TryWaterSurface(Vec near,out float y)
        {
            y=0;
            if (ground is not IWaterSurface water || !FootMath.Valid(near) ||
                !water.TryWaterSurface(near,out var level) || !float.IsFinite(level)) return false;
            y=level;
            return true;
        }
        private long nextShoreCheck;
        private bool shore;
        public bool CanClimbShore
        {
            get
            {
                if (!bodyOwner.HasValue || suspended || motor.Pose.Water!=WaterMotion.Swimming) return false;
                if (crew.Current.NowMs<nextShoreCheck) return shore;
                nextShoreCheck=crew.Current.NowMs+150;
                var pose=motor.Pose;
                var forward=FootMath.Offset(default,view?.Yaw ?? pose.Yaw,0,0,1);
                return shore=motor.Shore(trail,pose.Position,forward,pose.Carrying,out _,out _);
            }
        }
        public ISurfaceProbe Surfaces => port as ISurfaceProbe;
        public TraversalSample Traversal => bodyOwner.HasValue ? motor.Traversal : default;
        public Func<CrewState,Func<Intent?>,bool> PrepareExit { get; set; }
        public Action<string> Notice { get; set; }
        public Vec? EmergencyGround { get; private set; }
        public Action<HumanRig,float,float,float> SetFooting { get; set; }
        public Action<HumanRig,FootingSample> SetContacts { get; set; }
        public Action<HumanRig,Pose> PrepareEquipment { get; set; }

        // The local view can arrive after this frame's simulation. Change the
        // obstructing renderers immediately so a view toggle never flashes a face.
        public void SetView(float yaw,bool firstPerson,bool steer,float pitch=0)
        {
            if (!float.IsFinite(yaw)) return;
            view=(yaw%360,firstPerson,steer);
            gripPitch=float.IsFinite(pitch) ? pitch : 0;
            if ((bodyOwner ?? (Fallen ? crew.Current.Me : (int?)null)) is int player && port is UnityFootPort unity)
            {
                try { unity.SetEyeView(player,firstPerson); }
                catch (Exception error) { Report(error); Hide(actors[player]); }
            }
        }

        public void SetModifiers(bool sprint,bool jump) => modifiers=(sprint,jump);

        public void Suspend()
        {
            suspended=true;
            blockSprint=blockJump=true;
            GripInput(default);
            motor.StopInput();
        }
        public void Resume() => suspended = false;

        public bool TryGetHuman(int player, out HumanRig rig)
        {
            rig = actors.TryGetValue(player,out var actor) && actor.Visible ? actor.Rig : null;
            return rig != null;
        }

        private void Forget(Truck key)
        {
            trucks.Remove(key);
            for (int i=0;i<=3;i++)
            {
                seats.Remove((key,i));
                cabin.Remove((key,i));
            }
            foreach (var actor in actors.Values)
                if (actor.State.Mode!=Mode.Walking && actor.State.Current==key) Hide(actor);
            if (offer.Truck==key) offer=default;
            if (motor.Pose.Grip!=default && motor.Pose.Grip.Truck==key) motor.DropGrip(true);
            if (motor.Pose.Support!=default && motor.Pose.Support.Truck==key) motor.LoseDeck();
        }

        private void Track(TruckView view)
        {
            if (view.Truck.Generation == 0) return;
            // A replaced vehicle must not provide a stale exit or seat transform.
            foreach (var key in trucks.Keys)
                if (key.NetworkId == view.Truck.NetworkId && key != view.Truck)
                    Forget(key);
            trucks[view.Truck]=view;
        }

        private void UpdateState(CrewState state)
        {
            if (state.Player < 0 || state.Home.Generation == 0 || !FootMath.Valid(state.Position) ||
                (state.Mode switch
                {
                    Mode.Driving => state.Seat!=0 || state.Home!=state.Current,
                    Mode.Riding => state.Seat is <1 or >3 || state.Current.Generation==0 || state.Home==state.Current,
                    Mode.Walking => state.Seat!=-1,
                    _ => true
                })) return;
            if (!actors.TryGetValue(state.Player,out var actor)) actors[state.Player]=actor=new Actor(state.Player);
            var prior=actor.State;
            actor.State=state;
            if (prior.Player == state.Player && prior.Mode == state.Mode && prior.Seat == state.Seat &&
                prior.Current == state.Current && prior.Home == state.Home) return;
            if (state.Player == crew.Current.Me)
            {
                pendingUntil=0;
                AcceptStance(actor,false);
                EmergencyGround=null;
                if (state.Mode!=Mode.Walking) view=null;
                // The same recovery must warn again on a new local trip.
                else lastError=null;
                blockSprint=blockJump=true;
            }
            if (state.Player == bodyOwner) ReleaseBody();
            CancelFall(actor);
            actor.Displayed=default;
            if (prior.Home!=state.Home) actor.LastFall=0;
            Hide(actor);
            actor.Started=actor.Warned=actor.Crouched=false;
            actor.RetryBody=0;
            actor.LastCheck=-1000;
            actor.LastPose=crew.Current.NowMs;
            actor.WalkFeet=state.Position;
            actor.BedBoots=null;
            actor.Hook=null;
            if (state.Mode == Mode.Walking)
                actor.Remote.Start(new Pose(state.Player,state.Position,0,0,false));
        }

        private void Receive(RemotePose packet)
        {
            var pose=packet.Value;
            if (pose.Player == crew.Current.Me || !actors.TryGetValue(pose.Player,out var actor) ||
                actor.State.Mode != Mode.Walking || actor.Fall!=null) return;
            try
            {
                if (pose.BedSeated && (!pose.Crouched || pose.Carrying || pose.Grip!=default ||
                    pose.Support==default || pose.Water!=WaterMotion.Dry)) return;
                if (pose.Grip.Part==GripPart.RoofEdge && !pose.Hanging ||
                    pose.Hanging && (pose.Grip==default || pose.Crouched || pose.Support!=default) ||
                    pose.Grip!=default && (!GripPoint.Plausible(pose.Grip) || pose.Carrying ||
                        pose.Water!=WaterMotion.Dry || pose.Support!=default && pose.Support.Truck!=pose.Grip.Truck)) return;
                if (pose.Hanging)
                {
                    if (!Resolve(pose.Grip,out var point)) return;
                    float allowance=.65f+MathF.Min(5,.32f*MathF.Sqrt(FootMath.DistanceSquared(default,point.Velocity)));
                    if (FootMath.DistanceSquared(pose.Position,point.Hang)>allowance*allowance) return;
                }
                if (actor.Remote.Accept(pose,crew.Current.NowMs,trail))
                {
                    actor.LastPose=crew.Current.NowMs;
                    actor.WalkFeet=pose.Position;
                    actor.Crouched=pose.Crouched;
                }
            }
            catch (Exception error) { Report(error); }
        }

        // E emits seat transforms during Frame. Nested messages dispatch after Frame, so
        // waiting until the next Tick would visibly trail a moving truck by one frame.
        private void PlaceSeat(SeatPose seat)
        {
            if (seat.Seat is <0 or >3 || seat.Truck.Generation==0) return;
            bool valid=FootMath.Valid(seat.World) && FootMath.Valid(seat.EulerDegrees) &&
                (seat.Seat<2 || cabin.ContainsKey((seat.Truck,seat.Seat)) &&
                    trucks.TryGetValue(seat.Truck,out var truck) &&
                    FootMath.DistanceSquared(truck.Position,seat.World)<=36);
            if (valid) seats[(seat.Truck,seat.Seat)]=seat;
            else seats.Remove((seat.Truck,seat.Seat));
            foreach (var actor in actors.Values)
            {
                var state=actor.State;
                if (state.Mode==Mode.Walking || state.Current!=seat.Truck || state.Seat!=seat.Seat) continue;
                if (!valid || !trucks.ContainsKey(seat.Truck)) { Hide(actor); continue; }
                actor.Rig.Sit(seat,crew.Current.DeltaSeconds);
                Show(actor);
            }
        }

        private void Decide(Decision decision)
        {
            var request=decision.Request;
            if (request.Epoch != crew.Current.Epoch || !actors.TryGetValue(request.Sender,out var actor)) return;
            var intent=request.Intent;
            if (request.Sender == crew.Current.Me && intent.Kind is ActionKind.Exit or ActionKind.ReturnHome)
                pendingUntil=0;
            if (!decision.Accepted || actor.State.Mode != Mode.Walking) return;
            if (intent.Kind == ActionKind.TakeHook)
            {
                actor.Hook=intent.Truck;
                actor.Rig.Reach(intent.Target.World);
            }
            else if (intent.Kind == ActionKind.CancelHook && actor.Hook == intent.Truck)
                actor.Hook=null;
            else if (intent.Kind == ActionKind.Clip && intent.Ref==0)
                actor.Rig.Reach(intent.Target.World);
            else if (intent.Kind is ActionKind.Clip or ActionKind.Plant)
                actor.Rig.Reach();
        }

        private void Cable(WinchReadback cable)
        {
            if (!cable.Attached) return;
            foreach (var actor in actors.Values)
                if (actor.Hook == cable.Truck) actor.Hook=null;
        }

        private void LearnDoor(CabinSeat row)
        {
            var key=(row.Truck,row.Seat);
            int side=row.Seat%2==0 ? -1 : 1;
            if (row.Truck.Generation==0 || row.Seat is <0 or >3 || !FootMath.Valid(row.LocalPosition) ||
                !FootMath.Valid(row.LocalDoor) || !FootMath.Valid(row.LocalView) ||
                row.LocalDoor.X*side is <.45f or >2.25f || MathF.Abs(row.LocalDoor.Z)>3 ||
                FootMath.DistanceSquared(row.LocalDoor,row.LocalPosition)>6.25f)
            {
                cabin.Remove(key);
                if (row.Seat>=2) seats.Remove(key);
                return;
            }
            cabin[key]=row;
        }

        private bool Layout(CrewState state,out TruckView truck,out ExitLayout layout)
        {
            layout=default;
            if (!trucks.TryGetValue(state.Current,out truck) || !(MathF.Abs(truck.SpeedMps)<=ExitSolver.SpeedLimit))
                return false;
            if (port!=null)
            {
                if (!port.TryLayout(truck,out layout)) return false;
            }
            else
            {
                seats.TryGetValue((state.Current,state.Seat),out var seat);
                var angles=seat.EulerDegrees;
                layout=new ExitLayout(truck.Position,angles.Y) { Pitch=angles.X,Roll=angles.Z };
            }
            // Front exits retain measured tire clearance and the original
            // fallback. A rear passenger must have a real rear sill.
            if (state.Seat<2) return true;
            if (!cabin.TryGetValue((state.Current,state.Seat),out var row)) return false;
            layout=layout with {DoorForward=row.LocalDoor.Z,
                DoorDistance=MathF.Max(layout.DoorDistance,MathF.Abs(row.LocalDoor.X)+ExitSolver.Radius+.20f)};
            return true;
        }

        private bool Unoccupied(Vec feet) => Unoccupied(feet,null);
        private bool Unoccupied(Vec feet,int? except)
        {
            // Unity's local controller is on Ignore Raycast. Other players
            // use rendered rigs without colliders. Check both explicitly.
            foreach (var actor in actors.Values)
            {
                if (actor.State.Mode!=Mode.Walking || actor.State.Player==except) continue;
                var p=actor.WalkFeet;
                if (actor.BedBoots is Vec boots && SeatDistance(feet,p,boots)<.36f) return false;
                if (feet.Y>=p.Y+ExitSolver.BodyHeight(actor.Crouched) || p.Y>=feet.Y+ExitSolver.Height) continue;
                float x=feet.X-p.X,z=feet.Z-p.Z;
                if (x*x+z*z<4*ExitSolver.Radius*ExitSolver.Radius) return false;
            }
            return true;
        }

        public bool ValidateExit(int player,Truck truck,int seat,Vec feet,bool emergency)
        {
            if (crew==null || !crew.Current.IsHost || !actors.TryGetValue(player,out var actor) ||
                actor.State.Mode==Mode.Walking || actor.State.Current!=truck || actor.State.Seat!=seat) return false;
            try
            {
                if (!Layout(actor.State,out var view,out var layout)) return false;
                RefreshOccupants(view);
                if (emergency && ExitSolver.Find(view,seat,layout,ground,out _,false,Unoccupied).Safe) return false;
                return ExitSolver.Validate(view,seat,layout,ground,feet,emergency,Unoccupied);
            }
            catch (Exception error) { Report(error); return false; }
        }

        private ExitCheck Check(Actor actor)
        {
            var state=actor.State;
            var result = new ExitCheck(state.Current, state.Seat, false, default);
            actor.LastCheck=crew.Current.NowMs;
            bool local=state.Player==crew.Current.Me;
            if (local) EmergencyGround=null;
            try
            {
                if (Layout(state,out var truck,out var layout))
                {
                    RefreshOccupants(truck);
                    result=ExitSolver.Find(truck,state.Seat,layout,ground,out _,false,Unoccupied);
                    if (local && !result.Safe)
                    {
                        var alternate=ExitSolver.Find(truck,state.Seat,layout,ground,out _,true,Unoccupied);
                        if (alternate.Safe) EmergencyGround=alternate.Ground;
                    }
                }
            }
            catch (Exception error) { Report(error); }
            crew.Emit(result);
            return result;
        }

        private void Notify(string reason)
        {
            crew.Report("Foot",reason);
            Notice?.Invoke(reason);
        }

        public bool EmergencyExit() => crew!=null && EmergencyGround is Vec preview &&
            !suspended && crew.Current.NowMs>=pendingUntil && actors.TryGetValue(crew.Current.Me,out var actor) &&
            actor.State.Mode!=Mode.Walking && RequestExit(actor,preview);

        private bool RequestExit(Actor actor,Vec? preview)
        {
            var self=actor.State;
            bool emergency=preview.HasValue;
            if (!emergency && !Check(actor).Safe)
            {
                Notify(EmergencyGround.HasValue ? "Door blocked. Hold Use for the marked safe exit." :
                    "No safe exit. Stop and reposition the truck or use vehicle recovery.");
                return false;
            }

            // The brake can take several simulation ticks. A menu, a
            // different vehicle or a blocked door invalidates this press.
            Intent? Fresh()
            {
                if (suspended || !actors.TryGetValue(crew.Current.Me,out var current) || current!=actor ||
                    current.State.Mode!=self.Mode || current.State.Home!=self.Home ||
                    current.State.Current!=self.Current || current.State.Seat!=self.Seat) return null;
                var check=Check(actor);
                Vec? point=emergency ? EmergencyGround : check.Safe ? check.Ground : null;
                if (point is not Vec feet || preview is Vec old && FootMath.DistanceSquared(old,feet)>.04f) return null;
                pendingUntil=crew.Current.NowMs+1200;
                return new Intent(ActionKind.Exit,self.Current,self.Seat,new Target(0,TargetKind.None,feet),
                    Ref:emergency ? 1u : 0u);
            }
            if (PrepareExit!=null) return PrepareExit(self,Fresh);
            if (Fresh() is not Intent request) return false;
            crew.Emit(request);
            return true;
        }

        private void Handle(Input action)
        {
            if (!action.Held || suspended || crew.Current.NowMs < pendingUntil ||
                !actors.TryGetValue(crew.Current.Me, out var actor)) return;
            var self=actor.State;
            if (action.Kind == ActionKind.Exit && self.Mode != Mode.Walking)
                RequestExit(actor,null);
            else if (action.Kind == ActionKind.ReturnHome && self.Mode != Mode.Driving && trucks.ContainsKey(self.Home))
            {
                pendingUntil=crew.Current.NowMs+1200;
                crew.Emit(new Intent(ActionKind.ReturnHome, self.Home));
            }
        }

        private void Tick(Frame frame)
        {
            if (bodyOwner.HasValue && bodyOwner != frame.Me) ReleaseBody();
            // A scripted input provider owns its simulation clock. The lab can
            // advance several 50 ms samples in a single Unity render frame.
            if (input==port && port is UnityFootPort unity)
                frame=frame with { DeltaSeconds=unity.ScaledDelta(frame.DeltaSeconds) };
            foreach (var actor in actors.Values)
            {
                var state = actor.State;
                if (actor.Fall!=null)
                {
                    DisplayFall(actor,frame);
                    continue;
                }
                if (state.Mode != Mode.Walking)
                {
                    if ((frame.IsHost || frame.Me == state.Player) && frame.NowMs-actor.LastCheck>=100)
                        Check(actor);
                    if (!trucks.ContainsKey(state.Current) || !seats.TryGetValue((state.Current,state.Seat),out var seat))
                    {
                        Hide(actor);
                        continue;
                    }
                    if (actor.Visible) continue;
                    actor.Rig.Sit(seat,frame.DeltaSeconds);
                }
                else if (state.Player == frame.Me)
                {
                    if (frame.NowMs<actor.RetryBody) continue;
                    try
                    {
                        var pose=Advance(actor,frame);
                        actor.WalkFeet=pose.Position;
                        actor.BedBoots=Boots(pose);
                        AcceptStance(actor,pose.Crouched);
                        if (motor.HeadroomBlocked) Notify("Not enough headroom to stand.");
                        if (motor.Grounded) actor.Warned=false;
                        if (!actor.Warned && motor.Traversal.Reason=="Blocked")
                        {
                            actor.Warned=true;
                            Notify("Footing blocked. Move to clear ground or use Ctrl+Home.");
                        }
                        Prepare(actor.Rig,pose,motor.Grounded,motor.Traversal.Climb,motor.Brace);
                        actor.Rig.Walk(pose,frame.DeltaSeconds,motor.Travel,
                            !motor.Grounded && pose.Water!=WaterMotion.Swimming && motor.Traversal.Phase!=TraversalPhase.Mantle);
                        actor.Displayed=pose;
                        crew.Emit(new LocalPose(pose));
                        float eye=pose.BedSeated ? .77f : pose.Crouched ? 1.06f : 1.55f;
                        crew.Emit(new CameraTarget(pose.Position with { Y=pose.Position.Y+eye },
                            pose.BedSeated || pose.Grip!=default ? view?.Yaw ?? pose.Yaw : pose.Yaw));
                    }
                    catch (Exception error)
                    {
                        ReleaseBody();
                        // Do not move the player, issue a seat request or drop
                        // the cable when a local controller is unavailable.
                        actor.RetryBody=frame.NowMs+250;
                        Report(error);
                        continue;
                    }
                }
                else
                {
                    // A stationary walker refreshes every 400 ms. Retire a missing peer
                    // after a generous grace interval. The next valid pose restores it.
                    if (frame.NowMs-actor.LastPose>3000) { Hide(actor); continue; }
                    var pose=actor.Remote.Sample(frame.NowMs);
                    if (!FootMath.Valid(pose.Position)) continue;
                    // The ordered host decision also arrives in a late join snapshot.
                    // A delayed or lost motion sample must never undo pickup or cancel.
                    var brace=actor.Remote.Brace(pose.Position,frame.NowMs);
                    bool airborne=pose.Water!=WaterMotion.Swimming && actor.Remote.Airborne(frame.NowMs) && brace.Mantle==0;
                    pose=pose with { Carrying=actor.Hook.HasValue };
                    if (pose.Grip!=default)
                    {
                        pose=PeerGrip(pose);
                        actor.WalkFeet=pose.Position;
                        airborne=pose.Hanging;
                    }
                    if (pose.BedSeated)
                    {
                        pose=BedFacing(pose);
                        actor.WalkFeet=pose.Position;
                    }
                    actor.BedBoots=Boots(pose);
                    Prepare(actor.Rig,pose,!airborne && pose.Water!=WaterMotion.Swimming,actor.Remote.Climb,brace);
                    actor.Rig.Walk(pose,frame.DeltaSeconds,actor.Remote.Travel,airborne);
                    actor.Displayed=pose;
                }
                Show(actor);
            }
        }

        private void Prepare(HumanRig rig,Pose pose,bool grounded,float climb,FootingSample brace=default)
        {
            if (pose.Grip!=default && ResolveGrip(pose.Grip,out var point,out var normal,out var velocity))
                rig.SetGrip(pose.Grip,point,normal,velocity);
            if (PrepareEquipment!=null)
                try { PrepareEquipment(rig,pose); } catch (Exception e) { Report(e); }
            if (SetFooting==null && SetContacts==null) return;
            try
            {
                var contact=brace.Mantle>0 ? brace : grounded ? FootingSample.For(trail,pose,climb) : default;
                if (SetContacts!=null) SetContacts(rig,contact);
                else SetFooting(rig,contact.LeftRise,contact.RightRise,contact.Climb);
            }
            catch (Exception e) { Report(e); }
        }

        private void Show(Actor actor,bool publishHand=true)
        {
            if (crew.Current.NowMs<actor.RetryVisual) return;
            try
            {
                port?.Show(actor.Rig);
                actor.Visible=true;
                if (port is UnityFootPort unity)
                    unity.SetEyeView(actor.State.Player,(bodyOwner==actor.State.Player || actor.Fall?.Local==true)
                        && view?.FirstPerson==true);
                if (publishHand) crew.Emit(new Hand(actor.State.Player,actor.Rig.Hand));
            }
            catch (Exception error)
            {
                actor.RetryVisual=crew.Current.NowMs+1000;
                Report(error);
                Hide(actor);
            }
        }

        public void FixedSupport()
        {
            if (bodyOwner is not int player || motor.Pose.Support==default && motor.Pose.Grip==default ||
                !actors.TryGetValue(player,out var actor) || actor.State.Mode!=Mode.Walking) return;
            try
            {
                motor.Follow(trail,port,true);
                UpdateGrip(actor,crew.Current.NowMs,true);
                actor.WalkFeet=motor.Pose.Position;
            }
            catch (Exception error)
            {
                ReleaseBody();
                actor.RetryBody=crew.Current.NowMs+250;
                Report(error);
            }
        }

        private Pose Advance(Actor actor,Frame frame)
        {
            var state=actor.State;
            if (bodyOwner != frame.Me)
            {
                var feet=actor.WalkFeet;
                float yaw;
                if (actor.Started)
                {
                    if (!motor.RecoverWater(ground,feet) &&
                        !FootMotor.TrySupport(ground,feet,motor.Traversal.LastSafeFeet,out feet,ExitSolver.BodyHeight(actor.Crouched)))
                        throw new InvalidOperationException("Waiting for clear footing. Ctrl+Home returns to your truck.");
                    yaw=motor.Pose.Yaw;
                }
                else
                {
                    if (!FootMath.Valid(feet) || !ground.TryFloor(feet,out var floor) ||
                        !ExitSolver.Walkable(floor) || MathF.Abs(feet.Y-floor.Height)>ExitSolver.MaxStep ||
                        !ExitSolver.Supported(ground,feet with {Y=floor.Height}) ||
                        !ground.CanStand(feet,ExitSolver.Radius,ExitSolver.Height))
                        throw new InvalidOperationException("Waiting for the approved exit to clear. Ctrl+Home returns to your truck.");
                    yaw=trucks.TryGetValue(state.Current,out var truck) ?
                        MathF.Atan2(feet.X-truck.Position.X,feet.Z-truck.Position.Z)*180/MathF.PI : 0;
                    feet=feet with { Y=floor.Height };
                }
                motor.Start(frame.Me,feet,yaw,actor.Crouched);
                bodyOwner=frame.Me;
                FootMotor.BindBody(port,feet,ExitSolver.BodyHeight(actor.Crouched));
                actor.Started=true;
            }
            var axes=suspended ? default : input?.ReadAxes() ?? default;
            // Injected IWalkingInput providers own their heading and buttons.
            // Keyboard and stick input follow the independent view, even in orbit.
            if (!suspended && input==port)
            {
                if (view.HasValue) axes=axes with { CameraYaw=view.Value.Yaw };
                if (modifiers.HasValue)
                    axes=axes with { Sprint=modifiers.Value.Sprint || port is UnityFootPort { StickSprint:true },
                        Jump=modifiers.Value.Jump };
                blockSprint &= axes.Sprint;
                blockJump &= axes.Jump;
                axes=axes with { Sprint=axes.Sprint && !blockSprint, Jump=axes.Jump && !blockJump };
            }
            float? facing=view is { } v && (v.FirstPerson || v.Steer) ? v.Yaw : null;
            CheckBed(actor,frame.NowMs);
            if (reaching!=default) axes=default;
            motor.Step(frame.DeltaSeconds,axes,actor.Hook.HasValue,trail,port,facing);
            UpdateGrip(actor,frame.NowMs);
            return motor.Pose;
        }

        private void Report(Exception error)
        {
            if (lastError==error.Message) return;
            lastError=error.Message;
            crew.Report("Foot",lastError);
        }

        private void Hide(Actor actor)
        {
            if (!actor.Visible) return;
            actor.Visible=false;
            actor.BedBoots=null;
            try { port?.Hide(actor.State.Player); }
            catch (Exception error) { Report(error); }
        }

        private void ReleaseBody()
        {
            ResetImpulse();
            if (!bodyOwner.HasValue) return;
            bodyOwner=null;
            reaching=offer=default;
            gripHeld=false;
            nextGripCheck=0;
            motor.DropGrip(false);
            bedOffer=false;
            nextBedCheck=0;
            motor.LoseDeck();
            nextShoreCheck=0;
            shore=false;
            try { port?.SetBody(false,default); }
            catch (Exception error) { Report(error); }
        }

        private void Clear()
        {
            ReleaseBody();
            foreach (var actor in actors.Values) { CancelFall(actor); Hide(actor); }
            lastPhysics=null;
            actors.Clear();
            trucks.Clear();
            seats.Clear();
            cabin.Clear();
            view=null;
            modifiers=null;
            EmergencyGround=null;
            pendingUntil=0;
            lastError=null;
        }

        public void Dispose()
        {
            foreach (var s in subscriptions) s.Dispose();
            subscriptions.Clear();
            Clear();
            if (ownsPort) port?.Dispose();
            ownsPort=false;
            suspended=false;
            if (port is UnityFootPort unity) { unity.Tracked=null; unity.Doors=null; }
            motor.SeatClear=null;
            motor.Dropped=null;
            motor.Moved=null;
            motor.Released=null;
            ground=trail=null;
            port=null;
            input=null;
            crew=null;
        }
    }
}
