using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

internal readonly record struct Stock(int Equipped, int Available, float Damage)
{
    internal bool Valid => Equipped >= 0 && Available >= 0 && Available <= Equipped &&
        float.IsFinite(Damage) && Damage >= 0;
}

internal readonly record struct RepairChoice(ToolUse Use, int TargetPlayer, Stock Before,
    object Screen, object Button);

internal interface IRepairPort
{
    bool Choose(out RepairChoice choice);
    bool Read(ToolUse use, out Stock stock);
    bool Press(RepairChoice choice);
}

// Owns one local request. Only the actor can invoke their ordinary UI, exactly
// once, and only while their original enabled button is still the same one.
internal sealed class Repairs
{
    private readonly ICrew bus;
    private readonly IRepairPort port;
    private readonly record struct Request(RepairChoice Choice, long Deadline, uint Grant = 0, bool Uncertain = false);
    private Request? pending;
    private uint attempt;
    private long poll;

    internal Repairs(ICrew bus, IRepairPort port)
    {
        this.bus = bus;
        this.port = port;
    }

    internal string Prompt
    {
        get
        {
            if (pending is { } r)
                return r.Uncertain ? "Check inventory and damage. Repair outcome unknown."
                    : r.Grant != 0 ? "Checking kit and damage..." : "Waiting to repair...";
            return Eligible(out var c) ? $"Repair P{c.TargetPlayer}  /  {c.Before.Available} kits" : "";
        }
    }

    private bool Eligible(out RepairChoice choice)
    {
        choice = default;
        try
        {
            return port.Choose(out choice) && choice.Before.Valid && choice.Before.Available > 0 &&
                choice.Before.Damage > 0 && choice.TargetPlayer > 0 && choice.Use.Item != 0 &&
                choice.Use.Target.Generation != 0 && choice.Use.Inventory.Generation != 0 &&
                Live.Alive(choice.Screen) && Live.Alive(choice.Button);
        }
        catch (Exception) { return false; }
    }

    internal bool Ready => !pending.HasValue && Eligible(out _);

    internal bool Begin()
    {
        if (pending.HasValue || attempt == uint.MaxValue || !Eligible(out var choice)) return false;
        choice = choice with { Use = choice.Use with { Attempt = ++attempt } };
        pending = new Request(choice, bus.Current.NowMs + 2500);
        bus.Emit(choice.Use);
        return true;
    }

    private static float Drift(Vec a, Vec b) =>
        (a.X-b.X)*(a.X-b.X) + (a.Y-b.Y)*(a.Y-b.Y) + (a.Z-b.Z)*(a.Z-b.Z);

    private bool Current(RepairChoice old)
    {
        return Eligible(out var next) && old.Use.Item == next.Use.Item &&
            old.Use.Target == next.Use.Target && old.Use.Inventory == next.Use.Inventory &&
            old.TargetPlayer == next.TargetPlayer && old.Before == next.Before &&
            Live.Same(old.Screen, next.Screen) && Live.Same(old.Button, next.Button) &&
            Drift(old.Use.Origin, next.Use.Origin) <= .01f && Drift(old.Use.Contact, next.Use.Contact) <= .04f;
    }

    internal void Grant(ToolGrant grant)
    {
        if (pending is not { Grant: 0 } r || grant.Player != bus.Current.Me || grant.Sequence == 0 ||
            grant.Value != r.Choice.Use) return;
        r = r with { Grant = grant.Sequence };
        if (bus.Current.NowMs >= r.Deadline || !Current(r.Choice))
        {
            Complete(r, ToolStatus.Rejected, r.Choice.Before, "Repair target or inventory changed.");
            return;
        }

        // Latch before entering UI code. Even a callback which throws after
        // submission might already have sent the game's consumption request.
        pending = r = r with { Deadline = bus.Current.NowMs + 4000 };
        poll = 0;
        try
        {
            if (!port.Press(r.Choice))
            {
                Complete(r, ToolStatus.Rejected, r.Choice.Before, "Repair button unavailable.");
                return;
            }
        }
        catch (Exception) { Unknown(r); return; }
        Publish(r, ToolStatus.Pending, r.Choice.Before);
    }

    internal void Tick(Frame frame)
    {
        if (pending is not { } r) return;
        if (r.Grant == 0)
        {
            if (frame.NowMs >= r.Deadline)
                Complete(r, ToolStatus.Rejected, r.Choice.Before, "Repair timed out. No button pressed.");
            else if (!Current(r.Choice)) Cancel();
            return;
        }
        if (frame.NowMs < poll) return;
        poll = frame.NowMs + (r.Uncertain ? 400 : 100);
        Stock after = default;
        bool read;
        try { read = port.Read(r.Choice.Use, out after) && after.Valid; }
        catch (Exception) { read = false; }
        var before = r.Choice.Before;
        if (read && after.Equipped == before.Equipped && after.Available == before.Available - 1 &&
            after.Damage < before.Damage)
        {
            Complete(r, ToolStatus.Applied, after, $"Repair observed. {after.Available} kits left.");
            return;
        }
        if (!r.Uncertain && frame.NowMs >= r.Deadline) Unknown(r);
    }

    internal void Cancel()
    {
        if (pending is { Grant: 0 } r)
            Complete(r, ToolStatus.Cancelled, r.Choice.Before, "Repair cancelled.");
    }

    internal void Lost(Truck truck)
    {
        if (pending is not { } r || r.Choice.Use.Target != truck && r.Choice.Use.Inventory != truck) return;
        if (r.Grant == 0) Cancel();
        else if (!r.Uncertain) Unknown(r);
    }

    internal void Reset()
    {
        pending = null;
        poll = 0;
        attempt = 0;
    }

    private void Unknown(Request r)
    {
        // Reconcile late readbacks but never repeat, compensate or infer a
        // successful charge from one half of a partially observed operation.
        pending = r with { Uncertain = true };
        Publish(r, ToolStatus.Uncertain, new Stock(-1, -1, -1));
        bus.Report("Tools", "Repair uncertain. Check the kit and truck before using stock controls.");
    }

    private void Complete(Request r, ToolStatus status, Stock stock, string message)
    {
        pending = null;
        Publish(r, status, stock);
        bus.Report("Tools", message);
    }

    private void Publish(Request r, ToolStatus status, Stock stock) =>
        bus.Emit(new ToolOutcome(bus.Current.Me, r.Grant, r.Choice.Use, status, stock.Available, stock.Damage));
}
