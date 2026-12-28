using System;
using HillCrew.V1;

namespace HillCrew.Foot
{
    public readonly record struct WalkAxes(float Right, float Forward, float CameraYaw,
        bool Sprint = false, bool Jump = false);

    // Optional service. The host may supply remapped actions instead of the built-in bindings.
    public interface IWalkingInput
    {
        WalkAxes ReadAxes();
    }

    public interface IFootPort : IFootGround, IWalkingInput, IDisposable
    {
        bool TryLayout(TruckView truck, out ExitLayout layout);
        // Only the local walker owns a capsule. Activation anchors it at the approved feet.
        void SetBody(bool active, Vec feet);
        Vec MoveBody(Vec delta);
        void Show(HumanRig human);
        void Hide(int player);
    }

    internal sealed partial class FootMotor
    {
        private const float Walk = 2.15f, Sprint = 5.4f, Gravity = 18f;
        private const float MaxDrop = 1.2f, Launch = 5.6f;
        internal const float AirAcceleration = 8;
        private const float Grace = .10f, Buffer = .12f;
        private float vertical, unsupportedFor, grace, buffered, takeoffY;
        private bool jumpHeld, jumping;
        private Vec velocity;
        private Vec lastSafe;
        private string groundFailure;
        private float slope, climbStep;
        public TraversalSample Traversal { get; private set; }

        public Pose Pose { get; private set; }
        public Vec Travel { get; private set; }
        public bool Grounded { get; private set; }

        public void StopInput()
        {
            buffered=rising=0;
            velocity=default;
            jumpHeld=false;
        }

        public void Start(int player, Vec feet, float yaw,bool crouched=false)
        {
            Pose = new Pose(player,feet,yaw,0,false) { Crouched=crouched };
            StopInput();
            leavingDeck=false;
            openWater=null;
            bedRetry=0;
            pointVelocity=default;
            soleGap=0;
            climbing=null;
            Grounded=true;
            jumping=false;
            grace=Grace;
            hopUsed=false;
            vertical = 0;
            unsupportedFor = 0;
            slope=0;
            lastSafe=feet;
            groundFailure=null;
            Traversal=new(TraversalPhase.Grounded,feet,0,0,0,"");
        }

        public Pose Step(float elapsed, WalkAxes axes, bool carrying, IFootGround world, IFootPort port,
            float? facing = null)
        {
            float dt = FootMath.Delta(elapsed);
            Follow(world,port,false);
            HeadroomBlocked=false;
            if (Pose.BedSeated || Pose.Hanging)
            {
                jumpHeld=axes.Jump;
                Travel=default;
                return Pose;
            }
            if (Pose.Grip!=default) { axes=default; facing=Pose.Yaw; }
            if (!float.IsFinite(axes.CameraYaw) || !(MathF.Abs(axes.Right) <= 1.01f) ||
                !(MathF.Abs(axes.Forward) <= 1.01f)) axes = default;
            float input = MathF.Sqrt(axes.Right*axes.Right + axes.Forward*axes.Forward);
            float speed = (Pose.Crouched ? CrouchWalk : axes.Sprint && !carrying ? Sprint : Walk) / MathF.Max(input, 1);
            var desired = input < .08f ? default :
                FootMath.Offset(default, axes.CameraYaw%360, axes.Right * speed, 0, axes.Forward * speed);
            if (!Pose.Crouched && axes.Jump && !jumpHeld && dt>0 && Traversal.Phase!=TraversalPhase.Waiting) buffered=Buffer;
            jumpHeld=axes.Jump;
            var start = Pose.Position;
            var feet = start;
            float yaw = facing ?? Pose.Yaw;
            int count = (int)MathF.Ceiling(dt * 60);
            for (int i=0; i<count; i++)
            {
                float h = dt/count;
                if (!facing.HasValue && desired != default)
                {
                    float target = MathF.Atan2(desired.X,desired.Z) * 180 / MathF.PI;
                    yaw = FootMath.Angle(yaw, target, 1-MathF.Exp(-22*h));
                }
                if ((climbing.HasValue || buffered>0) && Mantle(world,port,ref feet,desired,axes,carrying,h)) continue;
                if (Traversal.Phase==TraversalPhase.Hanging && HoldEdge(world,port,ref feet,desired,h)) continue;
                if (Swimming || Grounded || Traversal.Phase==TraversalPhase.Waiting)
                {
                    velocity=desired;
                    if (Swimming || Pose.Water==WaterMotion.Wading && Pose.SurfaceY-feet.Y>ExitSolver.MaxWaterDepth)
                    {
                        float capped=MathF.Min(1,SwimSpeed/(speed*MathF.Max(1,input)));
                        velocity=new Vec(desired.X*capped,0,desired.Z*capped);
                    }
                }
                else
                {
                    // Preserve take-off momentum. Turning, releasing and reversing
                    // cannot redirect the entire sprint in one airborne frame.
                    float sx=desired.X-velocity.X, sz=desired.Z-velocity.Z;
                    float delta=MathF.Sqrt(sx*sx+sz*sz);
                    float f=delta==0 ? 0 : MathF.Min(1,AirAcceleration*h/delta);
                    velocity=new Vec(velocity.X+sx*f,0,velocity.Z+sz*f);
                }
                if (buffered>1e-5f && grace>1e-5f && (!Grounded ||
                    world.TryFloor(feet,out var under) && Trail.Standable(world,feet,under)))
                {
                    buffered=grace=0;
                    Grounded=false;
                    jumping=true;
                    takeoffY=feet.Y;
                    vertical=Launch;
                    Release(true,true);
                }
                buffered=MathF.Max(0,buffered-h);
                float x = velocity.X*h, z = velocity.Z*h;
                climbStep=(carrying ? .9f : 1.2f)*h;
                float dy=(vertical-Gravity*h*.5f)*h;
                // A fractional render step must not inch the controller
                // through a contact that blocked the previous descent.
                if (unsupportedFor>0 && vertical==0) dy=MathF.Min(dy,-.003f);
                var before=feet;
                bool safe=Slide(world,port,ref feet,x,z,dy);
                // A low roof can block the rise even in place. Keep clear
                // horizontal travel and begin descending on the next substep.
                if (!safe && dy>0)
                {
                    vertical=0;
                    safe=Slide(world,port,ref feet,x,z,0);
                }
                // On descent the toe can already touch the upper surface
                // before the central floor ray reaches it. Let a clear,
                // level stride finish that landing without sinking into the lip.
                if (!safe && dy<0 && jumping && groundFailure==null && LandingAhead(world,feet,x,z) &&
                    TryStep(world,port,ref feet,x,z,0))
                {
                    safe=true;
                    vertical=0;
                }
                if (bedRetry>0) bedRetry-=h;
                if ((!safe || !Grounded && !Swimming) && openWater==feet && feet==before &&
                    bedRetry<=0 && port is UnityFootPort unity)
                {
                    bedRetry=.1f;
                    if (unity.LeaveStreamedBed(feet,out var moved,out float level))
                    {
                        feet=moved;
                        Wet(level,feet,false);
                        WaitAtFeet("Bed");
                        continue;
                    }
                }
                if (!safe && groundFailure!=null)
                {
                    WaitForGround(world,port,ref feet);
                    if (Pose.Water!=WaterMotion.Dry && Surface(world,feet)==null) Wet(null,feet,false);
                    continue;
                }
                if (Swimming)
                {
                    Release(false,false);
                    leavingDeck=false;
                    continue;
                }
                if (!safe) Grounded=false;
                // A lip may reject the capsule query, or the native controller
                // may accept Move but make no downward progress. Neither case
                // gives a reason to change seats. Never store up falling speed.
                bool pinned=!Grounded && dy<0 && (!safe || feet.Y>=before.Y-.00001f);
                vertical=Grounded || pinned ? 0 : MathF.Max(-15,vertical-Gravity*h);
                if (Grounded) jumping=hopUsed=leavingDeck=false;
                else if (OnDeck) Release(false,safe && groundFailure==null);
                grace=Grounded ? Grace : MathF.Max(0,grace-h);
                unsupportedFor=pinned ? unsupportedFor+h : 0;
                if (unsupportedFor >= .5f-.00001f)
                {
                    if (!safe && jumping && TryBackstep(world,port,ref feet))
                        WaitAtFeet("Clearance");
                    else if (!world.CanStand(feet,ExitSolver.Radius,BodyHeight))
                    {
                        if (TrySupport(world,feet,lastSafe,out var recovered,BodyHeight))
                        {
                            feet=recovered;
                            BindBody(port,feet,BodyHeight);
                        }
                        WaitAtFeet("Blocked");
                    }
                    else
                    {
                        WaitAtFeet("Clearance");
                        Traversal=Traversal with { Phase=TraversalPhase.Hanging };
                    }
                    Travel=default;
                    Release(false,false);
                    return Pose = Pose with { Position=feet, Yaw=yaw, SpeedMps=0, Carrying=carrying };
                }
                CheckRise(world,port,feet,h);
                if (Grounded) lastSafe=feet;
                var phase=Grounded ? slope>ExitSolver.SlopeLimitDegrees ? TraversalPhase.Scramble : TraversalPhase.Grounded :
                    pinned && Traversal.Phase==TraversalPhase.Waiting ? TraversalPhase.Waiting :
                    jumping ? TraversalPhase.Airborne : TraversalPhase.Falling;
                Traversal=new(phase,lastSafe,slope,feet.Y-lastSafe.Y,0,
                    phase==TraversalPhase.Waiting ? Traversal.Reason : pinned ? "Clearance" : "");
            }
            float dx = feet.X-start.X, dz = feet.Z-start.Z;
            Travel=new Vec(dx,0,dz);
            if (dt>0) Capture(world,feet);
            Stroke(Travel,dt);
            float measured = dt == 0 ? 0 : MathF.Min(Sprint, MathF.Sqrt(dx*dx+dz*dz)/dt);
            return Pose = Pose with { Position=feet, Yaw=yaw, SpeedMps=Swimming ? MathF.Min(measured,SwimSpeed) : measured,
                Carrying=carrying };
        }

        private static bool LandingAhead(IFootGround world,Vec feet,float x,float z)
        {
            float step=MathF.Sqrt(x*x+z*z);
            if (step<.00001f) return false;
            float reach=ExitSolver.Radius/step;
            var toe=feet with { X=feet.X+x*reach,Z=feet.Z+z*reach };
            return world.TryFloor(toe,out var floor) && ExitSolver.Walkable(floor) &&
                MathF.Abs(feet.Y-floor.Height)<=.09f;
        }

        // Retry clear components without advancing time or applying gravity twice.
        private bool Slide(IFootGround world, IFootPort port, ref Vec feet, float x, float z, float dy) =>
            TryStep(world,port,ref feet,x,z,dy) ||
            (x!=0 && z!=0 && (TryStep(world,port,ref feet,x,0,dy) || TryStep(world,port,ref feet,0,z,dy))) ||
            ((x!=0 || z!=0) && TryStep(world,port,ref feet,0,0,dy));

        private bool TryStep(IFootGround world, IFootPort port, ref Vec feet, float x, float z, float dy)
        {
            // Each failed diagonal is retried vertically. Only the final failure
            // at the current capsule distinguishes lost ground from a side wall.
            groundFailure=null;
            var next = feet with { X=feet.X+x, Z=feet.Z+z };
            bool found=world.TryFloor(next,out var floor);
            float? surface=!found || floor.WaterDepth>0 || Pose.Water!=WaterMotion.Dry ? Surface(world,next) : null;
            if (!found && !surface.HasValue && dy<=0) found=AcrossSeam(world,next,out floor);
            // A truck or terrain can move out from under a walker. A longer
            // ray is only for descending in place or an existing flight. Do
            // not grant a blind long step over the edge of a cliff.
            bool fromDeck=OnDeck || leavingDeck;
            bool descending=dy<0 && (fromDeck || !Grounded || x==0 && z==0);
            if (!found && !surface.HasValue && descending && port is UnityFootPort depth)
                found=fromDeck ? depth.WalkFloor(next,6.49f,out floor) : depth.TryDrop(next,out floor);
            // Reuse the normal movement probe. Only a bank or its transition
            // needs a second sample at the reduced walking distance.
            var contact=Trail.ForWalker(floor,surface);
            if (!jumping && found && Trail.Supports(contact) && (!Swimming || MathF.Abs(feet.Y-contact.Height)<=.24f) &&
                (Traversal.Phase==TraversalPhase.Scramble || !ExitSolver.Walkable(contact)))
            {
                float cap=climbStep*(floor.Height<feet.Y ? 4f/3 : 1);
                float distanceSquared=x*x+z*z;
                if (distanceSquared>cap*cap)
                {
                    float scale=cap/MathF.Sqrt(distanceSquared);
                    x*=scale;
                    z*=scale;
                    next=feet with { X=feet.X+x, Z=feet.Z+z };
                    found=world.TryFloor(next,out floor);
                    surface=!found || floor.WaterDepth>0 || Pose.Water!=WaterMotion.Dry ? Surface(world,next) : null;
                    contact=Trail.ForWalker(floor,surface);
                }
            }
            bool land=false,knownDrop=false;
            bool floating=Column(surface,found,floor,out float targetY);
            if (floating)
            {
                float rise=targetY-feet.Y;
                // The water is an actual destination for a bounded fall, never
                // an excuse to climb a wall or to jump from the surface.
                if (rise>ExitSolver.MaxStep || rise < (fromDeck ? -6 : -4)) { groundFailure="Water"; return false; }
                // A modest fall in the measured waterline is still a swim,
                // not a new fall onto the submerged bed. Keep the dry floor
                // tolerance separate and always sweep the whole move.
                land=dy<=0 && (rise>=dy || (Swimming ? rise>=-.16f : Grounded && rise>=-.09f));
                if (land) dy=rise;
            }
            else if (found)
            {
                floor=contact;
                if (!Trail.Standable(world,next,floor))
                {
                    groundFailure=floor.WaterDepth>ExitSolver.MaxWaterDepth ? "Water" : "Slope";
                    return false;
                }
                float rise=floor.Height-feet.Y;
                // Only the verified landing surface counts. A wader can
                // land on a matched bed above the vehicle's exit depth.
                knownDrop=descending && (fromDeck || port is UnityFootPort) &&
                    rise<=0 && rise>=(fromDeck ? -6 : -4) && ExitSolver.Walkable(floor);
                if (rise>ExitSolver.MaxStep || (!jumping && rise < -MaxDrop && !knownDrop))
                {
                    groundFailure="Height";
                    return false;
                }
                if (!Grounded && !Swimming && Traversal.Phase!=TraversalPhase.Waiting && rise>MathF.Max(0,dy)+.09f) return false;
                land=dy<=0 && (rise>=dy || ((Grounded || Swimming || Traversal.Phase==TraversalPhase.Waiting) &&
                    rise>=-SupportSlack(floor)));
                if (land) dy=rise;
            }
            // A deliberate arc can cross a ray gap or rise beyond the ordinary
            // ground probe. Never accept an unlimited fall through unloaded terrain.
            if (!floating && ((!found && (!jumping || feet.Y+dy<takeoffY-.06f)) ||
                (jumping && feet.Y+dy<takeoffY-MaxDrop && !knownDrop)))
            {
                groundFailure=found ? "Drop" : "MissingFloor";
                return false;
            }
            next = next with { Y=feet.Y+dy };
            bool riseNow=Pose.Crouched && surface is float water && water-next.Y>=StandDepth;
            if (riseNow && (!world.CanStand(feet,ExitSolver.Radius,ExitSolver.Height) ||
                !world.CanStand(next,ExitSolver.Radius,ExitSolver.Height))) return false;
            var support=contact;
            bool clear=world.CanStand(next,ExitSolver.Radius,BodyHeight);
            if (port is UnityFootPort unity)
            {
                // The lower hemisphere can meet the bank before wading begins.
                // Require the same measured bed as the first supported stride.
                bool touching=land && (!floating || found && MathF.Abs(next.Y-contact.Height)<=.24f &&
                    Trail.Standable(world,next,contact));
                bool bank=touching && !ExitSolver.Walkable(contact);
                if (touching && !jumping && !bank && (!clear || contact.NormalY<.97f))
                {
                    float sign=dy<0 ? -1 : 1;
                    bank=Trail.Shoulder(world,next,contact,x*sign,z*sign,out support) ||
                        (!clear && Trail.Neighbour(world,next,contact,out support));
                }
                if (!clear && bank)
                    clear=unity.BankClearance(next,ExitSolver.Radius,BodyHeight,support.NormalY);
                if (clear) unity.SetBank(bank,support.NormalY);
            }
            if (!clear || (x!=0 || z!=0) && SeatClear?.Invoke(feet,next)==false) return false;
            if (riseNow)
            {
                rising=0;
                SetCrouched(port,false);
            }
            if (port != null)
            {
                var result = port.MoveBody(new Vec(x,dy,z));
                if (!FootMath.Valid(result) || FootMath.DistanceSquared(result,next) > .36f)
                    throw new InvalidOperationException("Controller moved outside walking bounds.");
                if (dy>0 && result.Y<next.Y-.005f) vertical=0;
                if (land && MathF.Abs(result.Y-next.Y)>(floating ? .09f : SupportSlack(support))) land=false;
                next=result;
            }
            Grounded=land && !floating;
            slope=Grounded ? Trail.Angle(floor) : 0;
            Wet(surface,next,floating && land);
            if (Swimming && !found) openWater=next;
            else if (Grounded || openWater!=next) openWater=null;
            feet=next;
            return true;
        }

        private static float SupportSlack(Floor f) => MathF.Max(.09f,
            ExitSolver.Radius*(1/MathF.Max(.6f,f.NormalY)-1)+.04f);

        private static bool SupportedFeet(IFootGround world,Vec p,float height) =>
            world.TryFloor(p,out var floor) && Trail.Standable(world,p,floor) &&
            MathF.Abs(floor.Height-p.Y)<=SupportSlack(floor) &&
            world.CanStand(p,ExitSolver.Radius,height);

        private bool TryBackstep(IFootGround world,IFootPort port,ref Vec feet)
        {
            // Keep this one correction within the remote interpolation range.
            float distance=FootMath.DistanceSquared(feet,lastSafe);
            if (!(distance<=9) || !SupportedFeet(world,lastSafe,BodyHeight)) return false;
            var delta=new Vec(lastSafe.X-feet.X,lastSafe.Y-feet.Y,lastSafe.Z-feet.Z);
            // Preflight the full capsule at UnityFootPort.MoveBody spacing.
            int steps=(int)MathF.Ceiling(MathF.Sqrt(distance)/.075f);
            for (int i=1;i<steps;i++)
            {
                float t=i/(float)steps;
                var p=new Vec(feet.X+t*delta.X,feet.Y+t*delta.Y,feet.Z+t*delta.Z);
                if (!world.CanStand(p,ExitSolver.Radius,BodyHeight)) return false;
            }
            var landed=port?.MoveBody(delta) ?? lastSafe;
            if (!FootMath.Valid(landed) || FootMath.DistanceSquared(landed,feet)>distance+.36f)
                throw new InvalidOperationException("Controller moved outside recovery bounds.");
            // A live controller can stop early. Preserve its actual position.
            feet=landed;
            return FootMath.DistanceSquared(landed,lastSafe)<=.0064f && SupportedFeet(world,landed,BodyHeight);
        }

        // A missing tile, deep water or a rejected bank does not imply a lost
        // player. Stop vertical motion and retry a short, clear step next frame.
        // An unsupported jump can retreat only to still-valid takeoff ground.
        private void WaitForGround(IFootGround world, IFootPort port, ref Vec feet,bool retreat=false)
        {
            if ((jumping || retreat) && SweptSupport(world,feet,lastSafe,25,BodyHeight))
            {
                feet=lastSafe;
                BindBody(port,feet,BodyHeight);
            }
            WaitAtFeet(groundFailure);
        }

        private void WaitAtFeet(string reason)
        {
            Grounded=jumping=false;
            buffered=grace=vertical=unsupportedFor=rising=0;
            velocity=default;
            Traversal=new(TraversalPhase.Waiting,lastSafe,0,0,0,reason);
        }
    }

    // Latest value channel. Delay visuals by one pose interval and never predict through a wall.
    internal sealed class RemoteMotion
    {
        private Pose from;
        private Pose to;
        private long received;
        private bool hasSample;
        private float liftFrom, liftTo;
        private ObservedLedge ledge;
        private IRideGround deck;
        internal bool OnDeck => hasSample && to.Support!=default;
        internal bool Bed => OnDeck && to.BedSeated;
        public FootingSample Brace(Vec feet,long now) => ledge.Sample(feet,now);
        public float Climb { get; private set; }
        public Vec Travel { get; private set; }

        public void Start(Pose initial)
        {
            from = to = initial;
            Travel=default;
            deck=null;
            hasSample = false;
            liftFrom=liftTo=0;
            Climb=0;
            ledge=default;
        }

        // A remote pose already includes foot elevation. Use only a visual terrain
        // probe at packet rate, never a second controller or predicted displacement.
        public bool Accept(Pose next, long now, IFootGround terrain)
        {
            if (!FootMath.Valid(next.Position) || !float.IsFinite(next.Yaw) ||
                !(next.SpeedMps >= 0 && next.SpeedMps <= 9) || next.Player!=to.Player ||
                (hasSample && now<received)) return false;
            deck=terrain as IRideGround;
            if (next.Support!=default)
            {
                // Preserve the host-approved world sample when the client
                // cannot independently project this exact truck generation.
                next=deck!=null && deck.Locate(next.Support,out var hit) ?
                    next with {Position=hit.World} : next with {Support=default,BedSeated=false};
            }
            bool supported=terrain.TryFloor(next.Position,out var floor) && Trail.Supports(floor);
            if (next.Water!=WaterMotion.Dry || to.Water!=WaterMotion.Dry || next.Support!=default || to.Support!=default ||
                next.Grip!=default || to.Grip!=default)
            {
                ledge=default;
                supported=false;
            }
            else ledge.Record(to,next,now,hasSample ? now-received : 0,terrain,supported ? floor.Height : null);
            Climb=supported && !ExitSolver.Walkable(floor) && MathF.Abs(next.Position.Y-floor.Height)<=.25f
                ? Math.Clamp((Trail.Angle(floor)-32)/20,.4f,1) : 0;
            float lift=supported && Climb==0 ? Math.Clamp(next.Position.Y-floor.Height,0,1) : 0;
            from = Sample(now);
            liftFrom=Lift(now);
            if (!hasSample || now-received > 600 || next.Support!=default && from.Support.Truck!=next.Support.Truck ||
                FootMath.DistanceSquared(from.Position,next.Position)>9)
            {
                from = next;
                liftFrom=lift;
            }
            // Both endpoints now refer to the current body pose. Translation
            // and yaw of a supporting truck never become leg travel.
            Travel=next.Grip==default && from.Support.Truck==next.Support.Truck ?
                new Vec(next.Position.X-from.Position.X,0,next.Position.Z-from.Position.Z) : default;
            liftTo=lift;
            to = next;
            received = now;
            hasSample = true;
            return true;
        }

        private float Blend(long now) => Math.Clamp((now-received)/100f,0,1);
        private float Lift(long now) => liftFrom+(liftTo-liftFrom)*Blend(now);
        public bool Airborne(long now) => Lift(now)>.12f;

        public Pose Sample(long now)
        {
            if (!hasSample) return to;
            long age = now - received;
            float t = Blend(now);
            var a=from.Position;
            var b=to.Position;
            var p=new Vec(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,a.Z+(b.Z-a.Z)*t);
            var contact=to.Support;
            if (contact!=default && deck!=null)
            {
                var delta=DeckPoint.Subtract(to.Support.LocalPoint,from.Support.LocalPoint);
                var local=DeckPoint.Add(from.Support.LocalPoint,new Vec(t*delta.X,t*delta.Y,t*delta.Z));
                contact=contact with {LocalPoint=local};
                if (deck.Locate(contact,out var point,false)) p=point.World;
                else contact=default;
            }
            float stroke=to.Stroke;
            if (to.Water==WaterMotion.Swimming && from.Water==WaterMotion.Swimming)
                stroke=(from.Stroke+((to.Stroke-from.Stroke+1)%1f)*t)%1f;
            return to with { Position=p, Support=contact, BedSeated=to.BedSeated && contact!=default,
                Yaw=FootMath.Angle(from.Yaw,to.Yaw,t), Stroke=stroke,
                SwimDirection=age>=350 ? default : to.SwimDirection,
                SpeedMps=age>=350 ? 0 : from.SpeedMps + (to.SpeedMps-from.SpeedMps)*t };
        }
    }
}
