using System;
using HillCrew.V1;

namespace HillCrew.Foot
{
    public readonly record struct WalkAxes(float Right, float Forward, float CameraYaw, bool Jog = false);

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

    internal sealed class FootMotor
    {
        private const float Walk = 2.15f, Jog = 4.25f, Gravity = 18f;
        private const float MaxDrop = 1.2f;
        private float vertical, unsupportedFor;

        public Pose Pose { get; private set; }

        public void Start(int player, Vec feet, float yaw)
        {
            Pose = new Pose(player,feet,yaw,0,false);
            vertical = 0;
            unsupportedFor = 0;
        }

        public Pose Step(float elapsed, WalkAxes axes, bool carrying, IFootGround world, IFootPort port)
        {
            float dt = FootMath.Delta(elapsed);
            if (!float.IsFinite(axes.CameraYaw) || !(MathF.Abs(axes.Right) <= 1.01f) ||
                !(MathF.Abs(axes.Forward) <= 1.01f)) axes = default;
            float input = MathF.Sqrt(axes.Right*axes.Right + axes.Forward*axes.Forward);
            float speed = (axes.Jog && !carrying ? Jog : Walk) / MathF.Max(input, 1);
            var velocity = input < .08f ? default :
                FootMath.Offset(default, axes.CameraYaw, axes.Right * speed, 0, axes.Forward * speed);
            var start = Pose.Position;
            var feet = start;
            float yaw = Pose.Yaw;
            bool supported = false;
            int count = (int)MathF.Ceiling(dt * 60);
            for (int i=0; i<count; i++)
            {
                float h = dt/count;
                if (velocity != default)
                {
                    float target = MathF.Atan2(velocity.X,velocity.Z) * 180 / MathF.PI;
                    yaw = FootMath.Angle(yaw, target, MathF.Min(1, h*22));
                }
                // Diagonal against a wall can still slide along either clear component.
                float x = velocity.X*h, z = velocity.Z*h;
                supported |= TryStep(world,port,ref feet,x,z,h) ||
                    (x != 0 && z != 0 && (TryStep(world,port,ref feet,x,0,h) ||
                                          TryStep(world,port,ref feet,0,z,h))) ||
                    ((x != 0 || z != 0) && TryStep(world,port,ref feet,0,0,h));
            }
            unsupportedFor = supported ? 0 : unsupportedFor + dt;
            if (unsupportedFor >= .5f)
                throw new InvalidOperationException("Walking surface lost. Returning home.");
            float dx = feet.X-start.X, dz = feet.Z-start.Z;
            float measured = dt == 0 ? 0 : MathF.Min(Jog, MathF.Sqrt(dx*dx+dz*dz)/dt);
            return Pose = Pose with { Position=feet, Yaw=yaw, SpeedMps=measured, Carrying=carrying };
        }

        private bool TryStep(IFootGround world, IFootPort port, ref Vec feet, float x, float z, float dt)
        {
            var next = feet with { X=feet.X+x, Z=feet.Z+z };
            if (!world.TryFloor(next,out var floor) || !ExitSolver.Walkable(floor)) return false;
            float rise = floor.Height - feet.Y;
            if (rise > ExitSolver.MaxStep || rise < -MaxDrop) return false;
            float vy = vertical - Gravity*dt;
            float dy = MathF.Max(rise,vy*dt);
            if (rise >= -.09f || dy == rise)
            {
                dy = rise;
                vy = 0;
            }
            next = next with { Y=feet.Y+dy };
            if (!world.CanStand(next,ExitSolver.Radius,ExitSolver.Height)) return false;
            if (port != null)
            {
                var result = port.MoveBody(new Vec(x,dy,z));
                if (!FootMath.Valid(result) || FootMath.DistanceSquared(result,next) > .36f)
                    throw new InvalidOperationException("Controller moved outside walking bounds.");
                next=result;
            }
            vertical=vy;
            feet=next;
            return true;
        }
    }

    // Latest value channel. Delay visuals by one pose interval and never predict through a wall.
    internal sealed class RemoteMotion
    {
        private Pose from;
        private Pose to;
        private long received;
        private bool hasSample;

        public void Start(Pose initial)
        {
            from = to = initial;
            hasSample = false;
        }

        public bool Accept(Pose next, long now)
        {
            if (!FootMath.Valid(next.Position) || !float.IsFinite(next.Yaw) ||
                !(next.SpeedMps >= 0 && next.SpeedMps <= 9)) return false;
            from = Sample(now);
            if (!hasSample || now-received > 600 || FootMath.DistanceSquared(from.Position,next.Position)>9)
                from = next;
            to = next;
            received = now;
            hasSample = true;
            return true;
        }

        public Pose Sample(long now)
        {
            if (!hasSample) return to;
            long age = now - received;
            float t = Math.Clamp(age/100f,0,1);
            var a=from.Position;
            var b=to.Position;
            var p=new Vec(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,a.Z+(b.Z-a.Z)*t);
            return to with { Position=p, Yaw=FootMath.Angle(from.Yaw,to.Yaw,t),
                SpeedMps=age>=350 ? 0 : from.SpeedMps + (to.SpeedMps-from.SpeedMps)*t };
        }
    }
}
