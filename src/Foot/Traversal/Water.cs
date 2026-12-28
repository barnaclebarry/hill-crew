using System;
using HillCrew.V1;

namespace HillCrew.Foot;

// Independent of the bed ray. A water layer or missing tile alone does
// not give a swimmer a surface to follow.
internal interface IWaterSurface
{
    bool TryWaterSurface(Vec near,out float y);
}

internal sealed partial class FootMotor
{
    internal const float SwimDepth=1.35f, EnterDepth=1.40f, LeaveDepth=1.20f;
    private const float StandDepth=.80f, SwimSpeed=1.65f;
    private bool Swimming => Pose.Water==WaterMotion.Swimming;
    private Vec? openWater;
    private float bedRetry;

    private static float? Surface(IFootGround world,Vec at) =>
        world is IWaterSurface water && water.TryWaterSurface(at,out var y) && float.IsFinite(y) ? y : null;

    // Only a verified water column can override the strict *vehicle* depth
    // limit. Retain the real normal, elevation and obstruction checks when
    // wading. At swim depth the bottom may be entirely out of ray range.
    private bool Column(float? surface,bool hit,Floor floor,out float target)
    {
        target=0;
        if (surface is not float level) return false;
        if (hit && level-floor.Height<(Swimming ? LeaveDepth : EnterDepth)) return false;
        target=MathF.Max(level-SwimDepth,hit ? floor.Height : float.NegativeInfinity);
        return true;
    }

    private void Wet(float? surface,Vec feet,bool afloat)
    {
        float depth=(surface ?? feet.Y)-feet.Y;
        bool swimming=afloat && depth is >=LeaveDepth-.09f and <=SwimDepth+.09f;
        Pose=Pose with { Water=swimming ? WaterMotion.Swimming : depth>0 ? WaterMotion.Wading : WaterMotion.Dry,
            SurfaceY=depth>0 ? surface.Value : 0,
            SwimDirection=default, Stroke=swimming ? Pose.Stroke : 0 };
        if (!swimming) return;
        Grounded=jumping=hopUsed=false;
        buffered=grace=vertical=unsupportedFor=0;
        velocity=default;
        Traversal=new(TraversalPhase.Swimming,lastSafe,0,0,0,"");
    }

    private void Stroke(Vec delta,float seconds)
    {
        if (!Swimming) return;
        float distance=MathF.Sqrt(delta.X*delta.X+delta.Z*delta.Z);
        bool moving=distance>.0001f;
        Pose=Pose with { Stroke=(Pose.Stroke+seconds*(moving ? .85f : .35f))%1f,
            SwimDirection=moving ? new Vec(delta.X/distance,0,delta.Z/distance) : default };
    }

    internal bool RecoverWater(IFootGround world,Vec at)
    {
        if (Pose.Water==WaterMotion.Dry || Surface(world,at) is not float y ||
            MathF.Abs(y-Pose.SurfaceY)>.10f || !world.CanStand(at,ExitSolver.Radius,BodyHeight)) return false;
        if (Swimming) return y-at.Y is >=LeaveDepth-.09f and <=SwimDepth+.09f;
        return world.TryFloor(at,out var floor) && MathF.Abs(floor.Height-at.Y)<=SupportSlack(floor) &&
            Trail.Standable(world,at,Trail.ForWalker(floor,y));
    }

    // Probe from the measured waterline. Never make the submerged feet a
    // substitute for the lip. A dry landing must support both boots.
    internal bool Shore(IFootGround world,Vec from,Vec direction,bool carrying,out Vec end,out Vec lip) =>
        Shore(world,from,direction,carrying,out end,out lip,out _);

    private bool Shore(IFootGround world,Vec from,Vec direction,bool carrying,out Vec end,out Vec lip,out RideContact anchor)
    {
        end=lip=default;
        anchor=default;
        float length=MathF.Sqrt(direction.X*direction.X+direction.Z*direction.Z);
        if (!Swimming || !(length>.01f) || Surface(world,from) is not float water ||
            MathF.Abs(water-Pose.SurfaceY)>.1f) return false;
        Vec At(float ahead) => new(from.X+direction.X*ahead/length,water,from.Z+direction.Z*ahead/length);
        for (int i=0;i<4;i++)
        {
            float reach=.39f+.10f*i;
            if (!world.TryFloor(At(reach),out var edge) || !ExitSolver.Walkable(edge)) continue;
            if (edge.Height-water>(carrying ? 0 : .30f) || edge.Height-water<-.42f) return false;
            var pad=At(reach+.32f);
            if (!world.TryFloor(pad,out var top) || MathF.Abs(edge.Height-top.Height)>.12f ||
                top.Height-water>(carrying ? 0 : .30f)) return false;
            pad=pad with {Y=top.Height};
            if (!Ledge.Supported(world,pad,BodyHeight)) return false;
            var contact=At(reach) with {Y=edge.Height};
            if (Ledge.OnTruck(world,contact,pad) && !Ledge.ParkedDeck(world,from,contact,pad,out anchor)) return false;
            end=pad;
            lip=contact;
            return true;
        }
        return false;
    }
}
