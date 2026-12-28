using System;
using HillCrew.V1;

namespace HillCrew.Foot;

public enum TraversalPhase { Grounded, Scramble, Mantle, Airborne, Waiting, Falling, Hanging, Swimming }

public readonly record struct TraversalSample(TraversalPhase Phase, Vec LastSafeFeet,
    float SlopeDegrees, float Rise, float Progress, string Reason)
{
    public float Climb => Phase == TraversalPhase.Mantle ? 1 :
        Phase == TraversalPhase.Scramble ? Math.Clamp((SlopeDegrees - 32)/20, .4f, 1) : 0;
}

// The rig consumes relative floor heights, never a networked or predicted controller.
public readonly record struct FootingSample(float LeftRise, float RightRise, float Climb,
    float Mantle=0,float Height=0,float Heading=0,Vec? Lip=null)
{
    internal static FootingSample Brace(Vec from,Vec end,float progress,Vec lip) =>
        new(0,0,1,progress,end.Y-from.Y,MathF.Atan2(end.X-from.X,end.Z-from.Z)*180/MathF.PI,lip);

    public static FootingSample For(IFootGround ground, Pose pose, float climb)
    {
        float Rise(float side)
        {
            var p=FootMath.Offset(pose.Position,pose.Yaw,side,0,.045f);
            if (!ground.TryFloor(p,out var floor) || !Trail.Supports(floor)) return 0;
            return Math.Clamp(floor.Height-p.Y,-.24f,.24f);
        }
        return new(Rise(-.10f),Rise(.10f),Math.Clamp(climb,0,1));
    }
}

internal static class Trail
{
    // A parked truck needs the stricter ExitSolver support. Only walkers can scramble.
    internal const float MaxSlope=52;
    private static readonly float MinUp=MathF.Cos(MaxSlope*MathF.PI/180);
    internal static bool Supports(Floor f) => float.IsFinite(f.Height) &&
        f.NormalY>=MinUp && f.NormalY<=1.001f && f.WaterDepth>=0 && f.WaterDepth<=ExitSolver.MaxWaterDepth;
    internal static float Angle(Floor f) => MathF.Acos(Math.Clamp(f.NormalY,0,1))*180/MathF.PI;

    // Wading can use a real submerged bed. Match each ray against its own
    // waterline, including the downhill toes around a supported centre.
    // This is for foot contact only. Vehicle exits keep the raw depth.
    internal static Floor ForWalker(Floor floor,float? surface) =>
        floor.WaterDepth is >ExitSolver.MaxWaterDepth and <=FootMotor.EnterDepth+ExitSolver.MaxStep &&
        surface is float level && MathF.Abs(level-floor.Height-floor.WaterDepth)<=.10f
            ? floor with { WaterDepth=0 } : floor;

    private static bool Probe(IFootGround ground,Vec at,out Floor floor)
    {
        if (!ground.TryFloor(at,out floor)) return false;
        if (floor.WaterDepth>ExitSolver.MaxWaterDepth && ground is IWaterSurface water &&
            water.TryWaterSurface(at,out var level)) floor=ForWalker(floor,level);
        return Supports(floor);
    }

    // A broad, continuous bank can support a foot even past the exit threshold.
    // A vertical edge or a single steep ray surrounded by holes cannot.
    internal static bool Bank(IFootGround ground, Vec at, Floor center)
    {
        const float span=.17f;
        float relief=0;
        for (int i=0;i<4;i++)
        {
            var p=at with { X=at.X+(i==0 ? span : i==1 ? -span : 0),
                Z=at.Z+(i==2 ? span : i==3 ? -span : 0), Y=center.Height };
            if (!Probe(ground,p,out var edge)) return false;
            float difference=MathF.Abs(edge.Height-center.Height);
            if (difference>span*1.31f+.01f) return false;
            relief=MathF.Max(relief,difference);
        }
        return relief>=.08f;
    }

    internal static bool Standable(IFootGround ground, Vec at, Floor f) =>
        ExitSolver.Walkable(f) || (Supports(f) && Bank(ground,at,f));

    // The lower hemisphere touches a bank before its centre crosses the
    // seam. The centre must already be supported. A steeper neighbour
    // must be part of the same continuous face, even between two banks.
    internal static bool Shoulder(IFootGround ground,Vec feet,Floor under,float x,float z,out Floor contact)
    {
        const float span=.15f;
        contact=under;
        float length=MathF.Sqrt(x*x+z*z);
        if (!Supports(under) || length<.00001f) return false;
        var p=feet with { X=feet.X+x*span/length,Z=feet.Z+z*span/length };
        if (!Probe(ground,p,out var high) || ExitSolver.Walkable(high) ||
            high.NormalY>=under.NormalY ||
            high.Height-under.Height is <.025f or >.21f || !Bank(ground,p,high)) return false;
        contact=high;
        return true;
    }

    internal static bool Neighbour(IFootGround ground,Vec at,Floor under,out Floor contact) =>
        Shoulder(ground,at,under,1,0,out contact) || Shoulder(ground,at,under,-1,0,out contact) ||
        Shoulder(ground,at,under,0,1,out contact) || Shoulder(ground,at,under,0,-1,out contact);

    // The centre already passed Standable and failed its own tangent
    // clearance. Never borrow an adjacent bank while above the surface.
    internal static bool SteeperBank(IFootGround ground,Vec feet,Floor under,out Floor high)
    {
        high=under;
        return !ExitSolver.Walkable(under) && MathF.Abs(feet.Y-under.Height)<=.035f &&
            Neighbour(ground,feet,under,out high);
    }
}
