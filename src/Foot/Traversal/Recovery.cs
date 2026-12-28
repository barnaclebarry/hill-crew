using System;
using HillCrew.V1;

namespace HillCrew.Foot;

internal sealed partial class FootMotor
{
    private bool hopUsed;

    // A single missing centre ray can be a seam. Demand support on both
    // sides of the boot, at matching heights. No vote overrides a centre
    // hit on water, a bank or an obstacle.
    private static bool AcrossSeam(IFootGround world,Vec feet,out Floor floor)
    {
        floor=default;
        const float pad=.15f;
        for (int axis=0;axis<2;axis++)
        {
            float x=axis==0 ? pad : 0, z=axis==0 ? 0 : pad;
            if (!world.TryFloor(feet with { X=feet.X-x,Z=feet.Z-z },out var a) || !ExitSolver.Walkable(a) ||
                !world.TryFloor(feet with { X=feet.X+x,Z=feet.Z+z },out var b) || !ExitSolver.Walkable(b) ||
                MathF.Abs(a.Height-b.Height)>.10f) continue;
            floor=new Floor((a.Height+b.Height)*.5f,MathF.Min(a.NormalY,b.NormalY),MathF.Max(a.WaterDepth,b.WaterDepth));
            return true;
        }
        return false;
    }

    // Called only while physically caught. First try to descend. A lateral
    // step stays level only while the next downward sweep is still blocked.
    // Clear ground resumes ordinary gravity. A fresh press may vault a
    // verified ledge (handled first by Mantle) or make one short hop.
    private bool HoldEdge(IFootGround world,IFootPort port,ref Vec feet,Vec desired,float dt)
    {
        if (buffered>0 && !hopUsed)
        {
            hopUsed=jumping=true;
            buffered=0;
            takeoffY=feet.Y;
            vertical=3.25f;
            velocity=desired;
            Traversal=Traversal with { Phase=TraversalPhase.Airborne };
            return false;
        }
        buffered=0;
        float length=MathF.Sqrt(desired.X*desired.X+desired.Z*desired.Z);
        float scale=length>0 ? MathF.Min(1,1.1f/length)*dt : 0;
        float x=desired.X*scale,z=desired.Z*scale;
        float y=feet.Y;
        if (Slide(world,port,ref feet,x,z,-MathF.Max(Gravity*dt*dt*.5f,.003f)))
        {
            if (Grounded || feet.Y<y-.00001f)
            {
                velocity=new Vec(x/dt,0,z/dt);
                vertical=Grounded ? 0 : -Gravity*dt;
                grace=Grounded ? Grace : 0;
                if (Grounded) { lastSafe=feet; hopUsed=false; }
                Traversal=new(Grounded ? TraversalPhase.Grounded : TraversalPhase.Falling,
                    lastSafe,slope,feet.Y-lastSafe.Y,0,"");
            }
        }
        else if (groundFailure!=null) WaitForGround(world,port,ref feet);
        else if (length>0) Slide(world,port,ref feet,x,z,0);
        return true;
    }

    // Rebind a lost or obstructed body close to the last accepted pose.
    // Small offsets resolve shallow penetration. Anything farther needs
    // a clear sweep back to still-valid footing, never through a solid wall.
    internal static bool TrySupport(IFootGround world,Vec at,Vec lastSafe,out Vec feet,float height=ExitSolver.Height)
    {
        feet=default;
        bool Valid(Vec p) => SupportedFeet(world,p,height) &&
            (ExitSolver.Supported(world,p) || world.TryFloor(p,out var f) && !ExitSolver.Walkable(f) && Trail.Bank(world,p,f));
        if (!FootMath.Valid(at)) return false;
        if (Valid(at)) { feet=at; return true; }
        for (int i=0;i<8;i++)
        {
            var p=FootMath.Offset(at,i*45,0,0,.22f);
            if (!world.TryFloor(p,out var f) || MathF.Abs(f.Height-at.Y)>ExitSolver.MaxStep) continue;
            p=p with {Y=f.Height};
            if (!Valid(p) || !world.CanStand(new Vec((at.X+p.X)/2,(at.Y+p.Y)/2,(at.Z+p.Z)/2),
                ExitSolver.Radius,height)) continue;
            feet=p;
            return true;
        }
        if (!SweptSupport(world,at,lastSafe,9,height)) return false;
        feet=lastSafe;
        return true;
    }

    private static bool SweptSupport(IFootGround world,Vec at,Vec lastSafe,float limit,float height)
    {
        float delta=FootMath.DistanceSquared(at,lastSafe);
        if (!(delta<=limit) || !SupportedFeet(world,lastSafe,height)) return false;
        int n=(int)MathF.Ceiling(MathF.Sqrt(delta)/.075f);
        for(int i=1;i<n;i++)
        {
            float u=i/(float)n;
            var p=new Vec(at.X+u*(lastSafe.X-at.X),at.Y+u*(lastSafe.Y-at.Y),at.Z+u*(lastSafe.Z-at.Z));
            if (!world.CanStand(p,ExitSolver.Radius,height)) return false;
        }
        return true;
    }
}
