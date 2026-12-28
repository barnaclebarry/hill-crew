using System;
using System.Collections;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

namespace HillCrew.Local;

// Passive, supervised observer. Counts of emitted or live particles do not
// establish visibility. Use the paired images for occlusion at the waterline.
internal static class SwimFrames
{
    internal static object Sample(GameSession session, int player)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Bus.GetService(typeof(FieldEffects)) is not FieldEffects effects ||
                session.Host.Module<WalkerModule>() is not { } walker ||
                !walker.TryGetHuman(player, out var rig) ||
                Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models ||
                models[player] is not object model || Live.Get(model,"Bones") is not object[] bones ||
                bones.Length != 55 || Live.Get(model,"Skins") is not object[] skins || skins.Length != 4)
                return null;
            Vec Point(int index)
            {
                var p = ((Transform)bones[index]).position;
                return new(p.x, p.y, p.z);
            }
            int mask = 0, shadow = 0;
            for (int i = 0; i < skins.Length; ++i)
            {
                var skin = (SkinnedMeshRenderer)skins[i];
                if (!skin.enabled || !skin.gameObject.activeInHierarchy) continue;
                if (skin.shadowCastingMode != ShadowCastingMode.Off) shadow |= 1 << i;
                if (skin.shadowCastingMode != ShadowCastingMode.ShadowsOnly) mask |= 1 << i;
            }
            var camera = Camera.main;
            bool located = Live.TryPosition(Live.Get(Live.Get(camera,"transform"),"position"), out var eye);
            var last = Live.Get(effects, "LastSurface") is StepHeard step ? new
            {
                actor = step.Player, id = step.Sequence, cue = Live.Get(effects,"SurfaceCue"),
                point = step.Value.World, left = step.Value.Left, strength = step.Value.Strength
            } : null;
            var water = Live.Get(effects, "water");
            return new
            {
                frame = Time.frameCount, ms = session.Host.Bus.Current.NowMs, player,
                local = session.Host.Bus.Current.Me == player,
                mode = rig.Water.ToString(), rig.SurfaceY, rig.Immersion, rig.Carrying, rig.Crouch,
                stroke = Live.Get(rig,"Stroke"), treading = Live.Get(rig,"Sculling"),
                weight = Live.Get(rig,"FloatWeight"), deck = Live.Get(rig,"deck"),
                lampDraw = Live.Get(rig,"lampDraw"), dock = Live.Get(rig,"LampDock"),
                head = Point(4), wristL = Point(20), wristR = Point(23), hip = Point(0),
                left = Point(14), right = Point(17), soleL = rig.LeftBoot.World, soleR = rig.RightBoot.World,
                observer = located ? eye : (Vec?)null, mask, shadow, last,
                contacts = Live.Get(effects,"SurfaceCount"), rings = Live.Get(effects,"RippleCount"),
                spray = Live.Get(effects,"SprayCount"), active = Live.Get(effects,"ActiveRipples"),
                stockRing = Live.Get(effects,"StockRipple"), stockSpray = Live.Get(effects,"StockSpray"),
                liveRings = Live.Get(Live.Get(water,"rim"),"particleCount"),
                liveDrops = Live.Get(Live.Get(water,"mist"),"particleCount")
            };
        }
        catch (Exception) { return null; }
    }
}
