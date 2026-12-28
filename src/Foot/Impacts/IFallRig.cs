using HillCrew.V1;

namespace HillCrew.Foot;

// One solver owns gravity and contact integration for each airborne body.
// Only the local rider proposes corrections and a grounded recovery.
public interface IFallRig
{
    bool Begin(FallStart start);
    bool Step(int player,uint id,float dt);
    bool TrySample(int player,uint id,out FallSample sample);
    void Correct(FallSample sample);
    void Recover(FallRecovery recovery);
    void Cancel(int player,uint id);
}

public interface IFallWorld
{
    Vec Gravity { get; }

    // Query in world metres, returning the allowed sphere CENTRE. A clear
    // path returns true with zero normal. A failed query is never free space.
    bool Sweep(Vec point,Vec motion,float radius,out Vec allowedPoint,out Vec normal,out Vec surfaceVelocity);
}
