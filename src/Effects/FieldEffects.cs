#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.Seats;
using HillCrew.V1;

namespace HillCrew.Effects;

// Local presentation only. Movement, cabin state and acceptance stay with
// their owners. StepHeard is the only playback path, including for ourselves.
public sealed partial class FieldEffects : IDisposable
{
    private readonly ICrew bus;
    private readonly IImpactPlayer audio;
    private readonly List<IDisposable> listeners = new();
    private readonly Dictionary<int, CrewState> people = new();
    private readonly Dictionary<(Truck,int),CabinSeat> cabin = new();
    private readonly Dictionary<int, uint> steps = new(), doors = new();
    private readonly BootContacts boots = new();
    private ISurfaceProbe? ground;
    private Pose? prepared;
    private bool disposed;
    internal int StepCount { get; private set; }
    internal int DoorCount { get; private set; }
    internal int ContactCount { get; private set; }
    internal int IncomingSteps { get; private set; }
    internal int IncomingDoors { get; private set; }
    internal int AcceptedSteps { get; private set; }
    internal int LocatedDoors { get; private set; }
    internal StepHeard? LastStep { get; private set; }
    internal DoorClosed? LastDoor { get; private set; }
    internal GameAudio.Start? StepAudio { get; private set; }
    internal GameAudio.Start? DoorAudio { get; private set; }
    internal Vec DoorPosition { get; private set; }
    internal long LastContactMs { get; private set; }
    internal long LastStepMs { get; private set; }
    internal long LastDoorMs { get; private set; }

    public FieldEffects(ICrew bus) : this(bus, new SpatialAudio(bus)) { }

    internal FieldEffects(ICrew bus, IImpactPlayer audio)
    {
        this.bus = bus;
        this.audio = audio;
        listeners.Add(bus.On<Reset>(_ => Clear()));
        listeners.Add(bus.On<MemberLeft>(m => { Forget(m.Player); ForgetSlots(m.Home); }));
        listeners.Add(bus.On<TruckLost>(m => ForgetSlots(m.Truck)));
        listeners.Add(bus.On<CabinSeat>(s => cabin[(s.Truck,s.Seat)]=s));
        listeners.Add(bus.On<CrewState>(State));
        listeners.Add(bus.On<StepHeard>(Step));
        listeners.Add(bus.On<DoorClosed>(Door));
        listeners.Add(bus.On<RemotePose>(p => ObserveWater(p.Value)));
        listeners.Add(bus.On<Frame>(UpdateRipples));
        BindVisuals();
    }

    private T? Service<T>() where T : class => (bus as IServiceProvider)?.GetService(typeof(T)) as T;

    private void State(CrewState next)
    {
        people[next.Player] = next;
        if (next.Mode != Mode.Walking) swimming.Remove(next.Player);
        if (next.Player == bus.Current.Me && audio is SpatialAudio sound) sound.Warm();
        if (next.Mode != Mode.Walking && next.Player == bus.Current.Me)
        {
            prepared = null;
            boots.Clear();
        }
        StateChanged(next);
    }

    private void ForgetSlots(Truck truck)
    {
        for(int i=0;i<4;i++) cabin.Remove((truck,i));
    }

    private static bool Fresh(Dictionary<int, uint> seen, int player, uint sequence)
    {
        if (sequence == 0 || seen.TryGetValue(player, out uint last) && unchecked((int)(sequence - last)) <= 0)
            return false;
        seen[player] = sequence;
        return true;
    }

    private void Step(StepHeard heard)
    {
        ++IncomingSteps;
        var step = heard.Value;
        if (!people.TryGetValue(heard.Player, out var person) || person.Mode != Mode.Walking ||
            !FootMath.Valid(step.World) || step.Strength is <= 0 or > 1.5f || !float.IsFinite(step.Strength) ||
            (byte)step.Kind > (byte)GroundKind.ShallowWater || !Fresh(steps, heard.Player, heard.Sequence)) return;
        ++AcceptedSteps;
        int variant = (int)(heard.Sequence + (uint)heard.Player) & 3;
        var cue = step.Landing ? Impact.Landing : Impact.Foot;
        if (step.Kind == GroundKind.ShallowWater)
        {
            if (!step.Landing && swimming.Contains(heard.Player))
                cue = step.Strength >= .9f ? Impact.Splash : Impact.Stroke;
            SurfaceContact(heard, person.Home, cue);
        }
        if (!audio.Play(new(cue, step.Kind, step.World, step.Strength, variant))) return;
        LastStep = heard;
        StepAudio = (audio as SpatialAudio)?.LastStart;
        LastStepMs = bus.Current.NowMs;
        ++StepCount;
    }

    private bool TruckPose(Truck truck, out Vec position, out Vec angles)
    {
        position = angles = default;
        if (truck.Generation == 0) return false;
        if (Service<ISeatVisual>() is { } seats)
            return seats.TryTransform(truck, out position, out angles) && FootMath.Valid(position) && FootMath.Valid(angles);
        var transform = Live.Get(bus.FindTruck(truck), "transform");
        return Live.Alive(transform) && Live.TryPosition(Live.Get(transform, "position"), out position) &&
            Live.TryPosition(Live.Get(transform, "eulerAngles"), out angles);
    }

    private void Door(DoorClosed close)
    {
        ++IncomingDoors;
        if (close.Seat is < 0 or > 3 || !Fresh(doors, close.Player, close.Sequence) ||
            !TruckPose(close.Truck, out var origin, out var angles)) return;
        var layout = SeatLayout.Standard;
        // Match the handle used in SeatModule.Door, including rolled trucks.
        if (close.Seat>1 && !cabin.ContainsKey((close.Truck,close.Seat))) return;
        var sill = cabin.TryGetValue((close.Truck,close.Seat),out var place) ? place.LocalDoor :
            close.Seat == 0 ? layout.LeftDoor : layout.RightDoor;
        var handle = SeatLayout.World(origin, angles, sill with { Y = sill.Y + .85f });
        ++LocatedDoors;
        if (!audio.Play(new(Impact.Door, GroundKind.Metal, handle, 1, (int)close.Sequence & 3))) return;
        LastDoor = close;
        DoorAudio = (audio as SpatialAudio)?.LastStart;
        LastDoorMs = bus.Current.NowMs;
        DoorPosition = handle;
        ++DoorCount;
    }

    public void Prepare(HumanRig rig, Pose pose, bool eye, float pitch, float? eyeAdvance = null)
    {
        if (disposed) return;
        if (pose.Player == bus.Current.Me) prepared = pose;
        PrepareVisuals(rig, pose, eye, pitch, eyeAdvance);
        PrepareSurface(rig, pose);
    }

    public void Observe(HumanRig rig)
    {
        if (disposed) return;
        ObserveVisuals(rig);
        if (rig.Player != bus.Current.Me || prepared is not Pose pose) return;
        prepared = null;
        ground ??= Service<ISurfaceProbe>();
        if (boots.Sample(rig, pose, bus.Current.DeltaSeconds, ground, out var step))
        {
            ++ContactCount;
            LastContactMs = bus.Current.NowMs;
            bus.Emit(step);
        }
    }

    private void Forget(int player)
    {
        people.Remove(player);
        steps.Remove(player);
        doors.Remove(player);
        swimming.Remove(player);
        if (player == bus.Current.Me) { prepared = null; boots.Clear(); }
        ForgetVisuals(player);
    }

    private void Clear()
    {
        people.Clear();
        cabin.Clear();
        steps.Clear();
        doors.Clear();
        prepared = null;
        ground = null;
        boots.Clear();
        audio.Clear();
        StepCount = DoorCount = ContactCount = 0;
        IncomingSteps = IncomingDoors = AcceptedSteps = LocatedDoors = 0;
        LastContactMs = LastStepMs = LastDoorMs = 0;
        LastStep = null;
        LastDoor = null;
        DoorAudio = StepAudio = null;
        DoorPosition = default;
        ClearRipples();
        ClearVisuals();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var token in listeners) token.Dispose();
        listeners.Clear();
        Clear();
        audio.Dispose();
    }

    partial void BindVisuals();
    partial void PrepareVisuals(HumanRig rig, Pose pose, bool eye, float pitch, float? eyeAdvance);
    partial void ObserveVisuals(HumanRig rig);
    partial void StateChanged(CrewState next);
    partial void ForgetVisuals(int player);
    partial void ClearVisuals();
}
