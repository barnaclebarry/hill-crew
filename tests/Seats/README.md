# Passenger seats and camera

Run `pwsh -NoProfile -File ./tests/Seats/Test-Seats.ps1` from this checkout. It builds the V1 contract, the shared bus and seat sources against .NET 6, using only local dependencies. No loader, game files or network are needed.

## Fixture

The test creates two independent CrewBus instances with separate camera and input stacks. It injects the host decisions and state snapshots by hand. The network suite tests the actual authority rules separately.

The seat tests use stand-in projections. The host suite repeats convoy trips with reversed drivers. No production game DLLs or player data were used.

| Run | Evidence | Result |
|---|---|---|
| Synthetic trip 1 and 2 | P2 leaves T2. P1 denies the first request and approves the next. Both peers see seat 1 in T1 at 50, 250 and 1,000 metres separation. A blocked exit keeps P2 seated. P2 leaves at the destination and recovers T2. | PASS |
| Local stack | Four original brake states, a second map above ours, failed capture or retarget, cleanup errors, repeated states, disconnect, vehicle replacement, reset, and unload | PASS |
| Door and prompt | Rotated truck, moving truck, occupied seat, own driver door, stale and replayed prompts, winch approval | PASS |
| Synthetic Unity projections | Chase target, walking anchor disposal, exact opaque map token, inactive map, lost original target, brake readback and replacement under the same ID | PASS |
| Real cameras, wheel and controller, doors, visibility, terrain and collision | Requires two independent development setups | UNRUN |

## Integration

- Bind one `HillCrew.Seats.SeatModule` per peer. Track each vehicle before its `TruckView`. The module detects Unity at bind time. An optional `ISeatPort` service overrides the default camera, map and brake adapter. An optional `ISeatVisual` service overrides its local interpolated position and rotation. The offline fixture can use synthetic `TruckView` positions and zero angles.
- `SuppressDriving` is true for the local walker or rider. Filter local driving input including wheel axes there. The driver of the passenger's occupied truck keeps independent input. The seat code never transfers vehicle authority.
- The walking module owns Exit, ExitCheck and ReturnHome. The seat module uses `CameraTarget` on foot and emits `SeatPose` for occupied seats. Its `CanExit` reflects the latest walking check for the local occupied seat. An exit check cannot grant a transition.
- Board chooses a free door within 2 m on a truck moving at most 0.5 m/s. A walker can enter their own truck through its driver door. For the short camera probe the adjacent driver may also ask for the passenger seat while both vehicles are parked. Only a new approved state updates controls. `Prompt` exposes board, winch, clip and portable-anchor invitations to the HUD. Approve or Deny addresses the original ID. The network module decides which operations require confirmation.
- Call `ForgetTruck` on a confirmed despawn. A tracked truck removed via `CrewBus.Forget` is also detected on the following frame. Reset while the old vehicle and camera are still resolvable. The brake restore must target the exact old generation.
- The standard two-seat profile uses provisional offsets in metres. Verify the right passenger door, hip position and left driver door for the chosen model in isolation. There is no evidence for additional passenger seats yet.

## Runtime assumptions to verify

The adapter uses the `Host.Live` reflection helper. It expects static `GameInput.PushMap(UIWithCameraZoomAndOrbit, 0)`, a matching `PopMap` with the exact returned token type, and checks `IsMapActive` when available. It reads the active camera's `parent` before calling `Debug_OverrideVehicleToTrack(Transform)`. Verify that the updater can track the temporary unparented walking target, and that its original parent is sufficient to restore the chase behaviour. Confirm the vehicle root matches the rendered truck's transform.

The local `VehicleInput` must expose a writable `handbrakeState` and acknowledge `EngageExternalHandbrake` immediately. During a trip the adapter checks the original truck and brake at 250 ms intervals. If the brake releases it tries to park the same home truck again. Menus can cover the orbit map without pushing another one. A destroyed ride target, refused brake or failed map activation triggers local cleanup and one return-home request. Verify that the orbit map blocks both wheel and controller inputs, that external parking holds through menus, and that writing the previous brake enum restores stock behaviour. Synthetic projections exercise the expected calls only. An isolated reference snapshot and live session are still required.

## Isolated distance check

1. Use matching builds on two separate development setups with isolated saves and cloud state. Record plugin revision, game build, truck model, starting brake state, camera, maps, baseline throttle and wheel behaviour. Do not change a personal installation.
2. Park T2 alongside T1. Try a denial, then approve P2 for T1 seat 1. Observe P2's camera and map. Hold throttle and turn the wheel on P2. T2 must stay parked and P1 alone must steer T1. Orbit and zoom separately on both peers.
3. Stop when the passenger log first reports each separation of 50 m, 250 m and 1 km. Use the reported distance from T2, independent of road length. Record T1 visibility, seat alignment, terrain rendering, ground collision and the ability to exit and reboard at each stop. Stop extending the route if streaming fails. Keep that failure in the results.
4. At the last verified stop, force an obstructed exit, then use solid clear ground. Check the walking view at the destination. Recover T2, verify its original chase target, steering, throttle and brake. Check menus still operate. Repeat the trip and record driver departure, passenger departure, garage change and scene reset separately.
5. Attach build, roles, elapsed time, distance, result and log or clip for each isolated attempt. Exclude room codes and account information. Leave the live row UNRUN until observed.
