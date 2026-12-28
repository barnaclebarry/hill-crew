using HillCrew.V1;

namespace HillCrew.Foot;

internal sealed partial class FootMotor
{
    private const float CrouchWalk=1.25f;
    private float rising;
    internal bool HeadroomBlocked { get; private set; }
    private float BodyHeight => ExitSolver.BodyHeight(Pose.Crouched);

    // Only accepted stance changes are sent to the view, rig and network.
    // The request to stand remains local until the full-height sweep is clear.
    internal bool Toggle(IFootGround world,IFootPort port)
    {
        if (climbing.HasValue || !Grounded && Traversal.Phase!=TraversalPhase.Waiting) return false;
        if (rising>0) { rising=0; return true; }
        bool lower=!Pose.Crouched;
        if (lower && Pose.Water==WaterMotion.Wading && Pose.SurfaceY-Pose.Position.Y>=StandDepth) return false;
        if (!world.CanStand(Pose.Position,ExitSolver.Radius,ExitSolver.BodyHeight(lower))) return false;
        buffered=0;
        if (lower) SetCrouched(port,true);
        else rising=.22f;
        return true;
    }

    private void SetCrouched(IFootPort port,bool value)
    {
        if (port is UnityFootPort unity) unity.Resize(ExitSolver.BodyHeight(value));
        Pose=Pose with { Crouched=value };
    }

    private void CheckRise(IFootGround world,IFootPort port,Vec feet,float dt)
    {
        if (rising<=0) return;
        if (!Grounded || !world.CanStand(feet,ExitSolver.Radius,ExitSolver.Height))
        {
            rising=0;
            HeadroomBlocked=true;
            return;
        }
        rising-=dt;
        if (rising<=0) SetCrouched(port,false);
    }

    internal static void BindBody(IFootPort port,Vec feet,float height)
    {
        if (port is UnityFootPort unity) unity.SetBody(true,feet,height);
        else port?.SetBody(true,feet);
    }
}
