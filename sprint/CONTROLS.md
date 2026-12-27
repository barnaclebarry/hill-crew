# Hill Crew 0.4.0 proposal
## First-person walking, hood view and direct controls

**Status** — Implementation checklist prepared for review. The released version is [0.3.0, build 31.1](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/v0.3.0-build.31.1). This plan was checked against [master at 03d4b9b](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/03d4b9b568a347b89387cde720bdcff187b67151) and Steam build `27598189`. The controls below are proposed defaults. Current players still use the [0.3.0 controls](https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/03d4b9b568a347b89387cde720bdcff187b67151/QUICKSTART.md).

**First playable test** — Start on the hood, park and tap E. The camera should land at eye height facing a predictable direction. Look around, strafe, back up, sprint and jump. Tap V to pull back, scroll out and change direction without the view whipping around. Take a hook, work a friend's line, ride in their truck and return to yours. Neither player accepts a permission prompt.

## 1. Agree on the controls

| Input | On foot | Seated |
|---|---|---|
| E | Use the one highlighted target. Take a hook, clip a valid point, confirm placement, board a free passenger seat or get back behind your own wheel. | Get out when stopped and the door is clear. Show why a blocked exit failed. |
| Hold Q | Open the radial. Winch selects a socket and attachment point. Tools places an equipped portable anchor. | Keep the game's normal radial actions and selection controls. |
| WASD, Shift, Space | Move relative to the view. Hold Shift to sprint. Press Space to jump. | Preserve driving, brake and other game bindings. |
| V | Switch between first person and third-person follow. | Switch between hood and exterior orbit on the occupied vehicle. |
| Mouse | Look in first person. In third person, left-drag to look around, right-drag to steer facing and scroll to zoom. | From hood view, turn toward your side to look along the truck or down at the ground beside your wheels. No extra key or view change. |
| R / F, proposed | While operating a connected winch, hold to reel in or feed out. Release to hold. Test for stock conflicts before locking these in. | Keep the game's winch controls. |
| Q menu or cancel | Offer an explicit detach action. Cancel a pending selection or put down a loose hook. Preserve the normal menu cancel input. | Cancel the current menu without getting out. |

Preserve remapping, F9 help and emergency return. The keyboard layout should be playable without Ctrl chords for the ordinary trip. Use E and Q as requested. V, R/F, mouse gestures and the version number are proposed choices. Enter first person on each exit and hood on each boarding by default. Keep the last third-person zoom distance for an explicit toggle back.

## 2. Ship the changes in this order

### A. Make one press mean one thing

- [ ] Record which driving, passenger, walking and UI actions actually fire for E, Q, V, Shift, Space, R, F and the mouse. Check remaps, stock Interact, chat, Tools, photo mode, the handbrake and the existing feedback shortcut. Keep the native result when no mod action is offered.
- [ ] Implement a single **Use** binding in the host. The current router enforces unique base keys. Assigning E to five existing actions would fail. Resolve one action, display that action and validate that exact truck, socket, seat or point again when pressed.
- [ ] Give open native UI first claim on input, then a carried hook, then the visible aimed door or socket. Rank by what the player is looking at, then reach. If the target disappears, stop and refresh the prompt. Never silently use the neighboring truck. A held E cannot exit and immediately reboard.
- [ ] Use a small reticle and a single contextual prompt such as **E · Take front hook** or **E · Ride with friend**. Keep control lists behind F9. Release a held lever, suppress accidental clicks and wait for fresh presses when a menu opens, a window changes or a seat transition finishes.

### B. Fix the camera before tuning movement

- [ ] Record the current reverse and strafe swing as the first failing case. `UnityFootPort.ReadAxes` currently reads the main camera yaw, `FootMotor` rotates toward movement and `WalkerModule` passes that yaw back to the chase target through `UnitySeatPort`. This is a likely feedback loop. Confirm with a trace of input, view yaw, body yaw and the actual rendered camera.
- [ ] Give the local camera its own yaw, pitch and desired distance. Movement can follow the view while strafing and backpedaling leave the view alone. Reuse one active camera owner. Restore the captured camera, cursor, field of view, input maps and brake on reset, failure, map change and unload.
- [ ] In first person, anchor at stable eye height, keep the horizon level, hide parts of the local avatar that intersect the lens, and keep the remote human and real hook visible. Aim from the center of the view. Avoid head bob, forced tilt and speed-based changes to field of view by default.
- [ ] In third person, follow the character's position smoothly. Orbit around an upper-body pivot. Keep mouse movement responsive and frame-rate independent. Clamp pitch, shorten the camera arm before terrain, walls, trees or trucks block the view, and ease it back to the selected distance when clear. No forced swivel on direction changes. Prevent scroll input from zooming behind menus.
- [ ] Use the game's native hood and orbit modes. The installed bindings expose `VehicleCameraView.Hood`, `Orbit`, `VehicleCameraController.HasView`, `TrySelect`, `SelectedView` and `LiveView`. Verify signatures and real transitions before wiring them. Select once on entry. Respect manual toggles, temporary orbit for a menu and return from that menu.
- [ ] In the passenger seat track the truck being ridden, using its verified hood anchor on the passenger's client. Check whether stock mounting supports a borrowed vehicle. Where the controller only supports a local driver, use a local view anchored to the occupied truck. If the model has no valid hood anchor, fall back to stable exterior view and report that model. Never change the driver's camera.
- [ ] **Look along the truck and down at the ground from either seat.** Keep the normal forward hood view. Turning outward should let the driver look back along the driver's side and the passenger look back along the passenger's side. Looking steeply down should reveal the ground immediately beside the door and tire so either player can judge wheel placement on a rock or trail edge. Hold the view steady while inspecting terrain, even while moving slowly. Ease back to the original hood position as the player looks forward. Each player looks independently without steering, pressing another key or switching to third person.
- [ ] Check the stock `VehicleCameraAnchor.GetLookDownOffset`, `maxLookYaw` and `maxLookPitchDown` on the occupied vehicle first. If the body blocks the sightline, smoothly shift the local camera toward the outside edge of that seat using the truck's actual dimensions. Limit travel near walls, trees and terrain. Keep the vehicle in frame as a reference, avoid clipping through bodywork or obstacles, and clear the offset when leaving the seat or changing views.

### C. Walk, sprint and jump

- [ ] Use the existing Unity character capsule and ground checks. The current speeds are 2.15 m/s walking and 4.25 m/s jogging. Tune a distinct sprint against real trucks, doors and short approach distances. Normalize diagonals and keep stopping precise enough to select a hook.
- [ ] Add a grounded jump, a short input buffer, a small grace window at ledges, limited air control, overhead clearance, wall sliding and reliable slope landings. A held Space cannot auto-hop. A legitimate jump must not trigger the current half-second lost-ground recovery. Preserve recovery for genuinely missing terrain.
- [ ] Keep hand and hook positions coherent while moving. Verify jump, landing, carry and seat transitions on both clients. Use existing position replication if it represents the movement correctly. Change the wire version only if new messages or incompatible behavior require it. Keep the camera local.

### D. Bring Q to the walking player

Two paths should end in the same stock cable and vehicle physics.

1. **Carry by hand** — Look at a free hook and tap E. Walk it to a valid tree or registered portable point. Tap E to attach. Keep the physical reach checks and leave room by the trunk.
2. **Select as in the car** — Hold Q on foot and choose Winch. Show the intended truck and its available sockets, then the game's eligible world points. If already carrying a hook, start at point selection for that socket. Choose the point and confirm. Q → Tools opens the native portable-anchor preview, with the game's inventory and placement rules.

- [ ] The observed solo game uses Q as a radial hold. Verify the live route from `RadialMenu.PerformWinchAction` through `StateCarWinchPointSelection` and `StateWorldWinchPointSelection`. The ordinary radial is bound to a local vehicle. Prove the intended truck remains selected when the operator works a friend's line.
- [ ] The current walking request requires a carried hook and checks proximity to the walker. Do not apply that hand-reach limit to a native in-car-style selection at cable range. Keep the physical route intact. Give the picker its own validated request when necessary. Verify the socket, truck generation, eligible endpoint, obstruction, range and cable state on the responsible peer.
- [ ] Prefer the game UI directly. If its screen is driver-only, adapt the verified native choices to an on-foot selector. Leave selection validation, charges, object creation, attachment, tension, truck motion and detachment to the game. Test a valid point beyond hand reach and reject a point beyond native cable range.
- [ ] Confirm attachment from the actual endpoint and cable readback on both clients. A menu close or sent request alone is insufficient. Verify cancel costs nothing, confirm costs exactly one charge, and Q release cannot issue a second action. Never introduce owner approval.

## 3. Run four people in parallel

**One coordinator and three implementation workers.** The [assignment file](controls-wave.json) supplies the three independent worktrees to the existing [team runner](https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/master/tools/Team/Wave.ps1). The coordinator works in the main checkout. Each worker owns their tests and observations. A worktree alone does not count as an active worker.

| Owner | First checkpoint | Second checkpoint | During a real-game run |
|---|---|---|---|
| Controls and integration | Observe stock controls and camera transitions. Define local view events and a single immutable interaction target. Wire E, prompt and native input precedence. | Integrate one verified change at a time. Handle the shared interface, host and network checks, settings upgrade and live runner. | Operate the sole signed-in session and prepare the protected PR. |
| Camera | Reproduce yaw feedback in a deterministic test. Add eye view, native hood entry and V. | Finish orbit, occlusion, zoom and independent side and downward views from both front seats. | Compare rendered frames and camera traces from both seats, reduce failures and test timing variants. |
| Movement | Implement responsive movement and the grounded jump state. | Verify collision, remote poses, local head visibility and hook handling. | Replay fall and jump boundaries. Test clean and upgraded settings in isolated folders. |
| Q and winch | Identify the correct socket and native world points on the local and borrowed truck. | Connect Q and Tools to stock actions. Handle cancellation, remote validation and cable readback. | Replay stale targets, out-of-range choices, duplicate confirmations and both driver roles. |

**Kickoff after approval.** Refresh protected `origin/master`. Reconcile any change since `03d4b9b`. Keep the reviewed plan and assignment file together in `sprint/` on the integration topic. Start the wave from the clean pinned base before changing that checkout. Use the local assignment file for initialization. Record reviewed pins, failed tests and remaining cases in the same PR.

1. All four start together. While the coordinator observes the game, workers build independent tests against the current API and define small adapters. Only the coordinator edits shared definitions and wire formats. Agree immediately on the local view state, chosen interaction target, input ownership and readback fields. Camera and movement exchange look heading and first-person visibility through this boundary.
2. Prioritize one playable loop. Spawn on the hood, exit with E, walk in first person, reverse without a camera swing, toggle V and board with E. Test it on a frozen revision while work on jumping and Q continues. Do not hold this test for the full release suite.
3. Integrate each small reviewed handoff with its focused suite. Repeat only the failed checkpoint during development. Use the idle worker for trace reduction, config migration, release packaging or an independent review. The expensive desktop run is shared and runs once per reviewed candidate.
4. The coordinator alone opens the signed-in game, merges and publishes. The hosted jobs, clean builds, pure simulations and the isolated Unity lab can run at the same time. The public installer checks for any running game even when targeting a test directory. Run that check on this PC only after the game windows close.

## 4. What earns a pass

These are proposed acceptance tests for the next build. The previous [0.3.0 results](https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/03d4b9b568a347b89387cde720bdcff187b67151/sprint/VERIFICATION.md) are the starting point.

| Case | Fresh game observation | Fast regression from the observation |
|---|---|---|
| Look and follow | Repeat W → S, A → D, diagonals, jump, tight orbit and wall approach. Review the final rendered view for wobble, clipping and zoom. | Replay camera and input samples at 30, 60 and 120 Hz. Initial target of at most 2° unintended yaw in a five-second flat-ground direction-change test with zero look input. No abrupt reversal or lingering zoom after clearing a wall. |
| Seat change | Enter and exit both seat roles, open Q, cancel, toggle V and switch windows. Compare the actual occupied vehicle and live view. | Assert one camera owner, no double toggle, no movement on the inactive client, cursor and FOV restored. |
| Ground visibility from both seats | Park beside a visible rock or tire track. From each seat, look back along the body, down at the ground beside the near tire, then forward again. Record each view. Repeat while crawling on a slope and near a wall. Verify one player can look down while the other looks forward. | Replay both seat positions and camera angles. Check the correct side, a clear line to the ground when unobstructed, no wall penetration, no forced recentering during inspection and a smooth return to the original hood position. Confirm no steering or other-player camera change. |
| Contextual E | Stand between a door and hook, near two trucks and at a blocked exit. Hold E through transitions. | One press dispatches at most once to the target shown. Lost targets cancel. Check menu, remap and focus edges. |
| Movement | Sprint on flat ground, jump a small obstacle, hit a low ceiling, land on a slope, then carry a hook. Watch both clients. | Replay timing variations, dropped poses, ledges and missing floor. Check a single takeoff, no wall crossing or false return home, stable landing and both players in agreement. |
| Q and physical hook | Compare the stock solo menu, walking pickup and on-foot picker with each player driving. Verify two trees, a portable point, occupied equipment, invalid terrain, cancellation and a removed target. | Compare socket and target identities, native validity, one inventory charge, cable shortening under tension above parked drift, payout, neutral and sustained detach. |
| Package | Test a fresh install, an upgrade from 0.3.0 and another run of Latest. Repeat with existing loader, optional unrelated mod and custom controls. | Check package hashes, version, runtime key migration, preserved files and backup behavior. A previous default key map must pick up E/Q even when the installer retains the old JSON. |

Keep the first divergent frame and a short trace around it. Remove local paths and identifiers. Pair a passing example with a near miss in the owning test suite. Separate recorded replays, synthetic tests and fresh live observations. A camera can pass numerical checks and still feel bad. Review short in-game clips at normal speed before accepting camera tuning.

## 5. Publish the friend build

- [ ] Upgrade the exact old default control layout in memory. Respect intentional custom bindings, show conflicts in F9, and avoid duplicate stock actions. Preserve unrelated mods, Wheel Tuning files, the ordinary Steam copy during development and existing save profiles. Use a separate test installation and backed-up disposable profile.
- [ ] Run the existing focused suites and extend the signed-in route to cover the new defaults through actual Unity inputs. The existing `./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json` gates today's cabin and four loaded recoveries. Add the new cases before treating it as evidence for this release. Run the window-switch check and both focused-walker assignments. Verify restoration after every run.
- [ ] Branch from master, then use the protected PR, both regression jobs, immutable development prerelease and a matching clean build. Confirm the master tree and player DLL match the tested version. Keep the player package separate from the two-window developer launcher.
- [ ] Publish through the existing [GitHub Releases](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases) workflow. Match the installer, Windows ZIP, source ZIP, build record, quick start and checksums to the verified master build. Confirm Latest points to this version. Pin the tested master to the local desktop launcher and retest both windows.
- [ ] Verify an anonymous download from [Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd). With the game closed, double-click to install or update. Check missing MelonLoader and the compatible Windows multiplayer framework, then rerun to prove it is safe to update again. Clearly identify incompatible dependencies and the install folder. No personal GitHub token or source checkout for the friend.
- [ ] Confirm the final friend test independently. On two licensed PCs, use matching releases, join a private Steam session, verify the Host and Guest in F9, walk, board, switch views and complete a loaded recovery with each driver. Record this as unverified until two actual PCs complete it. If rollback is needed, both players restore the same previous build using the pinned ZIP or backup.

The current Latest link serves 0.3.0. It should serve the new controls only after the next verified release. The installer prepares the selected game folder. Starting the game and accepting the normal Steam invitation remain separate steps.
