#nullable enable
using System;
using HillCrew.V1;

namespace HillCrew.Hooks;

// Only the walker who pressed the key opens a menu. There is no placement
// transaction to relay or retry. A subsequent stock click belongs to the game.
internal sealed class PortablePlacement
{
    private const int ObservationMs = 4000;
    private readonly ICrew crew;
    private readonly IPortablePort port;
    private readonly PlacementUse use;
    private Truck home;
    private bool held, disabled;
    private long openingUntil, nextQuantity;
    private Observation? observation;
    private sealed record Observation(PortableView View, PortableStock Before, long Until = 0, long Next = 0);

    internal PortablePlacement(ICrew crew, IPortablePort port)
    {
        this.crew = crew;
        this.port = port;
        use = new PlacementUse(crew);
    }

    public PortableView? Preview { get; private set; }
    public bool Active => openingUntil != 0 || Preview.HasValue;

    internal void UseKey(string? field, Func<bool>? focused) => use.Bind(field, focused);

    // Re-read the exact visible native state and the operator's charge. A true
    // return only means the game's placement validator received the input.
    internal bool Confirm()
    {
        if (port is not NativePortablePort native || Preview is not
            { Placeable: true, ItemId: uint item, Cursor: Vec } preview ||
            observation is not { } prior || prior.View.Screen != preview.Screen || prior.View.ItemId != item ||
            !Read(preview, out var stock) ||
            stock.Available <= 0 || stock.Equipped <= 0 || stock != prior.Before) return false;
        try
        {
            return native.Observe(home, out var screen) == (preview with { Available = null }) && use.Submit(screen);
        }
        catch (Exception error) { use.Unavailable(error); return false; }
    }

    public void Actor(CrewState actor)
    {
        if (actor.Player != crew.Current.Me) return;
        var next = actor.Mode == Mode.Walking ? actor.Home : default;
        if (home == next) return;
        Clear();
        home = next;
    }

    public void Lost(Truck truck)
    {
        if (home == truck) Clear();
    }

    private void Clear()
    {
        use.Stop();
        Preview = null;
        observation = null;
        openingUntil = 0;
        home = default;
    }

    public void Reset()
    {
        Clear();
        held = disabled = false;
    }

    public void Input(Input input)
    {
        if (input.Kind != ActionKind.Plant || held == input.Held) return;
        held = input.Held;
        if (!held || disabled || Active || home.Generation == 0 || crew.FindTruck(home) == null) return;

        try
        {
            observation = null;
            openingUntil = crew.Current.NowMs + ObservationMs;
            if (port.OpenTools(home)) return;
            openingUntil = 0;
            crew.Report("Hooks", "Tools unavailable. Check the game's radial menu.");
        }
        catch (Exception error) { Disable(error); }
    }

    private void Disable(Exception error)
    {
        Clear();
        disabled = true;
        crew.Report("Hooks", $"Walking Tools shortcut unavailable ({error.GetType().Name}). Use the radial menu.");
    }

    public void Tick(Frame frame)
    {
        if (!Active && observation == null) return;
        if (crew.FindTruck(home) == null) { Clear(); return; }
        try
        {
            if (Active)
            {
                object? screen = null;
                var view = port is NativePortablePort native ? native.Observe(home, out screen) : port.Observe(home);
                use.Observe(view.Placeable && view.ItemId is > 0 ? screen : null);
                if (view.Screen is not (PortableScreen.Gameplay or PortableScreen.Other))
                {
                    openingUntil = 0;
                    var previous = Preview;
                    Preview = view;
                    if (!view.Placeable && view.ItemId is > 0 && port is NativePortablePort)
                    {
                        if (previous?.Screen != view.Screen || previous.Value.ItemId != view.ItemId || frame.NowMs >= nextQuantity)
                        {
                            if (Read(view, out var stock)) Preview = view with { Available = stock.Available };
                            nextQuantity = frame.NowMs + 200;
                        }
                        else Preview = previous;
                    }
                    if (view.Placeable && view.ItemId is > 0)
                    {
                        if (observation?.View.ItemId != view.ItemId || observation.View.Screen != view.Screen)
                            observation = Read(view, out var before) ? new Observation(view, before) : null;
                        Preview = view with { Available = observation?.Before.Available };
                        return;
                    }
                }
                else
                {
                    if (openingUntil > frame.NowMs) return;
                    if (openingUntil != 0) crew.Report("Hooks", "The game did not open Tools. Use the radial menu.");
                    openingUntil = 0;
                    Preview = null;
                }
            }

            if (observation is { } prior) FollowStock(prior, frame.NowMs);
        }
        catch (Exception error) { Disable(error); }
    }

    private bool Read(PortableView view, out PortableStock stock)
    {
        stock = default;
        if (view.ItemId is not uint item) return false;
        try
        {
            bool read = view.Screen == PortableScreen.Anchor ? port.ReadStock(home, item, out stock) :
                port is NativePortablePort native && native.ReadItem(home, item, out stock);
            return read && stock.Owner == crew.Current.Me;
        }
        catch (Exception)
        {
            // An optional readback must never interfere with the native placement screen.
            return false;
        }
    }

    private void FollowStock(Observation prior, long now)
    {
        if (prior.Next > now) return;
        if (prior.Until == 0) prior = prior with { Until = now + ObservationMs };
        observation = now < prior.Until ? prior with { Next = now + 100 } : null;
        if (!Read(prior.View, out var after) || after == prior.Before) return;
        // Report observations only. Replication can deliver the inventory and the
        // anchor in either order, and closing the screen can also mean cancellation.
        string quantity = $"{after.Available} of {after.Equipped}";
        crew.Report("Hooks", prior.View.Screen == PortableScreen.Anchor
            ? $"Portable winches available {quantity}. " +
                (after.AnchorId == 0 ? "No registered anchor." : $"Registered anchor {after.AnchorId}.")
            : $"Available {prior.View.Label} items {quantity}.");
        if (observation != null) observation = observation with { Before = after };
    }
}
