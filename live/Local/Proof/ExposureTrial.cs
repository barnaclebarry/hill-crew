using System;
using System.Collections;
using System.Runtime.CompilerServices;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;
using UnityEngine.Rendering;

namespace HillCrew.Local;

// Pair these samples with the supervisor's clean, exposed, sheltered,
// wading and immersed images. Read the actual bound palette after each
// upload, comparing the same person across views and clients.
internal static class ExposureTrial
{
    internal static bool Enabled { get; set; }
    private sealed class Ink
    {
        public Ink() { }
        internal int Update=-1;
        internal uint Color;
    }

    private static readonly ConditionalWeakTable<object,Ink> colors=new();

    private static object Palette(object model)
    {
        if (Live.Get(model,"Surface") is not Wear surface ||
            Live.Get(model,"PaletteUpdates") is not int updates ||
            Live.Get(model,"Atlas") is not Texture2D atlas || atlas==null ||
            Live.Get(model,"Material") is not Material mat || mat==null ||
            mat.mainTexture!=atlas || atlas.width!=16 || atlas.height!=16 || !atlas.isReadable) return null;
        var ink=colors.GetOrCreateValue(model);
        if (ink.Update!=updates)
        {
            uint value=2166136261;
            var pixels=atlas.GetPixels32(0);
            if (pixels==null || pixels.Length!=256) return null;
            for (int i=0;i<256;i++)
            {
                var p=pixels[i];
                value=unchecked((value^(uint)(p.r|p.g<<8|p.b<<16|p.a<<24))*16777619);
            }
            ink.Color=value;
            ink.Update=updates;
        }
        return new { surface, updates, ink=ink.Color };
    }

    private static object Arm(object sleeve) => Live.Get(sleeve,"Visible") is true ?
        Palette(Live.Get(sleeve,"model")) : null;

    internal static object Sample(GameSession session,int player)
    {
        try
        {
            if (session?.Host?.Complete!=true || !session.Scripted ||
                session.Host.Bus.GetService(typeof(FieldWeather)) is not FieldWeather fx ||
                session.Host.Module<WalkerModule>() is not { } walker ||
                !walker.TryGetHuman(player,out var rig) ||
                Live.Get(Live.Get(Live.Get(walker,"port"),"view"),"models") is not IDictionary models ||
                models[player] is not object model || Live.Get(model,"Skins") is not object[] skins ||
                skins.Length!=4 || Live.Get(rig,"Coating") is not Wear layers) return null;
            var bus=session.Host.Bus;
            bool local=player==bus.Current.Me;
            int drawn=0,shadow=0;
            for (int i=0;i<skins.Length;i++)
            {
                if (skins[i] is not SkinnedMeshRenderer skin || skin==null || !skin.enabled ||
                    !skin.gameObject.activeInHierarchy) continue;
                if (skin.shadowCastingMode!=ShadowCastingMode.ShadowsOnly) drawn|=1<<i;
                if (skin.shadowCastingMode!=ShadowCastingMode.Off) shadow|=1<<i;
            }
            return new
            {
                player, local, frame=Time.frameCount, ms=bus.Current.NowMs,
                rig.Seated, rig.Water, rig.SurfaceY, falling=Live.Get(rig,"Falling"),
                drawn, shadow, eye=Live.Get(model,"EyeView"), layers, model=Palette(model),
                witness=ExposureWitness.Read(bus,player,rig,layers,model,skins,drawn),
                left=local ? Arm(Live.Get(bus.GetService(typeof(FieldEffects)),"sleeve")) : null,
                right=local ? Arm(Live.Get(bus.GetService(typeof(Equipment)),"glove")) : null,
                weatherCase=local ? WeatherPair.Read(bus,rig) : null,
                sky=Live.Get(fx,"Sky"), sent=Live.Get(fx,"Sent"), received=Live.Get(fx,"Received"),
                emitted=Live.Get(fx,"SpraySent"), hits=Live.Get(fx,"Sprayed"),
                touches=Live.Get(fx,"TireTouches"), source=Live.Get(fx,"LastSpray")
            };
        }
        catch (Exception) { return null; }
    }
}
