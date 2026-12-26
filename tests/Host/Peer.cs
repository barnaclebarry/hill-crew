using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Hooks;
using HillCrew.Host;
using HillCrew.Net;
using HillCrew.Seats;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests;

// Synthetic boundary only. Both endpoints execute the real five modules, event queues and wire codec.
internal sealed class Peer : INetworkTransport, IFootPort, ISeatPort, IHookPort, IWinchPort
{
    public readonly CrewHost Host;
    public CrewBus Bus => Host.Bus;
    public readonly int Me;
    public int HostId => 1;
    public Peer Other;
    public Truck Home => new((uint)(100 + Me), 1);
    public Truck Rig;
    public bool IsDriver => Rig == Home;
    public bool Linked = true, Mute, Duplicate;
    public IReadOnlyCollection<int> Peers => Linked ? new[] { Other.Me } : Array.Empty<int>();
    private readonly Queue<(int Peer, byte[] Body, bool Pose)> inbox = new();
    public readonly List<string> Trace = new();
    public readonly List<Decision> Decisions = new();
    public readonly Dictionary<int, CrewState> People = new();
    public readonly Dictionary<int, HumanRig> Humans = new();
    public readonly Dictionary<int, HookLine> Lines = new();
    public readonly Dictionary<Truck, WinchReadback> Readings = new();
    public readonly Dictionary<Truck, Control> Grants = new();
    public readonly List<DriveWinch> Drives = new();
    public readonly Dictionary<Truck, TruckView> Trucks = new();
    public SeatModule Seats => Host.Module<SeatModule>();
    public WinchModule Winch => Host.Module<WinchModule>();
    public CrewState Self => People[Me];

    public Peer(int me, int driver)
    {
        Me = me;
        Rig = new Truck((uint)(100 + driver), 1);
        Host = new CrewHost(new Frame(1, me, me == 1, 0, .025f), (c, s) => Trace.Add(c + " " + s));
        Bus.Register<INetworkTransport>(this);
        Bus.Register<IFootPort>(this);
        Bus.Register<ISeatPort>(this);
        Bus.Register<IHookPort>(this);
        Bus.Register<IWinchPort>(this);
        Bus.On<CrewState>(s => People[s.Player] = s);
        Bus.On<Decision>(d => { Decisions.Add(d); Trace.Add($"{d.Request.Sender} {d.Request.Intent.Kind} {d.Accepted} {d.Reason}"); });
        Bus.On<TruckView>(t => Trucks[t.Truck] = t);
        Bus.On<WinchReadback>(w => Readings[w.Truck] = w);
        Bus.On<Control>(c => Grants[c.Truck] = c);
        Bus.On<DriveWinch>(Drives.Add);
        Host.Start();
    }

    public void Send(int peer, byte[] packet, bool pose)
    {
        if (!Linked || Mute || !Other.Linked) return;
        if (peer != Other.Me) throw new InvalidOperationException("Wrong recipient");
        Other.inbox.Enqueue((Me, packet, pose));
        if (Duplicate) Other.inbox.Enqueue((Me, packet, pose));
    }

    public bool TryReceive(out int peer, out byte[] packet, out bool pose)
    {
        bool result = inbox.TryDequeue(out var row);
        (peer, packet, pose) = row;
        return result;
    }

    public void Step(long ms, Vec vehicle, float speed)
    {
        foreach (int index in new[] { 1, 2 })
        {
            var key = new Truck((uint)(100 + index), 1);
            if (Bus.FindTruck(key) == null) Bus.Track(key, new object());
            var view = key == Rig ? new TruckView(key, index, vehicle, speed)
                : new TruckView(key, index, new Vec(3.1f, 0, 0), 0);
            Bus.Emit(view);
        }
        Bus.Advance(Bus.Current with { NowMs = ms, DeltaSeconds = (ms - Bus.Current.NowMs) * .001f });
    }

    public void Key(ActionKind kind, bool down) => Bus.Emit(new Input(kind, down));
    public void Tap(ActionKind kind) { Key(kind, true); Key(kind, false); }

    public bool Blocked, Body;
    public Vec Feet;
    public WalkAxes Axes;
    public WalkAxes ReadAxes() => Axes;
    public bool TryFloor(Vec near, out Floor floor) { floor = new(0, 1); return true; }
    public bool CanStand(Vec feet, float radius, float height) => !Blocked;
    public bool TryLayout(TruckView truck, out ExitLayout layout) { layout = new(truck.Position, 0); return true; }
    public void SetBody(bool active, Vec feet) { Body = active; Feet = feet; }
    public Vec MoveBody(Vec delta)
    {
        if (!Body) throw new InvalidOperationException("Moved a disabled walker");
        return Feet = new(Feet.X + delta.X, Feet.Y + delta.Y, Feet.Z + delta.Z);
    }
    public void Show(HumanRig human) => Humans[human.Player] = human;
    public void Hide(int player) => Humans.Remove(player);

    private readonly object initialCamera = new();
    private Guid lease;
    public bool Parked, LookingAtWalker;
    public Truck Following;
    public int MapsPushed, MapsPopped;
    public object CaptureCamera() => initialCamera;
    public ParkingBrake ReadBrake(Truck home) => ParkingBrake.AutoHandbrake;
    public Guid PushOrbitMap()
    {
        if (lease != Guid.Empty) throw new InvalidOperationException("Second map lease");
        MapsPushed++;
        return lease = Guid.NewGuid();
    }
    public void Park(Truck home) { if (home != Home) throw new InvalidOperationException("Parked a different car"); Parked = true; }
    public void FollowTruck(Truck occupied) { Following = occupied; LookingAtWalker = false; }
    public void FollowWalker(CameraTarget target) { LookingAtWalker = true; Following = default; }
    public void RestoreCamera(object saved)
    {
        if (saved != initialCamera) throw new InvalidOperationException("Restored different camera");
        Following = Home;
        LookingAtWalker = false;
    }
    public void PopMap(Guid token)
    {
        if (lease == Guid.Empty || lease != token) throw new InvalidOperationException("Removed unrelated map");
        lease = Guid.Empty;
        MapsPopped++;
    }
    public void RestoreBrake(Truck home, ParkingBrake original)
    {
        if (home != Home || original != ParkingBrake.AutoHandbrake) throw new InvalidOperationException("Wrong brake");
        Parked = false;
    }

    public static readonly Vec Tree = new(1.65f, 1.1f, 6f);
    public IReadOnlyList<HookSocket> Sockets(int player)
    {
        var p = Trucks[Rig].Position;
        return new[] { new HookSocket(Rig, 1, new(p.X + 1.05f, p.Y + .95f, p.Z + 1.8f), 24) };
    }
    public IReadOnlyList<HookAnchor> Anchors(int player, HookSocket socket) => new[] { new HookAnchor(TargetKind.Tree, Tree) };
    public void Show(HookLine line) => Lines[line.Hand.Player] = line;
    void IHookPort.Hide(int player) => Lines.Remove(player);

    public uint Cable;
    public int Clips, Detaches;
    public bool TryRead(Truck truck, out WinchReadback value)
    {
        value = new(truck, Cable, Cable != 0, Cable == 0 ? 0 : 4.5f, .2f, false, false);
        return truck == Home;
    }
    public bool TryClip(Truck truck, Target target)
    {
        if (!IsDriver || truck != Home || Cable != 0 || target != new Target(1, TargetKind.Tree, Tree)) return false;
        Cable = (uint)(500 + ++Clips);
        return true;
    }
    public bool TryDetach(Truck truck, uint cable)
    {
        if (truck != Home || cable != Cable || Cable == 0) return false;
        Detaches++;
        Cable = 0;
        return true;
    }
    public WinchButtons Buttons(long now, WinchButtons original = default) => Winch.MergeInput(Home, Cable, original, now);
    public void Dispose() => Host.Dispose();
}
