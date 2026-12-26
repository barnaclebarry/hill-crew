using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Lab;

// One instance for one active game session. Calls occur on the game thread.
public interface ILiveCheck : IDisposable
{
    void Bind(GameSession session, ICrew bus, Action<string, bool, string> report);
    void Tick(long nowMs);
}
