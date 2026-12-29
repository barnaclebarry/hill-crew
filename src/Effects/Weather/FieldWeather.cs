#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.Foot;
using HillCrew.V1;

namespace HillCrew.Effects;

// Only a person's own client integrates their exposure. Peers render the
// accepted compact layers. A spray is one source event, never a second
// application of someone else's already-dirty clothing.
public sealed class FieldWeather : IDisposable
{
    private readonly ICrew crew;
    private readonly Func<int,HumanRig?> find;
    private readonly IWeatherPort port;
    private readonly Weathering local=new();
    private readonly Dictionary<int,CrewState> actors=new();
    private readonly Dictionary<int,Wear> coatings=new();
    private readonly Dictionary<Truck,TruckView> trucks=new();
    private readonly Dictionary<(Truck,int),uint> sprays=new();
    private readonly IDisposable[] hooks;
    private readonly Action<TireContact> touch;
    private readonly Action<WheelSpray> emit;
    private ISurfaceProbe? ground;
    private uint stepSequence;
    private long nextReading,nextTire,nextSend,refresh;
    private float elapsed;
    private Wear last;
    private bool disposed,reported,cleanPending;

    internal Sky Sky { get; private set; }
    internal int Sent { get; private set; }
    internal int SpraySent { get; private set; }
    internal int Sprayed { get; private set; }
    internal int TireTouches { get; private set; }
    internal int Received { get; private set; }
    internal WheelSpray? LastSpray { get; private set; }
    internal SpraySeen LastReceipt { get; private set; }
    internal SprayContact? LastContact { get; private set; }

    public FieldWeather(ICrew crew,Func<int,HumanRig?> find) : this(crew,find,new WeatherPort(crew)) { }

    internal FieldWeather(ICrew crew,Func<int,HumanRig?> find,IWeatherPort port)
    {
        this.crew=crew;
        this.find=find;
        this.port=port;
        touch=Tire;
        emit=Emit;
        hooks=new[]
        {
            crew.On<CrewState>(s=>actors[s.Player]=s),
            crew.On<TruckView>(t=>trucks[t.Truck]=t),
            crew.On<TruckLost>(t=>Forget(t.Truck)),
            crew.On<MemberLeft>(Leave),
            crew.On<StepHeard>(Step),
            crew.On<SpraySeen>(Spray),
            crew.On<WearState>(Wear),
            crew.On<Frame>(Tick),
            crew.On<Reset>(_=>Clear())
        };
    }

    internal static Wear Appearance(ICrew bus,int player) =>
        (bus as IServiceProvider)?.GetService(typeof(FieldWeather)) is FieldWeather field &&
        field.coatings.TryGetValue(player,out var value) ? value : default;

    private HumanRig? Outside()
    {
        int me=crew.Current.Me;
        if (!actors.TryGetValue(me,out var state) || state.Mode!=Mode.Walking) return null;
        var rig=find(me);
        return rig is { Seated:false,Presented:true } ? rig : null;
    }

    private void Step(StepHeard heard)
    {
        if (heard.Player!=crew.Current.Me || heard.Sequence==0 ||
            stepSequence!=0 && unchecked((int)(heard.Sequence-stepSequence))<=0 || Outside()==null) return;
        stepSequence=heard.Sequence;
        local.Step(heard.Value);
    }

    private void Tire(TireContact tire)
    {
        if (Outside() is not { } actor) return;
        var before=local.Value;
        local.Tire(actor,tire,port);
        if (local.Value!=before) ++TireTouches;
    }

    private void Emit(WheelSpray source)
    {
        if (!trucks.TryGetValue(source.Truck,out var truck) || truck.Driver!=crew.Current.Me ||
            FootMath.DistanceSquared(source.Origin,truck.Position)>64) return;
        ++SpraySent;
        crew.Emit(source);
    }

    private void Spray(SpraySeen seen)
    {
        var s=seen.Value;
        if (seen.Sequence==0 || s.Wheel is <0 or >=8 || s.Strength is not (>0 and <=1) ||
            s.Kind is not (GroundKind.Mud or GroundKind.Dirt or GroundKind.Sand or GroundKind.Gravel or
                GroundKind.Snow or GroundKind.ShallowWater) ||
            !trucks.TryGetValue(s.Truck,out var truck) || truck.Driver!=seen.Player ||
            !(FootMath.DistanceSquared(s.Origin,truck.Position)<=64)) return;
        var key=(s.Truck,s.Wheel);
        if (sprays.TryGetValue(key,out uint prior) && unchecked((int)(seen.Sequence-prior))<=0) return;
        sprays[key]=seen.Sequence;
        LastSpray=s;
        LastReceipt=seen;
        LastContact=null;
        if (Outside() is not { } actor) return;
        try
        {
            if (local.Spray(actor,s,port,out var contact)) ++Sprayed;
            LastContact=contact;
        }
        catch (Exception error) { Warn(error); }
    }

    private void Set(int player,Wear value)
    {
        coatings[player]=value;
        if (find(player) is { } rig) rig.Coating=value;
    }

    private void Wear(WearState accepted)
    {
        if (!actors.ContainsKey(accepted.Player)) return;
        if (accepted.Player==crew.Current.Me)
        {
            // A delayed echo must not repaint a clean glove after a swim.
            if (!accepted.Snapshot && accepted.Value!=last) return;
            cleanPending=false;
            if (accepted.Snapshot) local.Restore(last=accepted.Value);
        }
        Set(accepted.Player,accepted.Value);
        ++Received;
    }

    private void Tick(Frame frame)
    {
        if (disposed || frame.DeltaSeconds<=0) return;
        // Also bind a late-created rig to an earlier snapshot. No
        // geometry or texture work is needed when its layers are unchanged.
        foreach (var pair in coatings)
            if (find(pair.Key) is { } model) model.Coating=pair.Value;
        elapsed+=MathF.Min(.1f,frame.DeltaSeconds);
        if (frame.NowMs<nextReading || !actors.TryGetValue(frame.Me,out var state)) return;
        nextReading=frame.NowMs+100;
        float seconds=MathF.Min(elapsed,.25f);
        elapsed=0;
        var actor=Outside();
        try { Sky=port.ReadSky(); }
        catch (Exception error) { Sky=default; Warn(error); }
        try
        {
            ground??=(crew as IServiceProvider)?.GetService(typeof(ISurfaceProbe)) as ISurfaceProbe;
            local.Advance(actor,state.Mode!=Mode.Walking,Sky,ground,port,seconds);
        }
        catch (Exception error) { Warn(error); }
        if (frame.NowMs>=nextTire)
        {
            nextTire=frame.NowMs+250;
            foreach (var truck in trucks.Values)
            {
                if (truck.Driver!=frame.Me && (actor==null ||
                    FootMath.DistanceSquared(truck.Position,actor.Pelvis.World)>64)) continue;
                try { port.ReadTires(truck,touch,emit); }
                catch (Exception error) { Warn(error); }
            }
        }
        var now=local.Value;
        if (frame.NowMs<nextSend || now==last && (now==default && !cleanPending || frame.NowMs<refresh)) return;
        nextSend=frame.NowMs+250;
        refresh=frame.NowMs+2000;
        // A burst of arrivals can throttle the final drying update at
        // the host. Retry at the normal quiet rate until the owner sees
        // that acknowledgement. A freshly joined clean player stays quiet.
        cleanPending=now==default;
        last=now;
        Set(frame.Me,now);
        ++Sent;
        crew.Emit(now);
    }

    private void Warn(Exception error)
    {
        if (reported) return;
        reported=true;
        crew.Report("Weather","Surface observation unavailable. "+error.GetBaseException().Message);
    }

    private void Forget(Truck truck)
    {
        trucks.Remove(truck);
        port.Forget(truck);
        for (int i=0;i<8;++i) sprays.Remove((truck,i));
    }

    private void Leave(MemberLeft member)
    {
        actors.Remove(member.Player);
        coatings.Remove(member.Player);
        if (find(member.Player) is { } actor) actor.Coating=default;
        Forget(member.Home);
    }

    private void Clear()
    {
        foreach (int player in coatings.Keys)
            if (find(player) is { } actor) actor.Coating=default;
        actors.Clear();
        coatings.Clear();
        trucks.Clear();
        sprays.Clear();
        stepSequence=0;
        last=default;
        local.Restore(default);
        ground=null;
        port.Reset();
        elapsed=0;
        reported=cleanPending=false;
        Sky=default;
        LastSpray=null;
        LastReceipt=default;
        LastContact=null;
        Sent=Received=SpraySent=Sprayed=TireTouches=0;
        nextReading=nextTire=nextSend=refresh=0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        foreach (var hook in hooks) hook.Dispose();
        Clear();
    }
}
