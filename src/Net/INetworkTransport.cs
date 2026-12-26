#nullable enable
using System.Collections.Generic;

namespace HillCrew.Net;

/// <summary>
/// Optional game-thread adapter, registered with ICrew's IServiceProvider before Bind.
/// HostId and Peers come from the current runner, never from messages.
/// Send and TryReceive use reliable ordered control (pose = false) and a separate
/// droppable latest-pose channel. Never queue poses ahead of control traffic.
/// A callback on another thread must enqueue a copy with its actual sender ID.
/// Drop old queues on session change. No calls into Unity from transport callbacks.
/// </summary>
public interface INetworkTransport
{
    int HostId { get; }
    IReadOnlyCollection<int> Peers { get; }
    void Send(int peer, byte[] packet, bool pose);
    bool TryReceive(out int peer, out byte[] packet, out bool pose);
}
