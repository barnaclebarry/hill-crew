using System;
using HillCrew.Host;
using HillCrew.Hooks;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

internal sealed class NativeRepair : IRepairPort
{
    private readonly ICrew bus;
    private readonly NativePortablePort tools;
    private readonly Func<(Truck Home, Panel? Panel)> select;
    private readonly Type damageType=Live.TypeOf("Il2Cpp.CarDamageSystem");

    internal NativeRepair(ICrew bus, NativePortablePort tools, Func<(Truck,Panel?)> select)
    {
        this.bus=bus;
        this.tools=tools;
        this.select=select;
    }

    public bool Read(ToolUse use, out Stock stock) => Read(use,out stock,out _);

    private bool Read(ToolUse use, out Stock stock, out object system)
    {
        stock=default;
        system=null;
        var player=tools.LocalPlayer(use.Inventory);
        var target=bus.FindTruck(use.Target);
        var owner=Live.Get(Live.Get(target,"CachedFusionPlayer"),"Object");
        if (!Live.Alive(target) || !Live.Alive(owner) || Live.Get(owner,"IsValid") is not true ||
            Live.Get(Live.Get(owner,"Id"),"Raw") is not uint id || id!=use.Target.NetworkId ||
            !Live.Same(Live.Get(owner,"Runner"),Live.Get(Live.Get(player,"Object"),"Runner")) ||
            !NativePortablePort.ReadInventory(player,use.Item,out var equipped,out var available)) return false;
        system=Live.Component(target,damageType) ?? Live.Component(owner,damageType);
        if (!Live.Alive(system) || !Live.Same(Live.Get(system,"Object"),owner) ||
            Live.Get(system,"DamageAmount") is not float amount) return false;
        stock=new Stock(equipped,available,amount);
        return stock.Valid;
    }

    public bool Choose(out RepairChoice choice)
    {
        choice=default;
        var (home,panel)=select();
        if (!panel.HasValue || tools==null || tools.Observe(home,out var screen) is not
            { Screen: PortableScreen.Repair, ItemId: uint item } || item==0 || !Live.Alive(screen)) return false;
        var hit=panel.Value;
        var use=new ToolUse(home,hit.Vehicle.Truck,item,hit.Eye,hit.Contact);
        if (!Read(use,out var stock,out var system) ||
            GameWorld.Id(Live.Get(Live.Get(system,"Object"),"InputAuthority"))!=hit.Vehicle.Driver ||
            Live.Get(screen,"maxRepairRange") is not float range || !float.IsFinite(range) ||
            !(hit.Reach<=range)) return false;
        var target=bus.FindTruck(use.Target);
        var button=EnabledButton(screen,Live.Get(target,"transform"),Live.Get(Live.Get(system,"Object"),"transform"));
        if (!Live.Alive(button)) return false;
        choice=new RepairChoice(use,hit.Vehicle.Driver,stock,screen,button);
        return true;
    }

    // The stock repair state binds the player, damage system, range and charge
    // to its own tracked controls. Do not infer a player from the list order.
    internal static object EnabledButton(object screen, object vehicle, object owner)
    {
        static bool On(object child,object root) => Live.Alive(root) && Live.Alive(child) &&
            (Live.Same(child,root) || Live.Call(child,"IsChildOf",root) is true);
        object found=null;
        var buttons=Live.Get(Live.Get(screen,"contextUICarRepair"),"CarRepairButtons");
        foreach (var row in Live.Elements(buttons,64))
        {
            var tracker=Live.Get(row,"WorldTrackingRectTransform");
            var root=Live.Get(tracker,"trackedObjectRoot");
            var tracked=Live.Get(tracker,"transformToTrack");
            if (!Live.Alive(tracker) || !On(tracked,vehicle) && !On(tracked,owner) ||
                Live.Alive(root) && !On(root,vehicle) && !On(root,owner)) continue;
            var button=Live.Get(row,"Button");
            if (!Live.Alive(button) || Live.Get(button,"isActiveAndEnabled") is not true ||
                Live.Call(button,"IsInteractable") is not true) continue;
            if (found!=null) return null;
            found=button;
        }
        return found;
    }

    public bool Press(RepairChoice choice) =>
        PlacementUse.NativeInputIdle() && Live.Invoke(choice.Button,"Press",out _);
}
