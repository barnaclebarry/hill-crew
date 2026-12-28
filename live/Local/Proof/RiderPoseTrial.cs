using System;
using System.Collections;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

namespace HillCrew.Local;

// Passive sampling for the two supervised views. Renderer state alone
// cannot establish visibility through a window or clearance from sheet metal.
// Pair BedStand, BedSit, Bend, Brake, Grip, Hang and Release images at both
// partial and steady weights. Only the hood-view passenger sees the lever.
internal static class RiderPoseTrial
{
    private static Vec World(Vector3 p) => new(p.x,p.y,p.z);
    private static Vector3 Palm(object[] bones, int side) =>
        ((Transform)bones[side < 0 ? 20 : 23]).TransformPoint(-side * .036f,-.069f,0);

    private static object Brake(Equipment gear)
    {
        var model = Live.Get(Live.Get(gear,"glove"),"model");
        if (Live.Get(gear,"BrakeVisible") is not true || Live.Get(model,"Bones") is not object[] bones ||
            Live.Get(gear,"lever") is not GameObject lever || lever == null || !lever.activeInHierarchy ||
            Live.Get(model,"Skins") is not object[] skins) return null;
        var hand = Palm(bones,1);
        var grip = lever.transform.position;
        int active = 0;
        foreach (var part in skins)
            if (part is SkinnedMeshRenderer skin && skin != null && skin.enabled && skin.gameObject.activeInHierarchy &&
                skin.shadowCastingMode == ShadowCastingMode.Off) ++active;
        return new
        {
            hand = World(hand), grip = World(grip), gapMm = MathF.Round(1000*Vector3.Distance(hand,grip),2),
            sleeveParts = active, sequence = Live.Get(gear,"brakeSequence")
        };
    }

    internal readonly record struct SkinFrame(object[] Bones,bool First,int Mask,int Shadow)
    {
        public Vector3 Left => Palm(Bones,-1);
        public Vector3 Right => Palm(Bones,1);
    }

    // Read the rendered skeleton indexed by the rider. On a driver client
    // this must be the other actor, independent of the local camera.
    internal static SkinFrame? ReadSkin(WalkerModule walker,int player)
    {
        if (Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models ||
            models[player] is not object model || Live.Get(model,"Bones") is not object[] bones ||
            bones.Length != 55 || Live.Get(model,"Skins") is not object[] skins || skins.Length != 4)
            return null;
        int mask = 0, shadow = 0;
        for (int i = 0; i < skins.Length; ++i)
        {
            var skin = (SkinnedMeshRenderer)skins[i];
            if (!skin.enabled || !skin.gameObject.activeInHierarchy) continue;
            if (skin.shadowCastingMode != ShadowCastingMode.Off) shadow |= 1 << i;
            if (skin.shadowCastingMode != ShadowCastingMode.ShadowsOnly) mask |= 1 << i;
        }
        return new(bones,Live.Get(model,"EyeView") is true,mask,shadow);
    }

    internal static object Sample(GameSession session, int player)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Module<WalkerModule>() is not { } walker ||
                !walker.TryGetHuman(player,out var rig) || ReadSkin(walker,player) is not { } skin)
                return null;
            var frame = session.Host.Bus.Current;
            Vec Point(int index) => World(((Transform)skin.Bones[index]).position);
            return new
            {
                player, frame = Time.frameCount, ms = frame.NowMs, local = frame.Me == player,
                first = skin.First, mask = skin.Mask, shadow = skin.Shadow, rig.Seated, rig.Crouch,
                bed = Live.Get(rig,"BedWeight"), deck = Live.Get(rig,"OnDeck"), grip = Live.Get(rig,"GripWeight"),
                hang = Live.Get(rig,"Hanging"), hip = Point(0), head = Point(4),
                palmL = World(skin.Left), palmR = World(skin.Right),
                ankleL = Point(14), ankleR = Point(17), soleL = rig.LeftBoot.World, soleR = rig.RightBoot.World,
                brake = frame.Me == player && session.Host.Bus.GetService(typeof(Equipment)) is Equipment gear
                    ? Brake(gear) : null
            };
        }
        catch (Exception) { return null; }
    }
}
