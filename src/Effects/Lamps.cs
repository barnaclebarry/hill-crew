#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

public sealed partial class FieldEffects
{
    internal sealed class Lamp
    {
        internal readonly LampMotion Motion = new();
        internal LampView? View;
        internal Link World, Display;
        internal Quaternion? Mount;
        internal Truck Truck;
        internal Vec? Thumb;
        internal long LastPose, Heard;
        internal bool Click, Eye, Docked;
    }

    internal readonly Dictionary<int, Lamp> Lamps = new();
    private GearAssets? lamps;
    private UnityHumanView.LampSleeve? sleeve;
    private HumanRig? seated;
    private bool unavailable;
    internal int Clicks { get; private set; }

    partial void BindLamps()
    {
        listeners.Add(bus.On<FallStart>(f=>ForgetLamp(f.Player)));
        listeners.Add(bus.On<LampState>(state =>
        {
            int id = state.Player;
            if (!people.TryGetValue(id, out var actor) || actor.Mode == Mode.Driving || unavailable) return;
            if (!state.Value.On && state.Snapshot) { ForgetLamp(id); return; }
            if (!Lamps.TryGetValue(id, out var lamp))
            {
                if (!state.Value.On) return;
                lamp = Lamps[id] = new Lamp { LastPose = bus.Current.NowMs };
            }
            lamp.Motion.Accept(state.Value, state.Snapshot);
            if (state.Snapshot) lamp.Click = false;
            lamp.Heard = bus.Current.NowMs;
        }));
        listeners.Add(bus.On<SeatPose>(MountLamp));
        listeners.Add(bus.On<Frame>(frame =>
        {
            if (Lamps.Count == 0) return;
            lost.Clear();
            // The host retires an unrefreshed beam after 1.5 s. Also remove
            // a missing seat or a stale local display if no more poses arrive.
            foreach (var p in Lamps)
            {
                var lamp = p.Value;
                if (frame.NowMs - lamp.Heard > 1900) lost.Add(p.Key);
                else if (frame.NowMs - lamp.LastPose > 600 && lamp.View != null)
                {
                    // A returning camera or temporarily absent seat must not
                    // replay the switch if the same lamp is still confirmed.
                    lamp.View.Dispose();
                    lamp.View = null;
                    lamp.Mount = null;
                    lamp.Eye = false;
                    if (p.Key == frame.Me) sleeve?.Hide();
                }
            }
            foreach (int id in lost) ForgetLamp(id);
        }));
    }

    private bool AdvanceLamp(int id, Lamp lamp)
    {
        lamp.LastPose = bus.Current.NowMs;
        lamp.Click |= lamp.Motion.Advance(bus.Current);
        if (!lamp.Motion.Stowed) return lamp.Motion.Raised > 0;
        ForgetLamp(id);
        return false;
    }

    partial void PrepareLamp(HumanRig rig, Pose pose, bool eye, float pitch, float? eyeAdvance)
    {
        if (!Lamps.TryGetValue(pose.Player, out var lamp) || !AdvanceLamp(pose.Player, lamp))
        {
            rig.SetLamp(default, 0, 0, false, 0, null);
            return;
        }
        var motion = lamp.Motion;
        rig.SetLamp(motion.Direction, motion.Raised, motion.Press, eye, pitch, eyeAdvance);
    }

    partial void ObserveVisuals(HumanRig rig)
    {
        if (rig.Seated || !Lamps.TryGetValue(rig.Player, out var lamp) || lamp.Motion.Raised <= 0 ||
            !people.TryGetValue(rig.Player, out var actor) || actor.Mode != Mode.Walking) return;
        var grip = rig.LampDisplay;
        lamp.World = lamp.Display = new(V(grip.World), grip.Rotation);
        lamp.Mount = null;
        lamp.Docked = rig.LampDock > 0;
        lamp.Thumb = lamp.Docked ? null : rig.LeftThumbPad.World;
        PresentLamp(rig.Player, lamp);
    }

    private void MountLamp(SeatPose seat)
    {
        if (seat.Seat is <1 or >3 || Lamps.Count == 0 || !FootMath.Valid(seat.World) ||
            !FootMath.Valid(seat.EulerDegrees) || bus.FindTruck(seat.Truck) == null) return;
        foreach (var actor in people.Values)
        {
            if (actor.Mode != Mode.Riding || actor.Current != seat.Truck || actor.Seat != seat.Seat ||
                !Lamps.TryGetValue(actor.Player, out var lamp) || !AdvanceLamp(actor.Player, lamp)) continue;
            // Stay clear of the bodywork. Both clients use the same vehicle
            // transform, never the driver's heading or the local camera.
            var layout = SeatLayout.Standard;
            bool measured=cabin.TryGetValue((seat.Truck,seat.Seat),out var slot);
            if (!measured && seat.Seat>1) continue;
            float side=seat.Seat==2 ? -1 : 1;
            float window=measured ? slot.LocalDoor.X-slot.LocalPosition.X : layout.RightDoor.X-layout.Passenger.X;
            var mount = SeatLayout.World(seat.World, seat.EulerDegrees,
                new(window + side*.105f, .717f, .07f));
            lamp.Mount = Turn(seat.EulerDegrees.X, seat.EulerDegrees.Y, seat.EulerDegrees.Z);
            lamp.World = new(V(mount), HumanRig.AimLamp(V(lamp.Motion.Direction)));
            lamp.Truck = seat.Truck;
            if (!lamp.Eye) { lamp.Display = lamp.World; lamp.Thumb = null; }
            lamp.Docked = false;
            PresentLamp(actor.Player, lamp);
        }
    }

    private void PresentLamp(int player, Lamp lamp)
    {
        try
        {
            if (lamp.View == null)
            {
                if (GearAssets.Supported) lamps ??= new GearAssets();
                lamp.View = new LampView(lamps);
            }
            lamp.View.Show(lamp.World, lamp.Display, lamp.Motion, lamp.Mount, lamp.Eye);
            if (lamp.Click && audio.Play(new(Impact.Switch, GroundKind.Unknown,
                Game(lamp.World.Point(HumanRig.Switch(1))), .58f, lamp.Motion.Powered ? 1 : 0))) ++Clicks;
            lamp.Click = false;
        }
        catch (Exception error) { LampFailed(player, error); }
    }

    private void LampFailed(int player, Exception error)
    {
        ForgetLamp(player);
        if (!unavailable) bus.Report("Effects", "Flashlight unavailable. " + error.GetBaseException().Message);
        unavailable = true;
    }

    partial void LampStateChanged(CrewState next)
    {
        if (!Lamps.TryGetValue(next.Player, out var lamp)) return;
        if (next.Mode == Mode.Driving || next.Mode == Mode.Riding && lamp.Truck.Generation != 0 &&
            next.Current != lamp.Truck) { ForgetLamp(next.Player); return; }
        if (next.Mode == Mode.Walking && lamp.Truck.Generation != 0)
        {
            lamp.Truck = default;
            lamp.Mount = null;
            lamp.Eye = false;
            if (next.Player == bus.Current.Me) sleeve?.Hide();
        }
    }

    partial void LoseLampTruck(Truck truck)
    {
        foreach (var state in people.Values)
            if (state.Mode == Mode.Riding && state.Current == truck) ForgetLamp(state.Player);
    }

    partial void ForgetLamp(int player)
    {
        if (!Lamps.Remove(player, out var lamp)) return;
        lamp.View?.Dispose();
        if (seated?.Player == player) sleeve?.Hide();
    }

    partial void ClearLamps()
    {
        foreach (var lamp in Lamps.Values) lamp.View?.Dispose();
        Lamps.Clear();
        sleeve?.Dispose();
        sleeve = null;
        seated = null;
        lamps?.Dispose();
        lamps = null;
        unavailable = false;
        Clicks = 0;
    }
}
