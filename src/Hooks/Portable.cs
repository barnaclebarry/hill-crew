#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Hooks;

public readonly record struct PortableStock(int Owner, int Count, uint AnchorId, Vec AnchorWorld);

// Optional. Aim/Validate must check the stock terrain, equipment, obstruction and
// placement rules on this peer. ReadStock is the driver's actual inventory and active
// network object. Place calls the normal placement transaction once, including its
// stock consumption. False means the transaction definitely never started.
public interface IPortablePort
{
    bool Aim(Hand hand, HookSocket socket, out Vec ground);
    bool Validate(Hand hand, HookSocket socket, Vec ground);
    bool ReadStock(Truck truck, out PortableStock stock);
    bool Place(Hand hand, HookSocket socket, Vec ground);
}

public sealed partial class HookModule
{
    private sealed record Permission(Request Request, uint Prompt, long Deadline, PortableStock Before,
        bool Approved = false);
    private sealed record Spend(PortableStock Before, Vec Ground, long Deadline, bool Warned = false);
    private readonly Dictionary<Truck, Spend> spending = new();
    private readonly List<Truck> checks = new();
    private IPortablePort? portable;
    private Permission? consent;
    private bool placementUnavailable;

    private void BindPortable(ICrew crew)
    {
        portable = (crew as IServiceProvider)?.GetService(typeof(IPortablePort)) as IPortablePort;
        if (portable == null) return;
        subscriptions.Add(crew.On<Pending>(Prompt));
        subscriptions.Add(crew.On<Intent>(Approve));
    }

    private static bool WithinReach(Hand hand, HookSocket socket, Vec point) =>
        HookPoints.Valid(point) && HookPoints.Distance(hand.World, point) <= HookPoints.HandReach &&
        HookPoints.Distance(socket.World, point) <= socket.MaxRange;

    private bool GroundAim(Hand hand, HookSocket socket, out Vec ground)
    {
        ground = default;
        if (portable == null || placementUnavailable || spending.ContainsKey(socket.Truck)) return false;
        try
        {
            return portable.Aim(hand, socket, out ground) && WithinReach(hand, socket, ground) &&
                portable.Validate(hand, socket, ground);
        }
        catch (Exception error) { return DisablePlacement(error); }
    }

    private bool DisablePlacement(Exception error)
    {
        // An incompatible optional terrain/inventory projection cannot break tree clipping.
        if (!placementUnavailable)
            bus.Report("Hooks", $"Ground placement unavailable until reset ({error.GetType().Name}).");
        placementUnavailable = true;
        consent = null;
        return false;
    }

    private bool Stock(Truck truck, out PortableStock stock)
    {
        stock = default;
        if (portable == null || placementUnavailable) return false;
        try { return portable.ReadStock(truck, out stock); }
        catch (Exception error) { return DisablePlacement(error); }
    }

    private bool DriverCanPlace(Request r, out Hand hand, out HookSocket socket, out PortableStock before)
    {
        hand = default;
        socket = default;
        before = default;
        var i = r.Intent;
        if (portable == null || placementUnavailable || r.Epoch != bus.Current.Epoch ||
            i.Kind != ActionKind.Plant || i.Target.Kind != TargetKind.Ground || i.Target.ObjectId != 0 ||
            !Live(i.Truck) || trucks[i.Truck.NetworkId].Driver != bus.Current.Me ||
            spending.ContainsKey(i.Truck) || !carriers.TryGetValue(r.Sender, out var carry) ||
            carry.Truck != i.Truck || carry.Socket != i.Target.Socket || !HandNow(r.Sender, out hand) ||
            HookPoints.Carry(hand, i.Truck, i.Target.Socket, port!.Sockets(r.Sender), out socket) != HookProblem.None ||
            !WithinReach(hand, socket, i.Target.World)) return false;
        try
        {
            return portable.Validate(hand, socket, i.Target.World) && Stock(i.Truck, out before) &&
                before.Owner == bus.Current.Me && before.Count > 0;
        }
        catch (Exception error) { return DisablePlacement(error); }
    }

    private void Prompt(Pending pending)
    {
        // B allows one outstanding driver prompt. Remember the actual inventory the
        // driver was asked to spend, so a later approval cannot buy a replacement.
        if (pending.Request.Intent.Kind != ActionKind.Plant) return;
        consent = null;
        if (pending.Id != 0 && DriverCanPlace(pending.Request, out _, out _, out var before))
            consent = new Permission(pending.Request, pending.Id, bus.Current.NowMs + RequestTimeoutMs, before);
    }

    private void Approve(Intent intent)
    {
        if (consent is not { } p || intent.Truck != p.Request.Intent.Truck || intent.Ref != p.Prompt) return;
        if (intent.Kind == ActionKind.Deny) consent = null;
        if (intent.Kind == ActionKind.Approve) consent = p with { Approved = true };
    }

    private void PlaceApproved(Request r)
    {
        if (portable == null) return;
        var permission = consent;
        if (permission?.Request == r) consent = null;
        if (!DriverCanPlace(r, out var hand, out var socket, out var before)) return;
        // The owner may be walking with their own hook. In that case the matching local
        // Plant intent was their consent. Another carrier always needs a specific approval.
        if (r.Sender != bus.Current.Me && (permission == null || !permission.Approved ||
            permission.Deadline <= bus.Current.NowMs || permission.Request != r || permission.Before != before)) return;

        Vec ground = r.Intent.Target.World;
        // Reserve first. A thrown or delayed native call has an unknown inventory outcome.
        spending.Add(socket.Truck, new Spend(before, ground, bus.Current.NowMs + AttachmentTimeoutMs));
        try
        {
            if (!portable.Place(hand, socket, ground))
            {
                spending.Remove(socket.Truck);
                bus.Report("Hooks", "Stock placement refused. The hook is still available.");
            }
        }
        catch (Exception error)
        {
            bus.Report("Hooks", $"Placement outcome unknown ({error.GetType().Name}). Waiting for inventory.");
        }
    }

    private void CheckInventory(long now)
    {
        if (consent?.Deadline <= now) consent = null;
        if (portable == null || spending.Count == 0) return;
        checks.Clear();
        checks.AddRange(spending.Keys);
        foreach (var truck in checks)
        {
            var spend = spending[truck];
            if (Stock(truck, out var after) && after.Owner == spend.Before.Owner &&
                after.Count == spend.Before.Count - 1 && after.AnchorId != 0 &&
                after.AnchorId != spend.Before.AnchorId &&
                HookPoints.Distance(after.AnchorWorld, spend.Ground) <= HookPoints.MatchTolerance)
            {
                spending.Remove(truck);
                bus.Report("Hooks", $"Stock anchor {after.AnchorId} confirmed. One item spent.");
            }
            else if (!spend.Warned && spend.Deadline <= now)
            {
                spending[truck] = spend with { Warned = true };
                bus.Report("Hooks", "Placement unconfirmed. Further spending locked until stock reconciles or reset.");
            }
        }
    }
}
