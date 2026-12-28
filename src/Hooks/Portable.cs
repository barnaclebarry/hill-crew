#nullable enable
using System;
using HillCrew.V1;

namespace HillCrew.Hooks;

public enum PortableScreen { Other, Gameplay, Tools, Anchor, OtherPlacement, Repair, Jack, Plank, Camp, Bell, Compass }

// A cursor hit is not a validity result. The game draws its own placement preview.
public readonly record struct PortableView(PortableScreen Screen, uint? ItemId = null, Vec? Cursor = null)
{
    public int? Available { get; init; } = null;
    public bool Placeable => Screen is PortableScreen.Anchor or PortableScreen.Jack or PortableScreen.Plank or PortableScreen.Camp;
    public string Label => Screen switch
    {
        PortableScreen.Anchor => "anchor",
        PortableScreen.Jack => "jack",
        PortableScreen.Plank => "plank",
        PortableScreen.Camp => "camp",
        PortableScreen.Repair => "repair kit",
        PortableScreen.Bell => "weather bell",
        PortableScreen.Compass => "compass",
        _ => "tool"
    };
}
public readonly record struct PortableStock(int Owner, int Equipped, int Available, uint AnchorId, Vec AnchorWorld);

// A local shortcut to the ordinary tools screen. The game handles item selection,
// placement input, cancellation, terrain checks, inventory and world replication.
public interface IPortablePort
{
    bool OpenTools(Truck home);
    PortableView Observe(Truck home);
    bool ReadStock(Truck home, uint itemId, out PortableStock stock);
}

public sealed partial class HookModule
{
    private PortablePlacement? portable;
    public bool PortableUiActive => portable?.Active == true;
    public PortableView? PortablePreview => portable?.Preview;
    public void SetUseKey(string? unityKeyField, Func<bool>? focused = null) => portable?.UseKey(unityKeyField, focused);
    public bool ConfirmPlacement() => portable?.Confirm() == true;

    private void BindPortable(ICrew crew)
    {
        if ((crew as IServiceProvider)?.GetService(typeof(IPortablePort)) is not IPortablePort tools) return;
        portable = new PortablePlacement(crew, tools);
        subscriptions.Add(crew.On<Input>(portable.Input));
        subscriptions.Add(crew.On<Frame>(portable.Tick));
        subscriptions.Add(crew.On<CrewState>(portable.Actor));
        subscriptions.Add(crew.On<MemberLeft>(left =>
        {
            if (left.Player == crew.Current.Me) portable.Reset();
        }));
        subscriptions.Add(crew.On<TruckLost>(lost => portable.Lost(lost.Truck)));
        subscriptions.Add(crew.On<Reset>(_ => portable.Reset()));
    }
}
