#nullable enable
using System;
using System.Collections.Generic;
using HillCrew.V1;

namespace HillCrew.Net;

public sealed partial class NetworkModule : IModule
{
    private readonly List<IDisposable> subscriptions = new();
    private ICrew crew = null!;
    private CrewAuthority? authority;
    private INetworkTransport? transport;
    private readonly Dictionary<Truck, TruckView> views = new();
    private readonly Dictionary<Truck, WinchReadback> latest = new();
    private readonly Dictionary<Truck, long> nextReading = new();
    private uint epoch, sequence;
    private int me;
    private bool host, started;
    private Func<int,Truck,int,Vec,bool,bool>? validateExit;
    public Func<int,Truck,int,Vec,bool,bool>? ValidateExit
    {
        get => validateExit;
        set
        {
            validateExit = value;
            if (authority != null) authority.ValidateExit = value;
        }
    }

    public void Bind(ICrew instance)
    {
        if (subscriptions.Count != 0) throw new InvalidOperationException("NetworkModule already bound");
        crew = instance;
        transport = (instance as IServiceProvider)?.GetService(typeof(INetworkTransport)) as INetworkTransport;
        subscriptions.Add(crew.On<Frame>(FrameChanged));
        subscriptions.Add(crew.On<Reset>(_ => Clear()));
        subscriptions.Add(crew.On<TruckView>(View));
        subscriptions.Add(crew.On<TruckLost>(lost =>
        {
            if (!views.Remove(lost.Truck, out var view)) return;
            latest.Remove(lost.Truck);
            nextReading.Remove(lost.Truck);
            authority?.Leave(view.Driver, lost.Truck);
        }));
        subscriptions.Add(crew.On<ExitCheck>(e => authority?.Observe(e)));
        subscriptions.Add(crew.On<WinchReadback>(Readback));
        subscriptions.Add(crew.On<Intent>(LocalIntent));
        subscriptions.Add(crew.On<LocalPose>(LocalWalk));
        BindActivities();
        BindOutdoors();
    }

    private void EnsureStarted()
    {
        var frame = crew.Current;
        int leader = transport?.HostId ?? frame.Me;
        if (started && frame.Epoch == epoch && frame.Me == me && frame.IsHost == host && leader == hostId) return;
        Clear();
        epoch = frame.Epoch;
        me = frame.Me;
        host = frame.IsHost;
        hostId = leader;
        if (host) authority = new CrewAuthority(epoch, Publish)
            { ValidateExit=validateExit, ResolveRide=support, ResolveWater=water,
              ResolveGrip=grip, CanBeginRoofGrip=canBeginRoofGrip, CabinCapacity=capacity, BedSurface=bedSurface,
              ResolveImpact=resolveImpact, VerifyLanding=verifyLanding };
        started = true;
    }

    private void FrameChanged(Frame frame)
    {
        EnsureStarted();
        authority?.Tick(frame.NowMs);
        ExpireMotors(frame.NowMs);
        if (transport != null)
        {
            Pump(transport,frame.NowMs);
            AuditStrokes(frame.NowMs);
        }
    }

    private void View(TruckView view)
    {
        EnsureStarted();
        if (view.Truck.Generation == 0 ||
            views.TryGetValue(view.Truck,out var prior) && prior.Driver != view.Driver) return;
        views[view.Truck] = view;
        if (view.Driver == me || Paired(view.Driver)) authority?.Observe(view);
    }

    private void Readback(WinchReadback value)
    {
        if (!views.TryGetValue(value.Truck,out var view) || view.Driver != me) return;
        if (host && !authority!.Observe(me,value)) return;
        var old = latest.GetValueOrDefault(value.Truck);
        latest[value.Truck] = value;
        if (value.Cable == old.Cable && value.Attached == old.Attached &&
            crew.Current.NowMs < nextReading.GetValueOrDefault(value.Truck)) return;
        nextReading[value.Truck] = crew.Current.NowMs + 125;
        if (host) Broadcast(value);
        else Send(hostId,value);
    }

    private void LocalIntent(Intent intent)
    {
        EnsureStarted();
        var request = new Request(epoch,me,checked(++sequence),intent);
        if (!Wire.Supported(intent.Kind))
        {
            crew.Emit(new Decision(request,false,"Unsupported co-op action"));
            return;
        }
        if (host) authority!.Submit(me,request,crew.Current.NowMs);
        else if (Paired(hostId))
        {
            if (intent.Kind is ActionKind.Stop or ActionKind.Revoke or ActionKind.Detach &&
                strokes.TryGetValue(intent.Truck, out var c) && intent.Ref == c.Grant && intent.Cable == c.Cable &&
                (me == c.Operator || views.TryGetValue(intent.Truck, out var v) && v.Driver == me))
                Deliver(new Control(c.Truck,c.Cable,0,0));
            Send(hostId,request);
        }
        else crew.Emit(new Decision(request,false,"No compatible host"));
    }

    private void Publish(int? destination, object value)
    {
        if (!destination.HasValue || destination == me) Deliver(value);
        if (!destination.HasValue) Broadcast(value,value switch
        {
            Pose p=>p.Player, FallStart f=>f.Player, FallSample m=>m.Player, FallRecovery e=>e.Player, _=>(int?)null
        });
        else if (destination != me) Send(destination.Value,value);
    }

    private void Deliver(object value)
    {
        switch (value)
        {
            case CrewState s:
                if (s.Player == me) lastPose = null;
                crew.Emit(s);
                break;
            case MemberLeft left: crew.Emit(left); break;
            case Decision d: crew.Emit(d); break;
            case DriveWinch w: Motor(w); break;
            case Control c:
                if (running.TryGetValue(c.Truck,out var old) && (c.Grant != old.Grant || c.Cable != old.Cable))
                {
                    running.Remove(c.Truck);
                    crew.Emit(old with { Direction=Direction.Neutral, ExpiresLocalMs=crew.Current.NowMs });
                }
                if (c.Grant != 0) strokes[c.Truck] = c;
                else strokes.Remove(c.Truck);
                crew.Emit(c);
                break;
            case WinchReadback w: crew.Emit(w); break;
            case Pose pose when pose.Player != me: crew.Emit(new RemotePose(pose)); break;
            case LampState l: crew.Emit(l); break;
            case StepHeard h: crew.Emit(h); break;
            case DoorClosed d: crew.Emit(d); break;
            case ShoveApplied p: crew.Emit(p); break;
            case ToolGrant g when g.Player==me: crew.Emit(g); break;
            case EngineReading e when !host && e.Serial!=0 && views.ContainsKey(e.Truck): crew.Emit(e); break;
            case IgnitionAccepted i when views.TryGetValue(i.Truck,out var owner) && owner.Driver==me: crew.Emit(i); break;
            case RadioState s: crew.Emit(s); break;
            case BrakeState b: crew.Emit(b); break;
            case TrailState t: crew.Emit(t); break;
            case FallStart f when f.Player!=me: crew.Emit(f); break;
            case FallSample m when m.Player!=me: crew.Emit(m); break;
            case FallRecovery e when e.Player!=me: crew.Emit(e); break;
            case FallDeclined d: crew.Emit(d); break;
            case WearState w: crew.Emit(w); break;
            case SpraySeen s: crew.Emit(s); break;
        }
    }

    private void Clear()
    {
        if (started)
        {
            StopAll();
            if (transport is HillNetTransport bridge) bridge.ClearInbox();
        }
        links.Clear();
        views.Clear();
        latest.Clear();
        nextReading.Clear();
        lastPose = null;
        nextAudit = 0;
        strokes.Clear();
        running.Clear();
        authority = null;
        started = false;
        sequence = 0;
    }

    public void Dispose()
    {
        foreach (var s in subscriptions) s.Dispose();
        subscriptions.Clear();
        Clear();
        transport = null;
    }
}
