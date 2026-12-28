#nullable enable
using System;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using static HillCrew.Foot.Skeleton;
using static HillCrew.Hands.GearAssets;

namespace HillCrew.Effects;

// The world spot and the housing have distinct transforms only while a
// passenger is looking through the hood camera. The beam stays shared.
internal sealed class LampView : IDisposable
{
    private readonly object? shell, button, lens, glass, bracket;
    private readonly object spot;
    internal readonly object Beam;
    internal readonly object? Body;
    private bool? powered, held;
    private bool clamped;
    private float pressed = -1;

    internal LampView(GearAssets? assets)
    {
        spot = Activator.CreateInstance(Live.TypeOf("UnityEngine.GameObject"), "HillCrew Beam")!;
        try
        {
            Beam = Add(spot, "Light");
            object Value(string type, string member) => Enum.Parse(Live.TypeOf("UnityEngine." + type), member);
            Require(Live.Set(Beam, "enabled", false) &&
                Live.Set(Beam, "type", Value("LightType", "Spot")) &&
                Live.Set(Beam, "range", 26f) && Live.Set(Beam, "spotAngle", 38f) &&
                Live.Set(Beam, "innerSpotAngle", 16f) && Live.Set(Beam, "intensity", 17f) &&
                Live.Set(Beam, "color", Tint(0xFFF2D1)) &&
                Live.Set(Beam, "shadows", Value("LightShadows", "Hard")) &&
                Live.Set(Beam, "shadowBias", .045f) && Live.Set(Beam, "shadowNormalBias", .16f) &&
                Live.Set(Beam, "shadowNearPlane", .04f), "flashlight beam");
            if (assets == null) return;
            shell = assets.Spawn("Torch", LampKit.Casing);
            Body = Live.Get(shell, "transform");
            button = assets.Spawn("TorchButton", LampKit.Button, Body);
            glass = assets.Pilot();
            lens = assets.Spawn("TorchLens", LampKit.Lens, Body, glass);
            bracket = assets.Spawn("TorchClamp", LampKit.Clamp);
            Require(Live.Invoke(bracket, "SetActive", out _, false), "flashlight clamp");
        }
        catch { Dispose(); throw; }
    }

    private static void Place(object owner, Vector3 position, Quaternion rotation) =>
        Require(Live.Invoke(Live.Get(owner, "transform"), "SetPositionAndRotation", out _,
            Live.Vector(Game(position)), Rotation(rotation)), "lamp position");

    internal void Show(Link world, Link display, LampMotion motion, Quaternion? mount, bool passengerEye)
    {
        Place(spot, world.Point(0, 0, LampKit.LensZ + .006f), world.Q);
        if (powered != motion.Powered)
        {
            Require(Live.Set(Beam, "enabled", motion.Powered), "switch");
            if (glass != null)
            {
                var color = Tint(motion.Powered ? 0xFFF2D1u : 0x506163u);
                Live.Set(glass, "color", color);
                if (Live.Call(glass, "HasProperty", "_EmissionColor") is true)
                    Live.Call(glass, "SetColor", "_EmissionColor", color);
            }
            powered = motion.Powered;
        }
        if (shell == null) return;
        Place(shell, display.P, display.Q);
        if (pressed != motion.Press)
        {
            Require(Live.Set(Live.Get(button, "transform"), "localPosition",
                Live.Vector(new(0, -HumanRig.Travel * motion.Press, 0))), "lamp button");
            pressed = motion.Press;
        }
        if (held != passengerEye)
        {
            var mode = Enum.Parse(Live.TypeOf("UnityEngine.Rendering.ShadowCastingMode"), passengerEye ? "Off" : "On");
            var renderer = Live.TypeOf("UnityEngine.MeshRenderer");
            foreach (var part in new[] { shell, button, lens })
                Live.Set(Live.Component(part, renderer), "shadowCastingMode", mode);
            held = passengerEye;
        }
        bool showClamp = mount.HasValue && !passengerEye;
        if (showClamp) Place(bracket!, world.P, mount!.Value);
        if (clamped != showClamp)
        {
            Require(Live.Invoke(bracket, "SetActive", out _, showClamp), "window mount");
            clamped = showClamp;
        }
    }

    public void Dispose()
    {
        Destroy(spot);
        Destroy(shell);
        Destroy(glass);
        Destroy(bracket);
    }
}
