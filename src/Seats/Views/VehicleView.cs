#nullable enable
using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Seats;

internal sealed partial class UnitySeatPort
{
    private sealed record Controller(object Value, object Home, object Original, object Hood, object Orbit)
    {
        public bool Local
        {
            get
            {
                if (!Live.Alive(Value) || !Live.Alive(Home)) return false;
                var player = Live.Get(Value, "localPlayer");
                return Live.Alive(player) && Live.Same(Live.Get(player, "vehicleBase"), Home) &&
                    Live.Get(Live.Get(player, "Object"), "HasInputAuthority") is not false;
            }
        }

        public bool Select(object view)
        {
            if (!Local) return false;
            if (Equals(Live.Get(Value, "SelectedView"), view)) return true;
            // Orbit is the baseline free-look camera, not a mounted anchor.
            if (!Equals(view, Orbit) && Live.Call(Value, "HasView", view) is not true) return false;
            return Live.Call(Value, "TrySelect", view) is true && Equals(Live.Get(Value, "SelectedView"), view);
        }
    }

    // Only the local controller has native input authority. A passenger keeps that
    // controller on Orbit and borrows just the target truck's read-only hood anchor.
    private sealed record Mount(Truck Truck, object Car, bool Passenger, long Entered)
    {
        internal CabinSeat? Slot;
        internal long NextProbe;
        internal bool Initialized, Hood, RecoveredPointer;
        internal object? Anchor;
        internal readonly HoodLook Look = new();
    }

    private Controller? controller;
    private Mount? mount;
    internal bool PassengerEye => !paused && mount is { Passenger:true } seat && HoodLive(seat);

    private static object NativeType(Type type) =>
        Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"), "From", type) ?? type;

    private static Controller? FindController(object home)
    {
        var type = Live.TypeOf("Il2Cpp.VehicleCameraController");
        if (type == null) return null;
        var all = Live.Call(Live.TypeOf("UnityEngine.Object"), "FindObjectsOfType", NativeType(type));
        foreach (var entry in Live.Elements(all, 16))
        {
            var owner = Live.Project(entry, type);
            if (!Live.Alive(owner) || Live.Get(owner, "isActiveAndEnabled") is false ||
                Live.Get(owner, "SelectedView") is not Enum selected) continue;
            var view = selected.GetType();
            var found = new Controller(owner!, home, selected, Enum.Parse(view, "Hood"), Enum.Parse(view, "Orbit"));
            if (found.Local) return found;
        }
        return null;
    }

    private static bool OwnsHood(Mount seat, object? anchor) =>
        Live.Alive(anchor) && Live.Get(anchor, "View")?.ToString() == "Hood" &&
        Live.Call(ReadTransform(anchor), "IsChildOf", ReadTransform(seat.Car)) is true;

    private static object? HoodAnchor(Mount seat, Controller? local)
    {
        // The native dictionary belongs to the driver's own vehicle. Never bind a
        // remote FusionPlayer or call a second camera controller to get its anchor.
        if (!seat.Passenger && local != null)
        {
            var list = Live.Get(local.Value, "anchors");
            if (Live.Call(list, "ContainsKey", local.Hood) is true)
            {
                var anchor = Live.Call(list, "get_Item", local.Hood);
                // TrySelect would use this very entry. Wait for the controller
                // to rebind instead of selecting a stale mount on another car.
                return OwnsHood(seat, anchor) ? anchor : null;
            }
        }
        var type = Live.TypeOf("Il2Cpp.VehicleCameraAnchor");
        if (type == null) return null;
        var children = Live.Call(seat.Car, "GetComponentsInChildren", NativeType(type), true);
        foreach (var child in Live.Elements(children, 32))
        {
            var anchor = Live.Project(child, type);
            if (OwnsHood(seat, anchor)) return anchor;
        }
        return null;
    }

    internal void EnterDriver(Truck home)
    {
        var car = bus.FindTruck(home);
        if (Live.Alive(car)) mount = new Mount(home, car!, false, bus.Current.NowMs);
    }

    private void EnterPassenger(Truck occupied, object transform)
    {
        if (!SameObject(transform, ReadTransform(passengerTruck)))
            throw new InvalidOperationException("Passenger target changed");
        mount = new Mount(occupied, passengerTruck!, true, bus.Current.NowMs);
    }

    internal void PassengerSlot(CabinSeat? slot)
    {
        if(mount is { Passenger:true } seat && slot?.Truck==seat.Truck) seat.Slot=slot;
    }

    private void SelectExterior()
    {
        if (controller != null && !controller.Select(controller.Orbit))
            bus.Report("Seats", "Local exterior camera unavailable");
    }

    private bool BindHood(Mount seat)
    {
        seat.Anchor = HoodAnchor(seat, controller);
        if (!Live.Alive(seat.Anchor)) return false;
        seat.Look.Configure(seat.Car, seat.Anchor!, controller?.Value, seat.Passenger);
        if(seat.Slot is {Seat:2 or 3} slot) seat.Look.RearWindow(slot);
        return true;
    }

    private void Initialize(Mount seat)
    {
        if (bus.Current.NowMs < seat.NextProbe) return;
        seat.NextProbe = bus.Current.NowMs + 250;
        controller ??= FindController(seat.Passenger ? vehicle! : seat.Car);
        bool starting = bus.Current.NowMs - seat.Entered < 3000;
        if (controller == null && starting) return;
        bool anchored = BindHood(seat);
        if (!anchored && starting) return;
        seat.Initialized = true;
        if (seat.Passenger)
        {
            SelectExterior();
            seat.Hood = anchored;
        }
        else seat.Hood = anchored && controller?.Select(controller.Hood) == true;
        if (!seat.Hood)
        {
            SelectExterior();
            bus.Report("Seats", "No verified hood view on " + Live.Get(seat.Car, "name") + ". Using exterior.");
        }
    }

    private bool HoodLive(Mount seat) => seat.Hood && SameObject(seat.Car, bus.FindTruck(seat.Truck)) &&
        OwnsHood(seat, seat.Anchor) &&
        (controller == null ? seat.Passenger : controller.Local &&
            Equals(Live.Get(controller.Value, "LiveView"), seat.Passenger ? controller.Orbit : controller.Hood));

    private void ReadMount(ViewInput input, bool capture)
    {
        var seat = mount;
        if (seat == null) return;
        if (!SameObject(seat.Car, bus.FindTruck(seat.Truck)) || (controller != null && !controller.Local))
        {
            EndViews();
            return;
        }
        if (!seat.Initialized && !paused) Initialize(seat);
        if (!seat.Initialized) return;
        if (!seat.Passenger && controller != null)
        {
            // Honor native camera changes. LiveView can temporarily differ when the
            // radial requests Orbit, so never use it as a reason to reselect Hood.
            bool selected = Equals(Live.Get(controller.Value, "SelectedView"), controller.Hood);
            if (seat.Hood != selected) seat.Look.Reset();
            seat.Hood = selected;
        }
        if (!paused && input.Focused && input.Toggle)
        {
            // Mounts can change during exterior view. Rebind only on an explicit
            // return to Hood and always allow leaving a removed mount.
            controller ??= FindController(seat.Passenger ? vehicle! : seat.Car);
            if ((seat.Hood || BindHood(seat)) && (seat.Passenger || (controller != null &&
                controller.Select(seat.Hood ? controller.Orbit : controller.Hood))))
            {
                seat.Hood = !seat.Hood;
                seat.Look.Reset();
            }
        }
        bool live = !paused && HoodLive(seat);
        bool active = input.Focused && live;
        Grab(capture && active);
        if (!capture || !active) seat.RecoveredPointer = false;
        // Windows and Unity can complete a focus transfer one frame after
        // we took the hood. Hide a reappearing confined pointer just once.
        // A native menu (None) and a real blur always keep control.
        else if (!seat.RecoveredPointer && cursor!=null &&
            Live.Get(cursorType,"visible") is true && Live.Get(cursorType,"lockState")?.ToString()=="Confined")
        {
            seat.RecoveredPointer=true;
            Live.Set(cursorType,"visible",false);
        }
        seat.Look.Read(active, active ? ReadPointer() : default);
        if (!live) RestoreLens();
    }

    private void RenderMount(object camera, float seconds)
    {
        var seat = mount!;
        if (!HoodLive(seat)) return;
        if (!seat.Passenger && !seat.Look.Moved) return; // Stock stabilization and controller look.
        SaveLens(camera);
        if (seat.Passenger && fov > 0)
            Live.Set(camera, "fieldOfView", Live.Get(controller?.Value, "fieldOfView") as float? ?? 65);
        if (near > 0) Live.Set(camera, "nearClipPlane", MathF.Min(.08f, near));
        seat.Look.Render(camera, seat.Car, seat.Anchor!, seconds);
    }

    internal void EndViews()
    {
        var previous = controller;
        controller = null;
        try { ReleaseView(); }
        catch (Exception e) { bus.Report("Seats", "Could not release camera. " + e.GetBaseException().Message); }
        try
        {
            if (previous?.Local == true && !previous.Select(previous.Original))
                bus.Report("Seats", "Original camera selection unavailable");
        }
        catch (Exception e) { bus.Report("Seats", "Could not restore view. " + e.GetBaseException().Message); }
    }
}
