using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Winch;

/// <summary>Projection of only the three winch actions in a native input sample.</summary>
public readonly record struct WinchButtons(bool AttachAndPullWinch, bool ExtendWinch, bool ReleaseWinch)
{
    public static WinchButtons From(Direction direction) =>
        new(direction == Direction.In, direction == Direction.Out, false);
}

/// <summary>
/// Driver-side filter. Each instance belongs to exactly one truck generation and one scene.
/// It never writes forces, cable length, driving axes or any unrelated button.
/// </summary>
public sealed class WinchMotor
{
    public const int TimeoutMs = 400;
    public const int RefreshMs = 125;
    public Truck Truck { get; }
    public uint Cable { get; private set; }
    public Control Assignment { get; private set; }
    public Direction Motion { get; private set; }
    public long DeadlineMs { get; private set; }

    // Grant IDs are unique within a session, but the wire contract does not require ordering.
    private readonly HashSet<uint> retired = new();
    private bool waitForDriverRelease;
    internal bool NeedsFilter => Assignment.Grant != 0 || waitForDriverRelease;
    private long lastDeadline;

    public WinchMotor(Truck truck) => Truck = truck;

    public void Observe(uint attachedCable)
    {
        if (Cable == attachedCable) return;
        Revoke();
        Cable = attachedCable;
    }

    public bool Assign(Control next)
    {
        if (next.Truck != Truck || Truck.Generation == 0) return false;
        if (next.Grant == 0)
        {
            if (next.Cable != 0 && next.Cable != Cable) return false;
            Revoke();
            return true;
        }

        if (next.Cable == 0 || next.Cable != Cable || retired.Contains(next.Grant)) return false;
        if (Assignment.Grant == next.Grant) return Assignment == next;
        Revoke();
        Assignment = next;
        return true;
    }

    public void Revoke()
    {
        if (Assignment.Grant != 0) retired.Add(Assignment.Grant);
        Assignment = default;
        Motion = Direction.Neutral;
        DeadlineMs = lastDeadline = 0;
    }

    public bool Expire(long nowMs)
    {
        if (Motion == Direction.Neutral || nowMs < DeadlineMs) return false;
        Revoke();
        return true;
    }

    // Called only for host-approved messages, with a deadline in the driver's local clock.
    public bool Apply(DriveWinch next, long nowMs)
    {
        Expire(nowMs); // A late renewal cannot revive an already expired grant.
        if (next.Truck != Truck || next.Grant == 0 || next.Grant != Assignment.Grant ||
            next.Cable != Cable || Cable == 0) return false;
        if (next.Direction == Direction.Neutral)
        {
            Motion = Direction.Neutral;
            DeadlineMs = 0;
            return true;
        }

        if (next.Direction is not (Direction.In or Direction.Out) || nowMs < 0 ||
            next.ExpiresLocalMs <= nowMs || next.ExpiresLocalMs <= lastDeadline) return false;

        Motion = next.Direction;
        lastDeadline = next.ExpiresLocalMs;
        DeadlineMs = nowMs + Math.Min(next.ExpiresLocalMs - nowMs, TimeoutMs);
        return true;
    }

    // Consume the driver's *original* buttons, never the output of a previous invocation.
    // A stock winch action or explicit override cuts delegation. Suppress the combined
    // attach/pull action through release, even if the cable vanishes on this tick.
    public WinchButtons MergeInput(WinchButtons original, uint liveCable, long nowMs, bool driverOverride = false)
    {
        bool wasDelegated = Assignment.Grant != 0;
        Observe(liveCable);
        Expire(nowMs);
        bool push = original.AttachAndPullWinch || original.ExtendWinch;
        if (driverOverride || (wasDelegated && (push || original.ReleaseWinch)))
        {
            Revoke();
            waitForDriverRelease = push;
        }
        if (waitForDriverRelease)
        {
            if (push) return new(false, false, original.ReleaseWinch);
            waitForDriverRelease = false;
        }
        if (Assignment.Grant == 0) return original;
        return WinchButtons.From(Motion);
    }
}

/// <summary>Operator-side input edges. Opposed controls must both be released before reuse.</summary>
public sealed class WinchLever
{
    private bool pull, extend, inhibited;
    public Direction Motion { get; private set; }

    public void Cancel()
    {
        inhibited = pull || extend;
        Motion = Direction.Neutral;
    }

    public bool Change(Input input, bool permitted)
    {
        var before = Motion;
        switch (input.Kind)
        {
            case ActionKind.ReelIn: pull = input.Held; break;
            case ActionKind.PayOut: extend = input.Held; break;
            default: return false;
        }
        if (!pull && !extend) inhibited = false;
        else if (!permitted || (pull && extend)) inhibited = true;
        Motion = inhibited ? Direction.Neutral : pull ? Direction.In : extend ? Direction.Out : Direction.Neutral;
        return before != Motion;
    }
}
