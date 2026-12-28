#nullable enable
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Hands;
using HillCrew.V1;

namespace HillCrew.Effects;

public sealed partial class FieldEffects
{
    private readonly record struct Contribution(uint Id, Shove Push, long Until);
    private readonly Dictionary<int, Contribution> pushes = new();
    private readonly List<int> lost = new();

    partial void BindVisuals()
    {
        listeners.Add(bus.On<ShoveApplied>(PushAccepted));
        listeners.Add(bus.On<TruckLost>(m =>
        {
            lost.Clear();
            foreach (var p in pushes)
                if (p.Value.Push.Truck == m.Truck) lost.Add(p.Key);
            foreach (int id in lost) ReleasePush(id);
            LoseLampTruck(m.Truck);
        }));
        BindLamps();
    }

    private void PushAccepted(ShoveApplied message)
    {
        var (id, seq, shove) = message;
        if (seq == 0 || !people.TryGetValue(id, out var state) || state.Mode != Mode.Walking ||
            shove.Truck.Generation == 0 || bus.FindTruck(shove.Truck) == null ||
            !FootMath.Valid(shove.Direction) || !FootMath.Valid(shove.Contact)) return;
        long now = bus.Current.NowMs;
        if (pushes.TryGetValue(id, out var previous))
        {
            // A held shove refreshes its sequence every 100 ms. A delayed
            // duplicate cannot restart a released or timed-out press.
            if (seq == previous.Id)
            {
                if (shove.Truck != previous.Push.Truck || !previous.Push.Active || now >= previous.Until) return;
            }
            else if (unchecked((int)(seq - previous.Id)) < 0) return;
        }
        pushes[id] = new(seq, shove, now + 350);
        Service<Equipment>()?.Brace(id, shove.Active);
    }

    private void ReleasePush(int player)
    {
        if (!pushes.TryGetValue(player, out var old) || !old.Push.Active) return;
        pushes[player] = old with { Push = old.Push with { Active = false } };
        Service<Equipment>()?.Brace(player, false);
    }

    partial void PrepareVisuals(HumanRig rig, Pose pose, bool eye, float pitch, float? eyeAdvance)
    {
        Shove? current = null;
        if (pushes.TryGetValue(pose.Player, out var p) && p.Push.Active)
        {
            if (bus.Current.NowMs >= p.Until || pose.Carrying) ReleasePush(pose.Player);
            else current = p.Push;
        }
        rig.SetPush(pose, current, bus.Current.DeltaSeconds);
        PrepareLamp(rig, pose, eye, pitch, eyeAdvance);
    }

    partial void StateChanged(CrewState next)
    {
        if (next.Mode != Mode.Walking) ReleasePush(next.Player);
        LampStateChanged(next);
    }

    partial void ForgetVisuals(int player)
    {
        pushes.Remove(player);
        ForgetLamp(player);
    }

    partial void ClearVisuals()
    {
        pushes.Clear();
        lost.Clear();
        ClearLamps();
    }

    partial void BindLamps();
    partial void PrepareLamp(HumanRig rig, Pose pose, bool eye, float pitch, float? eyeAdvance);
    partial void LampStateChanged(CrewState next);
    partial void LoseLampTruck(Truck truck);
    partial void ForgetLamp(int player);
    partial void ClearLamps();
}
