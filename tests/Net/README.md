# Crew network verification

Run in this checkout, with the .NET 6 SDK available locally or on PATH.

```powershell
pwsh -NoProfile -File ./tests/Net/Test.ps1
pwsh -NoProfile -File ./Build.ps1 -Mode Test
```

The first command runs network-only tests. The second pairs the modules from this checkout. Both use synthetic vehicles and in-memory links. Neither starts the game. The full offline build additionally requires the pinned loader references.

## Reproducible results

The merged build runs 140 network assertions in this suite and tests the full trip with [two isolated plugin instances](../Linked). See the [release evidence](../../sprint/VERIFICATION.md).

| Offline test | Observable result |
|---|---|
| Program | Spoofed sender, stale epoch, duplicate board and unsafe exit fail. Solo control and stop stay local. |
| TransportTests | Both driver assignments work with clocks 70,000 ms apart. Only the driver receives motor pulses. A refresh waiting in the queue at driver expiry cannot restart the motor. A mismatched protocol cannot join. |
| Tour, run twice | P2 boards T1 after a denial, exits at rest, takes S1, walks to A1 and requests an attachment. Native readback is simulated. P1 delegates control, P2 reels, stops and pays out. The last refresh at 1,000 ms holds at 1,399 ms and goes neutral at 1,400 ms. The cable remains attached until an authorized release and readback. |
| Tour, late joins | A joining observer sees a carried hook. Joining after release replays no placement, attachment or motor operation. |
| Lifecycle | Disconnect, driver override, host migration, local reload with unchanged roster, generation change, consent expiry, stale controls, out-of-range carry and invalid poses are tested. A second passenger cannot claim the same seat. |
| HillNetDouble | Stand-ins exercise registration, positive crew IDs, per-channel discovery, runner identity, callback sender, command priority and unload. |

## Integration

- Before starting the modules, register the result of `HillNetTransport.TryCreate(Func<object> runner, Action<string> log)` as `INetworkTransport` if available. The host coordinates framework ticking, runner lifetime, roster updates, reset and adapter disposal. The adapter does not install or load a framework from disk.
- Without a transport, solo play retains local validation. Guest requests fail closed. With transport, a challenge and reply establish a connection generation. Sender identity comes from the runner callback. Both ends need the same protocol version and scene epoch. The v1 channel names identify the mod contract. Packet version 4 adds a permission check and idle keepalive. The 0.1.0 builds use version 3 and cannot join.
- While control is granted, each side checks the grant, cable, truck and operator every 250 ms. A mismatch can retire only that grant. Checks cannot issue a command, extend the 400 ms cutoff, restore control or accept an earlier permission. A healthy quiet link sends one keepalive per second. Five seconds of command silence invalidates the relationship even if movement packets arrive.
- Crew IDs use positive `PlayerRef.RawEncoded` or checked `PlayerId + 1`. Discovery uses the framework's original `PlayerId`. Host `PlayerHas` and guest `HostHas` are checked when available. Incoming commands take priority over the separate 10 Hz pose channel. The underlying Joof transport may still use one reliable stream.
- The host records one passenger per vehicle and one operator per cable. The driver approves boarding, control, portable placement by another player and clipping by a walker who did not exit that truck. Only the input owner reports cable changes. Approval of an operation cannot confirm stock physics or inventory.
- Provisional limits include 0.5 m/s for parking, 5 m for boarding, 350 ms for a host exit check, 3.5 m from the walking root to a proposed hook target, and 60 m for remote operation or carry. These broad checks complement local hand, obstruction and native rope limits. Approval expires at 10 seconds. Idle control expires at 30 seconds. Active control expires at 400 ms on both the host and the driver's local monotonic clock.

## Live checks still open

The private build snapshot confirms the runner, player and roster types. The [HillNet public API](https://github.com/Jeffrharr/JoofOTHFramework/blob/master/HillNet.cs) was checked against the adapter. Simulated framework tests cover both handler lifetimes. No game, actual Joof binary or second PC was run. Measure latency during walking updates, test both driver roles, disconnect during a pull and verify stock attachment, input authority, terrain streaming and inventory.
