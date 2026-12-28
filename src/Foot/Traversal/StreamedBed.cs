using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class UnityFootPort
{
    // Only retry the *same* unobstructed open-water location at which
    // previously absent terrain has arrived around the submerged boots.
    // Never use this route to step sideways, climb a ledge or mount a car.
    internal bool LeaveStreamedBed(Vec at,out Vec moved,out float level)
    {
        moved=at;
        level=0;
        const float radius=ExitSolver.Radius;
        if (bodyHeight!=ExitSolver.Height || !TryWaterSurface(at,out float surface) ||
            MathF.Abs(surface-at.Y-FootMotor.SwimDepth)>.05f ||
            !Live.TryPosition(Live.Get(transform,"position"),out var current) ||
            FootMath.DistanceSquared(current,at)>.0001f || CanStand(at,radius,bodyHeight)) return false;
        var top=at with {Y=surface};
        // TryFloor excludes rigidbodies. Require a broad, individually
        // depth-matched static bed below the surface, including both boots.
        bool Bed(Vec p,out Floor f) => TryFloor(p,out f) &&
            f.WaterDepth is >ExitSolver.MaxWaterDepth and <FootMotor.LeaveDepth &&
            MathF.Abs(surface-f.Height-f.WaterDepth)<=.05f &&
            ExitSolver.Walkable(Trail.ForWalker(f,surface));
        if (!Bed(top,out var center)) return false;
        float rise=center.Height-at.Y;
        if (!(rise is >.115f and <=.95f)) return false;
        for(int i=0;i<4;i++)
            if (!Bed(FootMath.Offset(top,i*90,0,0,radius),out var edge) ||
                MathF.Abs(edge.Height-center.Height)>.12f) return false;

        // Only the bottom of the old capsule is embedded. The destination
        // capsule contains the entire newly occupied volume on a vertical
        // lift. Requiring the embedded volume itself to be empty deadlocks
        // every ordinary 75 mm sweep. Unity still resolves the full move.
        var target=at with {Y=center.Height};
        if (!CanStand(target,radius,bodyHeight)) return false;
        level=surface;
        moved=MoveController(new Vec(0,rise,0));
        if (!FootMath.Valid(moved) || FootMath.DistanceSquared(at,moved)>rise*rise+.36f)
            throw new InvalidOperationException("Controller moved outside the submerged bed.");
        return moved!=at;
    }
}
