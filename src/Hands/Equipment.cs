#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Hands;

/// <summary>Observer only. Attachment and cable motion belong to the stock path.</summary>
public sealed partial class Equipment : IDisposable
{
    private sealed class Actor
    {
        internal readonly HandMotion Motion = new();
        internal HandPose Pose;
        internal bool Carrying, NearAnchor, Bracing;
        internal bool? Loose;
        internal Vec? Grip;
        internal Quaternion Rotation;
        internal Vec Thumb, Index;
        internal Truck Source;
        internal uint Cable;
        internal Direction Button;
        internal long Pending, Rejected, Release, Prepared = -1;
        internal void Stop()
        {
            Button = Direction.Neutral;
            Pending = 0;
        }
    }

    private readonly record struct Reading(WinchReadback Value, long Seen, Direction Motion, long Changed);
    private readonly ICrew bus;
    private readonly List<IDisposable> observers = new();
    private readonly Dictionary<int, Actor> actors = new();
    private readonly Dictionary<Truck, Reading> cables = new();
    private readonly HashSet<int> seated = new();
    private readonly List<int> expired = new();
    private bool disposed;
    private long Now => bus.Current.NowMs;

    public Equipment(ICrew bus)
    {
        this.bus = bus;
        observers.Add(bus.On<Reset>(_ => Clear()));
        observers.Add(bus.On<Frame>(Sweep));
        observers.Add(bus.On<FallStart>(fall =>
        {
            if (actors.TryGetValue(fall.Player,out var actor)) actor.Stop();
            Hide(fall.Player);
        }));
        observers.Add(bus.On<MemberLeft>(m => { seated.Remove(m.Player); Remove(m.Player); }));
        observers.Add(bus.On<CrewState>(s =>
        {
            if (s.Mode == Mode.Walking) seated.Remove(s.Player);
            else { seated.Add(s.Player); Remove(s.Player); }
        }));
        observers.Add(bus.On<TruckLost>(m => Lost(m.Truck)));
        observers.Add(bus.On<WinchReadback>(Read));
        observers.Add(bus.On<Control>(Control));
        observers.Add(bus.On<Decision>(Decide));
        observers.Add(bus.On<Intent>(Local));
        observers.Add(bus.On<Input>(Input));
        BindBrake();
    }

    private Actor Get(int player)
    {
        if (!actors.TryGetValue(player, out var a)) actors[player] = a = new Actor { Prepared = Now - 1 };
        return a;
    }

    private void Read(WinchReadback read)
    {
        if (read.Truck.Generation == 0 || read.Attached != (read.Cable != 0) ||
            !float.IsFinite(read.LengthM) || read.LengthM < 0) return;
        bool same = cables.TryGetValue(read.Truck, out Reading prev) && prev.Value.Cable == read.Cable;
        var change = same ? read.LengthM - prev.Value.LengthM : 0;
        bool moved = MathF.Abs(change) >= .0001f;
        if (read.Attached)
            cables[read.Truck] = new(read, Now, moved ? (change > 0 ? Direction.Out : Direction.In) :
                same ? prev.Motion : Direction.Neutral, moved ? Now : prev.Changed);
        else cables.Remove(read.Truck);
        foreach (var a in actors.Values)
        {
            if (a.Source != read.Truck) continue;
            if (!read.Attached && a.Pending > Now) continue;
            if (a.Cable == 0 && read.Attached && a.Pending > Now)
            {
                a.Cable = read.Cable;
                a.Pending = 0;
            }
            else if (a.Cable != read.Cable)
            {
                a.Stop();
                a.Cable = 0;
            }
        }
    }

    private void Control(Control control)
    {
        foreach (var pair in actors)
        {
            var a = pair.Value;
            if (a.Source == control.Truck && a.Cable == control.Cable &&
                (control.Grant == 0 || control.Operator != pair.Key)) a.Stop();
        }
    }

    private static Direction Button(ActionKind kind) => kind == ActionKind.ReelIn ?
        Direction.In : kind == ActionKind.PayOut ? Direction.Out : Direction.Neutral;

    private void Input(Input input)
    {
        // Key-up must lift the operator's thumb even if the acknowledgment is still in transit.
        if (!actors.TryGetValue(bus.Current.Me, out var a)) return;
        if ((!input.Held && Button(input.Kind) != Direction.Neutral && a.Button == Button(input.Kind)) ||
            (input.Held && input.Kind == ActionKind.Stop)) a.Stop();
    }

    private void Local(Intent i)
    {
        if (i.Ref != 0 && Button(i.Kind) != Direction.Neutral) return;
        if (i.Kind is ActionKind.ReelIn or ActionKind.PayOut or ActionKind.Stop or ActionKind.Detach)
            Stroke(bus.Current.Me, i);
    }

    private void Decide(Decision result)
    {
        var r = result.Request;
        if (r.Epoch != bus.Current.Epoch || r.Sequence == 0 || seated.Contains(r.Sender)) return;
        var i = r.Intent;
        if (!result.Accepted)
        {
            if (actors.TryGetValue(r.Sender, out var a) && a.Source == i.Truck && a.Cable == i.Cable &&
                (i.Kind is ActionKind.Detach or ActionKind.Clip ||
                 Button(i.Kind) != Direction.Neutral && a.Button == Button(i.Kind)))
            {
                a.Stop();
                a.Rejected = Now + 520;
                a.Release = 0;
            }
            return;
        }
        if (i.Kind is ActionKind.TakeHook or ActionKind.Clip)
        {
            var a = Get(r.Sender);
            a.Stop();
            a.Source = i.Truck;
            a.Cable = 0;
            a.Release = a.Rejected = 0;
            if (i.Kind == ActionKind.TakeHook) return;
            a.Pending = Now + 4000; // Same confirmation window as HookModule.
            if (cables.TryGetValue(i.Truck, out var read) && Now - read.Seen < 250)
            {
                a.Cable = read.Value.Cable;
                a.Pending = 0;
            }
        }
        else if (r.Sender != bus.Current.Me) Stroke(r.Sender, i);
    }

    private void Stroke(int player, Intent i)
    {
        if (seated.Contains(player) || i.Cable == 0) return;
        if (i.Kind is ActionKind.Stop or ActionKind.Revoke)
        {
            if (actors.TryGetValue(player, out var active) && active.Source == i.Truck &&
                active.Cable == i.Cable) active.Stop();
            return;
        }
        if (i.Kind is not (ActionKind.ReelIn or ActionKind.PayOut or ActionKind.Detach)) return;
        if (!cables.TryGetValue(i.Truck, out var read) || read.Value.Cable != i.Cable || Now - read.Seen > 2500) return;
        var a = Get(player);
        a.Source = i.Truck;
        a.Cable = i.Cable;
        a.Pending = a.Rejected = 0;
        a.Button = Button(i.Kind);
        // Preserve the short tap long enough to follow through even if the native line is gone next tick.
        a.Release = i.Kind == ActionKind.Detach ? Now + (a.Pose.Raised > .9f ? 320 : 560) : 0;
    }

    /// <summary>Call once before walking the local or replicated character.</summary>
    public HandPose Prepare(Pose actor, bool eye, float pitch, bool paused, float? eyeAdvance = null)
    {
        if (disposed || seated.Contains(actor.Player)) return default;
        var a = Get(actor.Player);
        if (actor.Grip != default)
        {
            a.Stop();
            a.Release = 0;
            a.Carrying = false;
            a.Motion.Stow();
            return a.Pose = default;
        }
        float dt = a.Prepared == Now ? 0 : bus.Current.DeltaSeconds;
        a.Prepared = Now;
        if (paused)
        {
            a.Stop();
            a.Release = 0;
        }
        cables.TryGetValue(a.Source, out var r);
        bool ready = a.Cable != 0 && r.Value.Cable == a.Cable && Now - r.Seen <= 2500;
        if (!ready && a.Pending <= Now)
        {
            a.Stop();
            a.Cable = 0;
        }
        // HookModule removes the visual line on local cancel, before the host
        // confirms the matching walk pose. A delayed pose must not recreate a hook.
        a.Carrying = (a.Loose ?? actor.Carrying) && !ready;
        var motor = ready && Now - r.Changed <= 180 ? r.Motion : Direction.Neutral;
        bool releasing = a.Release > Now && !paused;
        var panel = a.Rejected > Now ? Panel.Rejected : releasing ? Panel.Release : !ready ? Panel.Off :
            r.Value.Stalled ? Panel.Stalled : r.Value.Slipping ? Panel.Slipping :
            motor == Direction.In ? Panel.In : motor == Direction.Out ? Panel.Out : Panel.Ready;
        a.Pose = a.Motion.Sample(actor with { Carrying = a.Carrying }, pitch, eye, dt,
            !paused && !a.Bracing && (ready || releasing), panel, a.Button, motor, releasing, Now, eyeAdvance, a.NearAnchor);
        return a.Pose;
    }

    public bool InUse(int player) => actors.TryGetValue(player, out var a) &&
        (a.Carrying || a.Button != Direction.Neutral || a.Release > Now ||
            a.Pose.InTravel > 0 || a.Pose.OutTravel > 0 || a.Pose.ReleaseTravel > 0);

    internal void Brace(int player, bool active)
    {
        if (active) Get(player).Bracing = true;
        else if (actors.TryGetValue(player, out var a)) a.Bracing = false;
    }

    /// <summary>Save solved contacts separately from Hand.World, which is authoritative for interaction.</summary>
    public void Display(int player, Vec grip, Quaternion rotation, Vec thumb, Vec index)
    {
        if (!actors.TryGetValue(player, out var a)) return;
        a.Grip = grip;
        a.Rotation = rotation;
        a.Thumb = thumb;
        a.Index = index;
        Draw(player, a);
    }

    internal bool CarryGrip(int player, out Vec grip, out Quaternion rotation)
    {
        if (actors.TryGetValue(player, out var a) && a.Carrying && a.Grip is Vec point)
        {
            grip = point;
            rotation = HandSpace.HookRotation(a.Rotation, a.Pose);
            return true;
        }
        grip = default;
        rotation = Quaternion.Identity;
        return false;
    }

    internal void ShowHook(int player, bool nearAnchor = false)
    {
        if (disposed || seated.Contains(player)) return;
        var a = Get(player);
        a.NearAnchor = nearAnchor;
        if (a.Loose == true) return;
        a.Loose = true;
        // Pickup can also arrive between Walk and rendering. Pin to the solved
        // hand immediately, even if the reach animation begins on the next tick.
        if (a.Carrying || !a.Grip.HasValue) return;
        a.Carrying = true;
        a.Pose = default(HandPose) with { Phase = Gesture.Hook };
        Draw(player, a);
    }

    internal void ReleaseHook(int player)
    {
        if (!actors.TryGetValue(player, out var a)) return;
        a.Loose = false;
        a.NearAnchor = false;
        a.Motion.ReleaseHook();
        if (!a.Carrying) return;
        a.Carrying = false;
        a.Pose = default;
        Hide(player);
    }

    private void Lost(Truck truck)
    {
        cables.Remove(truck);
        expired.Clear();
        foreach (var p in actors) if (p.Value.Source == truck) expired.Add(p.Key);
        foreach (var id in expired) Remove(id);
    }

    private void Sweep(Frame frame)
    {
        expired.Clear();
        foreach (var p in actors)
            if (frame.NowMs - Math.Max(p.Value.Prepared, p.Value.Pending) > 2500) expired.Add(p.Key);
        foreach (var id in expired) Remove(id);
    }

    private void Remove(int player)
    {
        if (actors.Remove(player)) Hide(player);
    }

    partial void Draw(int player, Actor a);
    partial void Hide(int player);
    partial void ReleaseMeshes();
    partial void BindBrake();
    partial void ClearBrake();

    private void Clear()
    {
        actors.Clear();
        cables.Clear();
        seated.Clear();
        ClearBrake();
        ReleaseMeshes();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var token in observers) token.Dispose();
        observers.Clear();
        Clear();
    }
}
