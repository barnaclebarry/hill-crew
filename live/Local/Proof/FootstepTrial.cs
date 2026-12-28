using System;
using HillCrew.Effects;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using UnityEngine;

namespace HillCrew.Local;

// A Play command alone cannot prove that a player heard the effect. Compare
// these counters and source positions with the two client audio recordings.
internal static class FootstepTrial
{
    private static object Setting(string property)
    {
        try { return Live.Get(Live.TypeOf("UnityEngine.AudioSettings"), property); }
        catch (Exception) { return null; }
    }

    private static object Channel(object audio)
    {
        try { return Live.Call(audio, "ObserveChannel"); }
        catch (Exception) { return null; }
    }

    internal static object Brace(GameSession session, int player)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Module<WalkerModule>() is not { } walkers ||
                !walkers.TryGetHuman(player, out var rig) ||
                Live.Get(rig, "LeftPalm") is not RigContact left ||
                Live.Get(rig, "RightPalm") is not RigContact right) return null;
            return new
            {
                frame = Time.frameCount, ms = session.Host.Bus.Current.NowMs, player,
                weight = Live.Get(rig, "PushWeight"), rig.Crouched, rig.Seated, rig.Carrying,
                left = left.World, right = right.World, hip = rig.Pelvis.World,
                bootL = rig.LeftBoot.World, bootR = rig.RightBoot.World
            };
        }
        catch (Exception) { return null; }
    }

    internal static object Sample(GameSession session)
    {
        try
        {
            if (session?.Host?.Complete != true || !session.Scripted ||
                session.Host.Bus.GetService(typeof(FieldEffects)) is not FieldEffects fx) return null;
            var audio = Live.Get(fx, "audio");
            var source = Live.Get(audio, "LastSource");
            var start = Live.Get(audio, "LastStart");
            var current = start != null ? Channel(audio) : null;
            var listener = Live.TypeOf("UnityEngine.AudioListener");
            var position = Live.Get(Live.Get(source, "transform"), "position");
            bool located = Live.TryPosition(position, out var at);
            var step = Live.Get(fx, "LastStep") is StepHeard s ? new
            {
                actor = s.Player, id = s.Sequence, ms = Live.Get(fx, "LastStepMs"),
                ground = s.Value.Kind.ToString(), left = s.Value.Left, landing = s.Value.Landing,
                strength = MathF.Round(s.Value.Strength, 3), world = s.Value.World, audio = Live.Get(fx, "StepAudio")
            } : null;
            var door = Live.Get(fx, "LastDoor") is DoorClosed d ? new
            {
                actor = d.Player, id = d.Sequence, ms = Live.Get(fx, "LastDoorMs"),
                truck = d.Truck.NetworkId, generation = d.Truck.Generation,
                seat = d.Seat, entering = d.Entering, world = Live.Get(fx, "DoorPosition"), audio = Live.Get(fx, "DoorAudio")
            } : null;
            return new
            {
                frame = Time.frameCount, ms = session.Host.Bus.Current.NowMs,
                contacts = Live.Get(fx, "ContactCount"), lastContactMs = Live.Get(fx, "LastContactMs"),
                incomingSteps = Live.Get(fx, "IncomingSteps"), acceptedSteps = Live.Get(fx, "AcceptedSteps"),
                incomingDoors = Live.Get(fx, "IncomingDoors"), locatedDoors = Live.Get(fx, "LocatedDoors"),
                stage = Live.Get(audio, "Stage"), failure = Live.Get(audio, "Failure"), plays = Live.Get(audio, "Plays"),
                reserved = Live.Get(audio, "Reserved"),
                unityDisabled = Setting("unityAudioDisabled"),
                steps = Live.Get(fx, "StepCount"), doors = Live.Get(fx, "DoorCount"), step, door,
                // A short FMOD channel may have finished by this sample.
                // Its onset is read back separately from current activity.
                atPlay = start, current,
                source = Live.Alive(source) || Live.Get(start, "Playing") is true,
                playing = Live.Get(source, "isPlaying") is true || Live.Get(current, "playing") is true,
                at = located ? at : Live.Get(start, "Origin"),
                gain = Live.Get(source, "volume") ?? Live.Get(start, "Gain"),
                spatial = Live.Get(source, "spatialBlend") ?? Live.Get(start, "Spatial"),
                paused = Live.Get(listener, "pause"),
                listenerGain = Live.Get(listener, "volume")
            };
        }
        catch (Exception) { return null; }
    }
}
