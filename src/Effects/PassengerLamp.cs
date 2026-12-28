#nullable enable
using System;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

public sealed partial class FieldEffects
{
    internal static bool CameraFrame(out Link frame)
    {
        frame = default;
        var camera = Live.Get(Live.TypeOf("UnityEngine.Camera"), "main");
        var transform = Live.Get(camera, "transform");
        var q = Live.Get(transform, "rotation");
        if (!Live.TryPosition(Live.Get(transform, "position"), out var eye) ||
            Live.Get(q, "x") is not float x || Live.Get(q, "y") is not float y ||
            Live.Get(q, "z") is not float z || Live.Get(q, "w") is not float w) return false;
        var rotation = new Quaternion(x, y, z, w);
        if (!FootMath.Valid(eye) || rotation.LengthSquared() is not (> .9f and < 1.1f)) return false;
        float zOffset = Live.Get(camera, "nearClipPlane") is float near && float.IsFinite(near) ?
            Math.Clamp(near - .205f, 0, .16f) : 0;
        var point = V(eye) + Vector3.Transform(new Vector3(0, -1.55f, zOffset), rotation);
        frame = new(point, Quaternion.Normalize(rotation));
        return true;
    }

    // Called after the final local vehicle view. A passenger has an
    // independent hood camera. The lamp body follows that local glove
    // only in this view. Its real spot stays on the same window mount.
    public void RenderPassenger(bool active)
    {
        if (disposed) return;
        int player = bus.Current.Me;
        if (!Lamps.TryGetValue(player, out var lamp) || lamp.Mount == null ||
            !people.TryGetValue(player, out var rider) || rider.Mode != Mode.Riding) return;
        try
        {
            if (!active || !CameraFrame(out var frame))
            {
                if (!lamp.Eye) return;
                sleeve?.Hide();
                lamp.Eye = false;
                lamp.Thumb = null;
                lamp.Display = lamp.World;
            }
            else
            {
                if (seated?.Player != player)
                {
                    sleeve?.Dispose();
                    sleeve = null;
                    seated = new HumanRig(player);
                }
                var motion = lamp.Motion;
                sleeve ??= new UnityHumanView.LampSleeve(seated.Jacket);
                seated.SetLamp(new(0, 0, 1), motion.Raised, motion.Press, true, 0, 0);
                // The final camera can be reapplied twice within one frame.
                // Drive this pose from the shared switch stroke, never a timer.
                seated.Walk(new(player, default, 0, 0, false), 0);
                sleeve.Draw(seated,frame,FieldWeather.Appearance(bus,player));
                var grip = seated.LampDisplay;
                lamp.Eye = true;
                lamp.Thumb = Game(frame.Point(V(seated.LeftThumbPad.World)));
                lamp.Display = new(frame.Point(V(grip.World)), frame.Q * grip.Rotation);
            }
            PresentLamp(player, lamp);
        }
        catch (Exception error) { LampFailed(player, error); }
    }
}
