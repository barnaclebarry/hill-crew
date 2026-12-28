using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.VehicleActions;

public sealed partial class VehicleActionsModule
{
    private NativeShove physics;
    private ShoveQueue queue;
    private ShoveHold hold;
    private readonly HashSet<int> walkers=new();
    private readonly Dictionary<int,(Pose Value,long At)> others=new();
    private readonly Type clock=Live.TypeOf("UnityEngine.Time");

    public Func<int,bool> InUse { get; set; }
    public IReadOnlyList<PushReceipt> Pushes => physics?.Samples;
    public bool CanPush => Offer(out _);
    public string PushPrompt => CanPush ? "Push vehicle" : "";

    private void BindPush()
    {
        hold=new ShoveHold(bus);
        physics=new NativeShove(bus,panels,Actor,NativeShove.Calibration);
        queue=new ShoveQueue(physics);
        subscriptions.Add(bus.On<ShoveApplied>(press => queue.Observe(press,Environment.TickCount64)));
        subscriptions.Add(bus.On<CrewState>(s =>
        {
            if (s.Mode==Mode.Walking) walkers.Add(s.Player);
            else Leave(s.Player);
        }));
        subscriptions.Add(bus.On<RemotePose>(s =>
        {
            if (walkers.Contains(s.Value.Player)) others[s.Value.Player]=(s.Value,Environment.TickCount64);
        }));
        subscriptions.Add(bus.On<MemberLeft>(s => Leave(s.Player)));
    }

    private Pose? Actor(int player)
    {
        if (!walkers.Contains(player) || InUse?.Invoke(player)==true) return null;
        if (player==bus.Current.Me) return hold.Active && Grounded?.Invoke()==true && Focused?.Invoke()==true ? local : null;
        // Idle remote poses arrive every 400 ms, distinct from the 100 ms brace.
        return others.TryGetValue(player,out var p) && Environment.TickCount64-p.At<600 ? p.Value : null;
    }

    private void Leave(int player)
    {
        walkers.Remove(player);
        others.Remove(player);
        queue.Stop(player);
    }

    private bool Offer(out Shove press)
    {
        press=default;
        if (!NativeShove.Calibration.Valid || hooks?.PortableUiActive==true || InUse?.Invoke(bus.Current.Me)==true ||
            !Target(null,out var hit) || local is not Pose pose) return false;
        try
        {
            // Prefer a comfortable two-handed height, but only when the
            // secondary eye ray actually contacts this very same body.
            var aim=hit.Contact with { Y=pose.Position.Y+(pose.Crouched ? .70f : .95f) };
            if (panels.Find(pose,hit with { Contact=aim },out var lower) &&
                ShoveBody.DirectionAt(pose,lower,out _)) hit=lower;
            if (!physics.Resolve(hit,pose,false,out var current)) return false;
            press=new Shove(hit.Vehicle.Truck,current.Contact,current.Direction,true);
            return true;
        }
        catch (Exception) { return false; }
    }

    public void HoldPush(bool down)
    {
        if (hold==null) return;
        hold.Sample(down,down && Offer(out var press) ? press : null,Environment.TickCount64);
    }

    // The session owner calls this once per Unity fixed step. Never apply
    // forces while handling a network callback or updating the input sample.
    public void Simulate()
    {
        if (bus==null || !NativeShove.Calibration.Valid || Live.Get(clock,"inFixedTimeStep") is not true ||
            Live.Get(clock,"fixedTimeAsDouble") is not double step) return;
        physics.After(step);
        queue.Step(Environment.TickCount64,step);
    }
}
