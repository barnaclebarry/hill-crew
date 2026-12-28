using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Host;

// Read the registered local wheel, never another player's instance. Its input
// callbacks refer to the parked car, even when our hands are on a different
// vehicle. Keep those callbacks closed throughout selection.
internal sealed class InstalledWheel
{
    private static readonly (WheelItem Action,string Field)[] catalog =
    {
        (WheelItem.Winch,"winchMenuItem"), (WheelItem.Tools,"toolsMenuItem"),
        (WheelItem.Photo,"photoModeMenuItem"), (WheelItem.Compendium,"compendiumItem"),
        (WheelItem.Music,"musicMenuItem"), (WheelItem.Camera,"cameraModeMenuItem"),
        (WheelItem.Ignition,"ignitionMenuItem"), (WheelItem.Map,"openMapMenuItem")
    };
    private readonly object menu, input, winch;
    private readonly ICrew crew;
    private readonly Truck home;
    private readonly Dictionary<WheelItem,object> items=new();
    public WheelItem[] Order { get; private set; }
    public WheelSurface Surface { get; private set; }
    internal string SurfaceIssue { get; private set; }

    private InstalledWheel(object menu, ICrew crew, Truck home, object input, object winch)
    {
        this.menu=menu;
        this.crew=crew;
        this.home=home;
        this.input=input;
        this.winch=winch;
    }

    public static object State()
    {
        var type=Live.TypeOf("Il2CppFunCore.Managers.GameStateManager");
        return Live.Call(type,"Initialised") is true ? Live.Call(Live.Get(type,"Instance"),"PeekState") : null;
    }

    private bool Bound()
    {
        var vehicle=crew.FindTruck(home);
        var owner=Live.Get(input,"Object");
        var runner=Live.Get(owner,"Runner");
        return Live.Alive(menu) && Live.Get(menu,"firstTimeRegistered") is true &&
            Live.Get(Live.Get(menu,"gameObject"),"activeInHierarchy") is true &&
            Live.Alive(winch) && Live.Alive(input) && Live.Same(Live.VehicleWinch(vehicle),winch) &&
            Live.Same(Live.Get(winch,"vehicleInput"),input) &&
            Live.Same(Live.Get(menu,"localPlayerCarWinchSystem"),winch) &&
            Live.Same(Live.Get(menu,"localPlayerVehicleInput"),input) &&
            Live.Alive(owner) && Live.Get(owner,"IsValid") is true && Live.Get(owner,"HasInputAuthority") is true &&
            GameWorld.Id(Live.Get(owner,"InputAuthority"))==crew.Current.Me &&
            Live.Get(Live.Get(owner,"Id"),"Raw") is uint id && id==home.NetworkId &&
            Live.Alive(runner) && Live.Get(runner,"IsRunning") is true && Live.Get(runner,"IsResimulation") is false;
    }

    public static InstalledWheel Find(ICrew crew,Truck home)
    {
        var type=Live.TypeOf("Il2Cpp.RadialMenu");
        if(type==null || Live.Project(State(),Live.TypeOf("Il2Cpp.StateGame"))==null) return null;
        var winch=Live.VehicleWinch(crew.FindTruck(home));
        var input=Live.Get(winch,"vehicleInput");
        if(!Live.Alive(input)) return null;
        var native=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",type)??type;
        var menus=Live.Call(Live.TypeOf("UnityEngine.Resources"),"FindObjectsOfTypeAll",native);
        InstalledWheel found=null;
        foreach(var raw in Live.Elements(menus,128))
        {
            var candidate=Live.Project(raw,type);
            var wheel=new InstalledWheel(candidate,crew,home,input,winch);
            if(!wheel.Bound()) continue;
            if(found!=null || Live.Get(candidate,"isOpen") is not false) return null;
            found=wheel;
        }
        found?.Read();
        return found;
    }

    private void Read()
    {
        var order=new WheelItem[8];
        int mask=0;
        foreach(var entry in catalog)
        {
            var item=Live.Get(menu,entry.Field);
            if(!Live.Alive(item)) continue;
            items.Add(entry.Action,item);
            if(!Live.TryPosition(Live.Get(Live.Get(item,"transform"),"localPosition"),out var p)) continue;
            int slot=PickerMenu.Octant(p.X,p.Y);
            if(slot<0) continue;
            mask |= 1<<slot;
            order[slot]=entry.Action;
        }
        if(mask==255) Order=order;
    }

    public bool Allowed(WheelItem action)
    {
        if(!items.TryGetValue(action,out var item) || !Live.Alive(item) ||
            Live.Get(Live.Get(item,"gameObject"),"activeSelf") is not true ||
            action!=WheelItem.Winch && Live.Get(menu,"tutorialRestrictsMenuToWinch") is not false) return false;
        var selector=Live.Get(item,"selector");
        // On the stock radial the parent suppresses pointer interaction for
        // every sector, including active choices. Keep the per-item flag,
        // tutorial restriction and current native list as availability gates.
        if(!Live.Alive(selector) || Live.Get(selector,"interactable") is not true) return false;
        foreach(var candidate in Live.Elements(Live.Get(menu,"radialMenuItemsTransforms"),16))
            if(Live.Same(candidate,item)) return true;
        return false;
    }

    public void Show(Func<WheelItem,bool> available)
    {
        if(Order==null) { SurfaceIssue="layout"; return; }
        if(Live.Get(menu,"isActiveAndEnabled") is not false) { SurfaceIssue="controller"; return; }
        Surface=WheelSurface.TryShow(menu,items,available,out string issue);
        SurfaceIssue=issue;
    }

    public void Hide()
    {
        Surface?.Close();
        Surface=null;
    }

    public bool Current(WheelItem action) => Bound() && Live.Get(menu,"isOpen") is false &&
        Live.Project(State(),Live.TypeOf("Il2Cpp.StateGame"))!=null && Allowed(action);

    public bool Perform(WheelItem action)
    {
        var method=action switch
        {
            WheelItem.Photo=>"PerformPhotoModeAction",
            WheelItem.Compendium=>"PerformCompendiumAction",
            WheelItem.Music=>"PerformMusicMenuAction",
            _=>null
        };
        if(method==null || !Current(action) || menu.GetType().GetMethod(method,Type.EmptyTypes)==null) return false;
        // The installed menu performs its own availability checks. Never
        // submit a second (possibly hovered vehicle) action on close.
        try
        {
            return Live.Invoke(menu,"OpenRadialMenu",out _) && Live.Get(menu,"isOpen") is true &&
                Live.Get(menu,"isActiveAndEnabled") is true && Bound() && Allowed(action) &&
                Live.Invoke(menu,method,out _);
        }
        finally
        {
            if(Live.Alive(menu) && Live.Get(menu,"isOpen") is true)
                Live.Invoke(menu,"CloseRadialMenu",out _,false);
        }
    }
}
