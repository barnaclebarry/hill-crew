# Crew network verification

Run these from the checkout. Both suites use synthetic vehicles and links.

```powershell
./Build.ps1 -Suite Net
./Build.ps1 -Suite Linked
```

Net exercises the session and packet code. [Linked](../Linked) drives inputs through two isolated instances of the plugin. Neither launches the game. The [two-PC procedure](../../live/Paired/README.md) checks the actual framework and game separately.

## Open co-op

The host tracks one driver and one passenger per truck. A friend can board a parked truck with an available passenger seat while its owner drives or walks from it. Boarding never transfers vehicle input authority. A safe exit needs a current ground check. The broad host limits are 0.5 m/s for parking, 5 m to board, 350 ms for an exit check, 3.5 m from the walker's root to the proposed hook target and 60 m for carry or operation. The owner's native adapter repeats the detailed hand, socket and target checks. Portable placement stays with the game's local tool. The network can request a clip to the resulting registered object.

Holding reel or payout begins one stroke on an attached cable. The host announces the operator and stroke ID, forwards the first pulse to the truck's input owner and broadcasts the decision. Refreshes must match the operator, cable, direction and ID. An accepted refresh sends a single pulse to the driver. The host reports rejections to the sender and broadcasts the stop, leaving room on the ordered link for the release. A fresh press starts the next stroke after release. A nearby friend can stop the identified stroke or detach the current cable. Only the vehicle owner reports attachment and physical movement. A command by itself proves neither.

The host and the driver use separate monotonic clocks. Motion expires at 400 ms without a refresh. Both ends reconcile active strokes every 250 ms. These checks can retire stale state without starting or extending movement. A healthy quiet link sends a keepalive each second. Five seconds of command silence ends the connection even if poses still arrive.

## Regression coverage

| Fixture | Observable result |
|---|---|
| Program and SharedTests | Direct boarding, walking owner, one passenger, safe exits, operator contention, reversal and stop. Wrong reporters, expired commands and retired action tags fail. |
| TransportTests | Both driving assignments run 70 seconds apart on their local clocks. Version 6 challenges and replies trigger a single mismatch notice in the version 7 receiver. Only the driver receives motor pulses. A refresh waiting in the queue at expiry cannot restart the motor. |
| Tour | Both assignments board and walk a hook to a tree or registered portable. Synthetic readback starts and ends the cable. A late join sees the carry without replaying physical actions. |
| Lifecycle and StrokeTests | Departure, rejoin, replacement, migrated host, missing stop, command blackout, delayed audit, invalid poses and stale controls. |
| HillNetDouble and PresentationTests | Registration, per-channel discovery, bounded frame delivery, fallback, runner identity, sender, queue priority and disposal using managed stand-ins. |

The optional `HillCrew.view.v1` channel shares one HillNet envelope between up to ten observations for one recipient, within the existing 256-byte binary limit. Poses, steps, active lamp aim and engine readbacks keep their original sequence numbers. An ordinary action flushes earlier observations immediately. A pose or the first network tick after 100 ms flushes remaining observations. Both original channels remain available when the peer lacks the optional channel. A session change clears pending data.

The rate fixture runs one and three simultaneous walkers, five footsteps per second apiece, with two engine readings per vehicle per second. It checks exact delivery and grouping using the managed adapter. Actual time to reach the other game still needs a signed run. Match repeated step IDs across field samples by subtracting `effects.ms - effects.step.ms` from `atMs` on each side. Compare their receipt times alongside the actual local and remote hips. The linked outage tests split mixed frames only during fault injection so every logical pose is still exposed to independent loss.

## Transport

Register `HillNetTransport.TryCreate(Func<object> runner, Action<string> log)` as `INetworkTransport` before starting the modules. The host coordinates framework ticking, runner lifetime, roster updates, reset and disposal. Solo play retains local validation without a transport. Both online peers need the same build. Packet version 7 adds the destination truck, socket and local position for vehicle-to-vehicle attachments. It retains separate winch selections and hand clips. A version 6 handshake triggers a mismatch before the players can share controls. The connection challenge establishes a session generation. The runner callback identifies the sender.

Crew IDs use positive `PlayerRef.RawEncoded` or checked `PlayerId + 1`. Discovery uses the framework's original `PlayerId`. The adapter checks host `PlayerHas` and guest `HostHas` where available. Commands take priority over the 10 Hz pose channel. The underlying Joof transport may use one reliable stream.
