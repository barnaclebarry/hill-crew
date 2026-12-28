using System;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot
{
    // Y up, +Z forward. Chassis Y is the sill reference, not the roof.
    public readonly record struct ExitLayout(Vec Chassis, float Yaw, float DoorDistance = 1.65f,
        float RearDistance = 2.8f, float DoorForward = .18f)
    {
        public float Pitch { get; init; } = 0;
        public float Roll { get; init; } = 0;
        public float FrontDistance { get; init; } = 2.8f;
    }
    public readonly record struct Floor(float Height, float NormalY, float WaterDepth = 0f);
    public enum ExitSide { None, Left, Right, Rear, Front, Roof }

    public interface IFootGround
    {
        bool TryFloor(Vec near, out Floor floor);
        // Reject obstacles over the whole standing capsule, including vehicle wheels.
        bool CanStand(Vec feet, float radius, float height);
    }

    public static class ExitSolver
    {
        public const float Radius = .30f;
        public const float Height = 1.82f;
        // Maximum crouched cap on the moving skinned model was 1.2578 m.
        public const float CrouchHeight = 1.27f;
        public static float BodyHeight(bool crouched) => crouched ? CrouchHeight : Height;
        public const float SpeedLimit = .35f;
        public const float MaxStep = .32f;
        public const float MaxWaterDepth = .42f;
        public const float SlopeLimitDegrees = 42f;
        private static readonly float MinUp = MathF.Cos(SlopeLimitDegrees * MathF.PI / 180f);

        public static bool Walkable(Floor floor) =>
            float.IsFinite(floor.Height) && floor.NormalY >= MinUp && floor.NormalY <= 1.001f &&
            floor.WaterDepth >= 0 && floor.WaterDepth <= MaxWaterDepth;

        public static ExitCheck Find(TruckView truck,int seat,ExitLayout layout,
            IFootGround ground,out ExitSide chosen,bool emergency=false,Predicate<Vec> unoccupied=null) =>
            Search(truck,seat,layout,ground,out chosen,emergency,unoccupied,null);

        // Check the requested feet on this peer's current physics scene.
        // Another open door never substitutes for an obstructed request.
        internal static bool Validate(TruckView truck,int seat,ExitLayout layout,IFootGround ground,
            Vec request,bool emergency,Predicate<Vec> unoccupied) => FootMath.Valid(request) &&
            Search(truck,seat,layout,ground,out _,emergency,unoccupied,request).Safe;

        private static ExitCheck Search(TruckView truck,int seat,ExitLayout layout,IFootGround ground,
            out ExitSide chosen,bool emergency,Predicate<Vec> unoccupied,Vec? requested)
        {
            chosen=ExitSide.None;
            var result=new ExitCheck(truck.Truck,seat,false,default);
            if (truck.Truck.Generation == 0 || seat < 0 || seat > 3 ||
                !(MathF.Abs(truck.SpeedMps) <= SpeedLimit) || !FootMath.Valid(truck.Position) ||
                !FootMath.Valid(layout.Chassis) || !float.IsFinite(layout.Yaw) ||
                !float.IsFinite(layout.Pitch) || !float.IsFinite(layout.Roll) ||
                !(layout.DoorDistance >= 1 && layout.DoorDistance <= 3) ||
                !(layout.RearDistance >= 1 && layout.RearDistance <= 4) ||
                !(layout.FrontDistance >= 1 && layout.FrontDistance <= 4) ||
                !(MathF.Abs(layout.DoorForward) <= 2)) return result;

            const float rad=MathF.PI/180;
            var rotation=Quaternion.CreateFromYawPitchRoll(layout.Yaw*rad,layout.Pitch*rad,layout.Roll*rad);
            Vec World(float x,float y,float z)
            {
                var v=Vector3.Transform(new Vector3(x,y,z),rotation);
                var c=layout.Chassis;
                return new Vec(c.X+v.X,c.Y+v.Y,c.Z+v.Z);
            }
            int first=seat%2==0 ? -1 : 1;
            var from=World(first*.43f,.84f,layout.DoorForward);
            float best=float.PositiveInfinity;
            // Try the preferred door, opposite door and tail first. Windows,
            // front and rear quarters, and the roof on a side roll follow.
            for (int i=0;i<14;i++)
            {
                int side=(i&1)==0 ? first : -first;
                float width=side*layout.DoorDistance;
                var open=i switch
                {
                    0 or 1 => World(width,0,layout.DoorForward),
                    2 => World(0,0,-layout.RearDistance),
                    3 => World(0,0,layout.FrontDistance),
                    4 or 5 => World(width,0,-layout.RearDistance+.4f),
                    6 or 7 => World(width,0,layout.FrontDistance-.4f),
                    8 or 9 => World(width,.74f,layout.DoorForward),
                    10 or 11 => World(width,0,layout.DoorForward-.82f),
                    _ => World(0,layout.DoorDistance,layout.DoorForward+side*.8f)
                };
                float x=open.X-layout.Chassis.X,z=open.Z-layout.Chassis.Z;
                float reach=MathF.Sqrt(x*x+z*z);
                if (!(reach>=1.05f)) continue;
                x/=reach; z/=reach;
                int rings=emergency ? 2 : 1;
                for (int ring=0;ring<rings;ring++)
                {
                    float extra=emergency ? .72f*(ring+1) : 0;
                    var point=open with { X=open.X+x*extra,Z=open.Z+z*extra };
                    if (requested is Vec wanted)
                    {
                        // Tolerate a small difference between interpolated
                        // chassis poses. Test the exact proposed endpoint.
                        if (FootMath.DistanceSquared(point with {Y=wanted.Y},wanted)>.25f*.25f) continue;
                        point=point with { X=wanted.X,Z=wanted.Z };
                    }
                    if (!ground.TryFloor(point,out var floor) || !Walkable(floor) ||
                        point.Y-floor.Height is >1.45f or < -.42f) continue;
                    var feet=requested ?? point with { Y=floor.Height };
                    float distance=FootMath.DistanceSquared(feet,from);
                    if (distance>=best || MathF.Abs(feet.Y-floor.Height)>.06f ||
                        FootMath.DistanceSquared(feet,truck.Position)>36 ||
                        !ground.CanStand(feet,Radius,Height) || !Supported(ground,feet) ||
                        !ClearPath(ground,open,feet,x,z,emergency,unoccupied)) continue;
                    chosen=i switch { 2=>ExitSide.Rear, 3=>ExitSide.Front, >=12=>ExitSide.Roof,
                        _=>side<0 ? ExitSide.Left : ExitSide.Right };
                    result=new ExitCheck(truck.Truck,seat,true,feet);
                    if (!emergency || requested!=null) return result;
                    best=distance;
                }
            }
            return result;
        }

        // Sweep from the exterior sill, not from inside the solid cab.
        // Emergency egress can step over a low obstruction, never through
        // a wall, another walker or a low ceiling. The landing is supported.
        private static bool ClearPath(IFootGround ground,Vec open,Vec feet,float x,float z,
            bool emergency,Predicate<Vec> unoccupied)
        {
            float dx=open.X-.18f*x-feet.X,dz=open.Z-.18f*z-feet.Z;
            float dy=Math.Clamp(open.Y-feet.Y,0,emergency ? .72f : .32f);
            int samples=Math.Max(1,(int)MathF.Ceiling(MathF.Sqrt(dx*dx+dy*dy+dz*dz)/.10f));
            if (unoccupied?.Invoke(feet)==false) return false;
            for(int i=1;i<=samples;i++)
            {
                float t=i/(float)samples;
                var point=new Vec(feet.X+t*dx,feet.Y+t*dy,feet.Z+t*dz);
                if (!ground.CanStand(point,Radius,Height) || unoccupied?.Invoke(point)==false) return false;
            }
            return true;
        }

        // A single centre ray could place the player on a narrow stump or a cliff edge.
        internal static bool Supported(IFootGround ground, Vec feet)
        {
            const float pad = Radius * .78f;
            for (int i = 0; i < 4; i++)
            {
                var edge = feet with { X = feet.X + (i == 0 ? pad : i == 1 ? -pad : 0),
                    Z = feet.Z + (i == 2 ? pad : i == 3 ? -pad : 0) };
                if (!ground.TryFloor(edge, out var floor) || !Walkable(floor) ||
                    MathF.Abs(feet.Y - floor.Height) > MaxStep) return false;
            }
            return true;
        }
    }

    internal static class FootMath
    {
        public static float Delta(float dt) => float.IsFinite(dt) ? Math.Clamp(dt,0,.1f) : 0;
        public static float Angle(float a, float b, float t) =>
            MathF.IEEERemainder(a % 360 + MathF.IEEERemainder(b % 360 - a % 360,360)*t,360);
        public static float DistanceSquared(Vec a, Vec b)
        {
            var x=a.X-b.X;
            var y=a.Y-b.Y;
            var z=a.Z-b.Z;
            return x*x+y*y+z*z;
        }
        public static bool Valid(Vec v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        public static Vec Offset(Vec v, float yaw, float right, float up, float forward)
        {
            float theta = yaw * MathF.PI / 180;
            float s = MathF.Sin(theta), c = MathF.Cos(theta);
            return new(v.X + c * right + s * forward, v.Y + up, v.Z + c * forward - s * right);
        }
    }
}
