using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Foot;

// Runs only on fixed updates. The walking controller owns the release,
// camera, network authority and the clearance test for getting up.
public sealed class FallRig : IFallRig
{
    private readonly Func<int,HumanRig> find;
    private readonly IFallWorld world;
    private readonly Dictionary<int,FallBody> active = new();

    public FallRig(Func<int,HumanRig> find, IFallWorld world)
    {
        this.find = find ?? throw new ArgumentNullException(nameof(find));
        this.world = world ?? throw new ArgumentNullException(nameof(world));
    }

    public bool Begin(FallStart start)
    {
        if (start.Player < 0 || start.Id == 0 || active.ContainsKey(start.Player) ||
            start.Truck.Generation == 0 || start.Truck.NetworkId == 0 ||
            start.Cause is < FallCause.Brake or > FallCause.Bump ||
            !float.IsFinite(start.Yaw) || !FootMath.Valid(start.Feet) ||
            !(FootMath.DistanceSquared(start.Feet,start.Contact) <= 6.25f) ||
            !(V(start.Velocity).LengthSquared() <= 125*125) ||
            !(V(start.AngularVelocity).LengthSquared() <= 60*60)) return false;
        var rig = find(start.Player);
        if (rig == null || rig.Seated || rig.Player != start.Player) return false;
        rig.BeginFall(start);
        var body = new FallBody(rig,start);
        active.Add(start.Player,body);
        return true;
    }

    private FallBody Find(int player,uint id) =>
        active.TryGetValue(player,out var body) && body.Id == id ? body : null;

    public bool Step(int player,uint id,float dt)
    {
        var body = Find(player,id);
        return body != null && dt is > 0 and <= .1f && body.Step(world,dt);
    }

    public bool TrySample(int player,uint id,out FallSample sample)
    {
        var body = Find(player,id);
        sample = body?.Sample() ?? default;
        return body != null;
    }

    public void Correct(FallSample sample)
    {
        var up = V(sample.Up);
        var forward = V(sample.Forward);
        if (!FootMath.Valid(sample.Pelvis) || sample.MaxSpeed is not (>= 0 and <= 160) ||
            !(V(sample.Velocity).LengthSquared() <= 125*125) || up.LengthSquared() is not (> .9f and < 1.1f) ||
            forward.LengthSquared() is not (> .9f and < 1.1f) ||
            MathF.Abs(Vector3.Dot(up,forward)) >= .05f) return;
        Find(sample.Player,sample.Id)?.Correct(sample);
    }

    public void Recover(FallRecovery recovery)
    {
        if (Find(recovery.Player,recovery.Id) is not { } body || !FootMath.Valid(recovery.Feet) ||
            !float.IsFinite(recovery.Yaw)) return;
        active.Remove(recovery.Player);
        body.Rig.FinishFall(recovery);
    }

    public void Cancel(int player,uint id)
    {
        if (Find(player,id) is not { } body) return;
        active.Remove(player);
        body.Rig.FinishFall(null);
    }
}
