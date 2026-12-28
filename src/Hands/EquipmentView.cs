#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Host;

namespace HillCrew.Hands;

public sealed partial class Equipment
{
    private sealed class Tool : IDisposable
    {
        internal readonly object Owner, Root;
        internal readonly bool Hook;
        internal readonly object? Pilot;
        internal readonly Dictionary<GearPart, object> Keys = new();
        internal Panel? Lamp;
        private float previousIn = -1, previousOut = -1, previousRelease = -1, previousLatch = -1, previousGate = -1;

        internal Tool(GearAssets assets, bool hook)
        {
            Hook = hook;
            Owner = assets.Spawn(hook ? GearPart.Hook : GearPart.Case);
            Root = Live.Get(Owner, "transform");
            try
            {
                if (hook)
                {
                    var gate = Live.Get(assets.Spawn(GearPart.Gate, Root), "transform");
                    Keys[GearPart.Gate] = gate;
                    GearAssets.Require(Live.Set(gate, "localPosition", Live.Vector(HandSpace.Game(HandSpace.Hinge))),
                        "latch hinge");
                    return;
                }
                foreach (var part in new[] { GearPart.In, GearPart.Out, GearPart.Trigger, GearPart.Latch })
                    Keys[part] = Live.Get(assets.Spawn(part, Root), "transform");
                Pilot = assets.Pilot();
                assets.Spawn(GearPart.Pilot, Root, Pilot);
            }
            catch { Dispose(); throw; }
        }

        private void Move(GearPart part, HandPose pose, float next, ref float previous)
        {
            if (next == previous) return;
            var p = HandSpace.Game(RecoveryKit.Stroke(part, pose));
            GearAssets.Require(Live.Set(Keys[part], "localPosition", Live.Vector(p)), "switch position");
            previous = next;
        }

        internal void Place(Actor a)
        {
            var center = HandSpace.Point(a.Grip!.Value);
            if (!Hook) center -= Vector3.Transform(HandSpace.Grip, a.Rotation);
            var facing = Hook ? HandSpace.HookRotation(a.Rotation, a.Pose) : a.Rotation;
            GearAssets.Require(Live.Invoke(Root, "SetPositionAndRotation", out _,
                Live.Vector(HandSpace.Game(center)), GearAssets.Rotation(facing)), "grip");
            if (Hook)
            {
                if (a.Pose.GateTravel == previousGate) return;
                GearAssets.Require(Live.Set(Keys[GearPart.Gate], "localRotation",
                    GearAssets.Rotation(HandSpace.GateRotation(a.Pose))), "spring latch");
                previousGate = a.Pose.GateTravel;
                return;
            }
            Move(GearPart.In, a.Pose, a.Pose.InTravel, ref previousIn);
            Move(GearPart.Out, a.Pose, a.Pose.OutTravel, ref previousOut);
            Move(GearPart.Trigger, a.Pose, a.Pose.ReleaseTravel, ref previousRelease);
            Move(GearPart.Latch, a.Pose, a.Pose.ReleaseTravel, ref previousLatch);
            if (a.Pose.Lamp == Lamp) return;
            Lamp = a.Pose.Lamp;
            GearAssets.Light(Pilot!, Lamp.Value);
        }

        public void Dispose()
        {
            GearAssets.Destroy(Owner);
            GearAssets.Destroy(Pilot);
        }
    }

    private GearAssets? assets;
    private bool unavailable;
    private readonly Dictionary<int, Tool> tools = new();

    partial void Draw(int player, Actor a)
    {
        if (unavailable) return;
        try
        {
            if (!a.Carrying && a.Pose.Raised < .005f) { Hide(player); return; }
            if (assets == null)
            {
                if (!GearAssets.Supported) return;
                assets = new GearAssets();
            }
            if (!tools.TryGetValue(player, out var tool) || tool.Hook != a.Carrying || !Live.Alive(tool.Owner))
            {
                Hide(player);
                tools[player] = tool = new Tool(assets, a.Carrying);
            }
            tool.Place(a);
        }
        catch (Exception ex)
        {
            // Rendering must never interfere with walking, cancellation or a native release.
            unavailable = true;
            foreach (var tool in tools.Values) tool.Dispose();
            tools.Clear();
            bus.Report("Equipment", "Handheld display unavailable (" + ex.GetType().Name + "): " + ex.Message);
        }
    }

    partial void Hide(int player)
    {
        if (tools.Remove(player, out var tool)) tool.Dispose();
    }

    partial void ReleaseMeshes()
    {
        foreach (var tool in tools.Values) tool.Dispose();
        tools.Clear();
        assets?.Dispose();
        assets = null;
        unavailable = false;
    }
}
