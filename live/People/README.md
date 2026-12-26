# People checks for the live lab

`HillCrew.Lab.PeopleCheck` observes one local `GameSession` from the separate lab assembly. Bind after the production modules have subscribed to that session's bus. Call `Tick` after the game session processes its frame, and dispose at teardown. A fresh instance is required for each new session. The checker subscribes, reads and reports only. It never sends an input or intent.

## Offline regression

From the repository root with the prepared .NET 6 SDK, run

```powershell
pwsh -NoProfile -File ./live/People/Test.ps1
```

The command builds HillCrew.Core and the checker separately using the local SDK and empty package sources. All build products and logs go under `artifacts/people/`. It prefers the shared `live/Contract/ILiveCheck.cs`. In a standalone topic checkout the script writes the agreed interface to the ignored artifact directory.

The fixture runs the real session, authority, walker, rig, seat and input code with synthetic trucks, flat ground and two in-memory transports. It checks local walking, both forms of return, denial followed by approval, passenger motion, suppression, dismount, reset and unsubscribe. Negative cases include unsolicited state, a stale epoch, repeated polling, idle and periodic exit checks, a teleport, a displaced seat, samples from before boarding, conflicting hand evidence and submission after an unsafe exit. The last two deliberately generate failure reports in `results.log`. The test requires those reports.

## Report schema

Each event is `(check ID, passed, detail)`. IDs are stable ASCII strings. Details are fixed English phrases of at most 160 characters. The checker never forwards arbitrary game text, session identifiers, player IDs or coordinates. It reports a milestone once per session. A later contradiction may downgrade a pass once. Missing evidence leaves the check **UNRUN**.

A local transition needs an observed button press, matching intent, accepted decision in this epoch and a changed authoritative state for the same home truck. State may arrive before the matching decision. The action expires after 12 seconds. On late bind the checker reads only Hill Crew's cached `GameSession.self` field to establish the initial state. That snapshot cannot prove a completed action. The checker evaluates fresh truck views, poses and hands together using the bus clock. Seated evidence must match the truck generation, correct driver or passenger slot, rotated seat offset, visible rig pelvis and hand.

| Check ID | Evidence |
|---|---|
| `people-exit` | Driver exits after a matching safe check. The walker appears near the accepted ground with driving gated. |
| `people-avatar-hand` | The local visible walking rig has at least 20 pieces. Its pelvis matches the feet and its hand matches the current hand event within 2 cm. Three contradictory samples fail the check. |
| `people-walk` | At least 2 m horizontal displacement over five moving steps and 400 ms. Invalid speeds, long gaps and jumps reset progress. |
| `people-return` | Boarding the original driver door restores the occupied driver seat and releases the driving gate. |
| `people-driver-decline` | Driver sees a board prompt and sends the matching denial. Authority acknowledges it and the requester remains outside that passenger seat for the 350 ms observation window. |
| `people-driver-approve` | Driver sees the matching approval acknowledged and the original request granted. Both seated rigs are present in the requested truck. |
| `people-board` | Rider occupies seat 1 on a different truck. The original truck is parked and the local driving gate is active. |
| `people-passenger-suppression` | The driving gate stays active with a parked home truck and at least three fresh input callbacks after boarding. Releasing the gate while riding fails the check. |
| `people-passenger-follow` | A matching seated rig and passenger seat follow the target truck over at least 5 m, five moving frames and 400 ms. Discontinuities reset progress. |
| `people-blocked-exit` | An explicit exit press receives an unsafe check. No exit intent follows and the same visible seat remains occupied after 350 ms. Submitting the unsafe exit or entering the walker state after that check fails. |
| `people-dismount` | Passenger exits through a matching safe check and appears on foot beside the occupied truck. |
| `people-recover` | Explicit recovery returns the player to the original visible driver seat with driving enabled. |
| `people-reset` | A new epoch clears a previously visible away rig, open prompt and driving gate. Requires the observer to receive Reset before disposal. |

## Isolated playtest

Use the coordinator's isolated setups, matching builds and a private session. Collect each peer's report separately. These are the default keys.

1. Park on flat ground. Press **Ctrl+E**, walk straight for more than 2 m and have the other player check avatar and glove visibility. Walk to the original driver door and press **Ctrl+J**. Check steering and camera recovery.
2. Exit again and approach the other truck's passenger door. Request boarding with **Ctrl+J**. The driver declines with **Ctrl+N**, waits one second, then approves the next request with **Ctrl+Y**. Check both seated characters and orbit each camera independently.
3. Drive steadily for 10 m while the passenger's truck stays in view. Verify the actual passenger steering, throttle and wheel have no effect on either truck. Try **Ctrl+E** while the occupied truck is moving slowly above the exit threshold. Stay seated for at least one second.
4. Stop on clear ground, dismount with **Ctrl+E**, then press **Ctrl+Home**. Confirm the original vehicle, camera, parking brake and controls are usable. Repeat the trip with the driver and passenger roles reversed.
5. In a separate attempt end the isolated session while walking or riding. Verify the game removes the rig and restores controls through normal session teardown.

The public rig visibility flag and piece geometry establish the mod's presentation state. Pixel visibility, real controller and wheel behaviour, camera targets, brake restoration, ground collision and terrain streaming still need direct observation. The sample count confirms input callbacks reached the gated path. Only the offline fixture directly examines the filtered synthetic axes. No live result is implied by an offline pass.
