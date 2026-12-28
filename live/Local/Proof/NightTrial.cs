using System;
using System.Collections;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// Passive readback only. A shadow setting and a ray hit are not proof
// that the renderer actually illuminated the target. Keep the paired image.
internal static class NightTrial
{
    private static Vec World(Vector3 v) => new(v.x, v.y, v.z);
    private static object At(object holder, string field, int player) =>
        Live.Get(holder, field) is IDictionary map ? map[player] : null;

    private static float? Pad(GameSession session, FieldEffects effects, int player, bool eye, Vector3 button)
    {
        var walkers = session.Host.Module<WalkerModule>();
        var view = Live.Get(Live.Get(walkers, "port"), "view");
        var model = eye ? Live.Get(Live.Get(effects, "sleeve"), "model") : At(view, "models", player);
        if (Live.Get(model, "Bones") is not object[] bones) return null;
        int slot = Convert.ToInt32(Enum.Parse(Live.TypeOf("HillCrew.Foot.Joint"), "ThumbL3"));
        if (bones[slot] is not Transform tip || tip == null || !tip.gameObject.activeInHierarchy) return null;
        var lengths = (System.Numerics.Vector3)Live.Call(Live.TypeOf("HillCrew.Foot.Skeleton"), "Lengths", 0);
        return MathF.Round(1000 * Vector3.Distance(button, tip.TransformPoint(0, -lengths.Z, 0)), 2);
    }

    internal static object Sample(GameSession session, int player)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Bus.GetService(typeof(FieldEffects)) is not FieldEffects fx) return null;
            int frame = Time.frameCount;
            long ms = session.Host.Bus.Current.NowMs;
            object clicks = Live.Get(fx, "Clicks");
            var actor = At(fx, "Lamps", player);
            if (actor == null) return new { player, frame, ms, active = false, clicks };
            var view = Live.Get(actor, "View");
            var motion = Live.Get(actor, "Motion");
            if (Live.Get(view, "Beam") is not Light light || light == null ||
                Live.Get(view, "Body") is not Transform body || body == null ||
                Live.Get(view, "button") is not GameObject button || button == null ||
                Live.Get(view, "lens") is not GameObject lens || lens == null) return null;
            var spot = light.transform;
            var origin = spot.position;
            var direction = spot.forward;
            bool on = light.enabled && light.gameObject.activeInHierarchy;
            bool eye = Live.Get(actor, "Eye") is true;
            bool window = Live.Get(actor, "Mount") != null;
            bool jacket = Live.Get(actor, "Docked") is true;
            var key = button.transform.TransformPoint(.004f, .026f, .054f);
            var pad = jacket || window && !eye ? null : Pad(session, fx, player, eye, key);
            var renderer = Live.Component(lens, typeof(MeshRenderer)) as MeshRenderer;
            Vec? strike = null;
            if (on && Physics.Raycast(origin, direction, out var hit, light.range,
                ~(1 << 2), QueryTriggerInteraction.Ignore)) strike = World(hit.point);
            return new
            {
                player, frame, ms, active = true, clicks, on,
                raised = Live.Get(motion, "Raised"), press = Live.Get(motion, "Press"),
                localHand = eye, jacket, window, emitter = lens.activeInHierarchy && renderer != null && renderer.enabled,
                visible = renderer != null && renderer.isVisible, housing = World(body.position),
                origin = World(origin), direction = World(direction), strike,
                shadows = light.shadows.ToString(), degrees = light.spotAngle, range = light.range,
                intensity = light.intensity, button = World(key), gloveMm = pad,
                travelMm = MathF.Round(-1000 * button.transform.localPosition.y, 2)
            };
        }
        catch (Exception) { return null; }
    }
}
