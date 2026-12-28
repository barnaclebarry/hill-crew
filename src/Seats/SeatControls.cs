#nullable enable
using System;
using HillCrew.V1;

namespace HillCrew.Seats;

/// <summary>Original mode matters. Popping the map alone may change the auto handbrake.</summary>
public enum ParkingBrake { Disengaged, AutoHandbrake, ExternallyEngaged, Engaged }

/// <summary>
/// One local camera and input stack. All calls run on the game thread.
/// Capture must not mutate the vehicle. Push either returns the map's token or makes no change.
/// Brake writes must resolve the exact original generation of the local player's home truck.
/// </summary>
public interface ISeatPort
{
    object CaptureCamera();
    ParkingBrake ReadBrake(Truck home);
    Guid PushOrbitMap();
    void Park(Truck home);
    void FollowTruck(Truck occupied);
    void FollowWalker(CameraTarget target);
    void RestoreCamera(object saved);
    void PopMap(Guid token);
    void RestoreBrake(Truck home, ParkingBrake original);
}

/// <summary>
/// Lease a single map and the original camera and brake across the entire trip away from home.
/// A driver can reserve the input map before the seat request. A denied
/// reservation restores the exact map and brake without moving the camera.
/// </summary>
public sealed class SeatControls : IDisposable
{
    private readonly ISeatPort port;
    private readonly Action<string> report;
    private object? savedCamera;
    private ParkingBrake savedBrake;
    private Truck home;
    private Guid token;
    private bool disposed;

    public SeatControls(ISeatPort port, Action<string> report)
    {
        this.port = port ?? throw new ArgumentNullException(nameof(port));
        this.report = report ?? throw new ArgumentNullException(nameof(report));
    }

    public Mode Mode { get; private set; } = Mode.Driving;
    public Truck Following { get; private set; }
    public bool HasLease => savedCamera != null;

    internal bool Prepare(Truck truck)
    {
        if (disposed || HasLease || truck.Generation == 0) return false;
        try
        {
            home = truck;
            savedBrake = port.ReadBrake(home);
            savedCamera = port.CaptureCamera() ?? throw new InvalidOperationException("No camera target");
            token = port.PushOrbitMap();
            if (token == Guid.Empty) throw new InvalidOperationException("Missing input map token");
            port.Park(home);
            return true;
        }
        catch (Exception e)
        {
            report("Could not secure home truck. " + e.GetBaseException().Message);
            Restore();
            return false;
        }
    }

    // Only the native adapter can defer engagement to a simulation tick.
    // Synchronous seat ports either complete Park or throw.
    internal bool Confirmed() => HasLease &&
        (port is not UnitySeatPort native || native.Confirmed(home));

    private int assigned;
    public bool Apply(CrewState state) => Apply(state,null,false);
    internal bool Apply(CrewState state,CabinSeat? measured,bool confirmedDeparture)
    {
        if (disposed) return false;
        if (state.Mode == Mode.Driving)
        {
            if (!Restore()) return false;
            (port as UnitySeatPort)?.EnterDriver(state.Home);
            return true;
        }
        if (state.Mode != Mode.Riding && state.Mode != Mode.Walking) return false;
        if (state.Home.Generation == 0 || (state.Mode == Mode.Riding &&
            (state.Current.Generation == 0 || state.Current == state.Home || state.Seat is <1 or >3 ||
            state.Seat!=1 && (measured?.Seat!=state.Seat || measured?.Truck!=state.Current)))) return false;

        // The home object might have been replaced during a teleport or garage visit.
        if (HasLease && home != state.Home && !Restore()) return false;
        if (state.Mode == Mode && (Mode == Mode.Walking || Following == state.Current && assigned==state.Seat)) return true;
        try
        {
            bool continuing = confirmedDeparture && HasLease;
            if (!HasLease && !Prepare(state.Home)) return false;
            if (Mode == Mode.Driving && !Confirmed())
            {
                if (!continuing || port is not UnitySeatPort native)
                    throw new InvalidOperationException("Home parking brake not confirmed");
                // The host already accepted this checked departure. A brake
                // mode change in transit must keep the original lease and
                // driving lock while CheckTrip continues any pending retry.
                if (!native.MaintainBrake(home))
                    report("Home brake changed after confirmation. Keeping driving input locked.");
            }

            if (state.Mode == Mode.Riding)
            {
                port.FollowTruck(state.Current);
                (port as UnitySeatPort)?.PassengerSlot(measured);
                assigned=state.Seat;
                Following = state.Current;
            }
            else
            {
                // Hold the exit position until the walking controller emits its own target.
                var p = state.Position;
                port.FollowWalker(new CameraTarget(new Vec(p.X, p.Y + 1.5f, p.Z), 0));
                Following = default;
            }
            Mode = state.Mode;
            return true;
        }
        catch (Exception e)
        {
            report("Seat transition failed. " + e.Message);
            Restore();
            return false;
        }
    }

    public bool MoveCamera(CameraTarget target)
    {
        if (Mode != Mode.Walking || disposed) return true;
        try
        {
            port.FollowWalker(target);
            return true;
        }
        catch (Exception e)
        {
            report("Walker camera unavailable. " + e.Message);
            Restore();
            return false;
        }
    }

    public bool Restore()
    {
        // An uncommitted reservation never changed the driving view.
        if (Mode != Mode.Driving || savedCamera == null) (port as UnitySeatPort)?.EndViews();
        if (savedCamera == null) return true;
        // Release local state first. A map callback can synchronously trigger another reset.
        var camera = savedCamera;
        var map = token;
        var original = savedBrake;
        var vehicle = home;
        savedCamera = null;
        token = Guid.Empty;
        Following = default;
        Mode = Mode.Driving;
        bool restored = true;

        void Attempt(string part, Action restore)
        {
            try { restore(); }
            catch (Exception e)
            {
                restored = false;
                report("Could not restore " + part + ". " + e.Message);
            }
        }

        Attempt("camera", () => port.RestoreCamera(camera));
        if (map != Guid.Empty)
        {
            Attempt("input map", () => port.PopMap(map));
            Attempt("parking brake", () => port.RestoreBrake(vehicle, original));
        }
        return restored;
    }

    public void Dispose()
    {
        disposed = true;
        Restore();
        (port as UnitySeatPort)?.UnsubscribeView();
    }
}
