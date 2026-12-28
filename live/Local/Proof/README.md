# Local controls and recovery checks

Run the offline checks with PowerShell 7.2 or later from the repository root.

```powershell
./live/Local/Proof/Test.ps1
./live/Local/Proof/Test-Route.ps1
./tests/Foot/Test-MotionTrial.ps1
./tests/Foot/Test-CabinWalk.ps1
./tests/Seats/Views/Test-ViewTrial.ps1
./tests/Hooks/PickerTrial.Tests.ps1
./live/Rigging/Test.ps1
```

The fixtures use relative coordinates and synthetic identities. They cover both driver roles, passive stock observations, travel, seat ownership and cable controls. The stock fixture reflects the call order and physical readback on build 27598189 at the Emerald Lake cabin. These tests do not launch the game. A fixture pass only verifies the checks themselves.

On Windows with an existing [private lab cache](../../README.md#isolated-real-unity-player), run `./live/Local/Proof/Test-Bindings.ps1` to inspect the pinned Unity and game assemblies without launching a player. It reports missing signatures and generated methods that throw, including calls forwarded within the same type. The side-view collision checks use the seven-argument `SphereCastNonAlloc`. The corresponding `SphereCastAll` overload throws on build 27598189. A metadata pass still needs a runtime check.

## Recovery routes

Use the [prepared local setup](../README.md#first-setup-for-a-developer) on a free, authorized desktop. Run one private pair at a time. The default joint release command in the [local guide](../README.md) runs the 16 sessions in sequence while offline checks and the isolated pair run against the same checkout. The shorter commands below isolate a failure.

```powershell
./live/Local/Start.ps1 -Controls -Trial Picker -Driver Host -Standing
./live/Local/Start.ps1 -Rescue -Driver Host -DirectUse -Standing -Until Drive
./live/Local/Start.ps1 -Rescue -Driver Guest -DirectUse -Until Drive
./live/Local/Start.ps1 -Tow -Driver Host -Baseline
./live/Local/Start.ps1 -Tow -Driver Guest -Hand
./live/Local/Start.ps1 -Tow -Driver Guest
./live/Local/Start.ps1 -Traverse -Driver Guest -DistanceM 65 -MotorRange
./live/Local/Start.ps1 -Traverse -Driver Host -DistanceM 65 -Climb
./live/Local/Start.ps1 -Traverse -Driver Host -DistanceM 250
./live/Local/Start.ps1 -Traverse -Driver Guest -DistanceM 1000 -ParkAtBank
```

- **Standing tree** requires a selected terrain point outside the stump set. Compare the point with the independent native survey and both cable endpoints. The physical E case must match its exact label, ring and measured hand reach at both ticks. The combined run uses the Host truck for a standing tree and the Guest truck for a stump. A trunk and ground can belong to the same TerrainCollider. A nearby hit by itself is insufficient.
- **Tow** uses parked starter trucks with the other player on foot. Swap Host and Guest for the opposite direction. Baseline observes stock seated selection. The carried route aims E at a near and a far socket, checks a guide circle while out of reach and then checks the actual cable under load. The seated driver switches to the stock exterior camera while the operator stays in first person. Without either option the operator uses Q. Compare each truck's native reel and payout against its idle movement. An observation of the seated menu cannot count for either walking route.
- **Hands** samples contact, cable endpoints, draw, button travel and stow on the operator's first-person view. A physical carry must have a visible hook. The loose line must disappear as soon as the source truck reports an attachment, even when the crew message is late. IN and OUT must each coincide with actual cable motion. X needs the visible paddle plus rear trigger. An empty hand can straddle the change from the Q wheel to the stock Tools screen. The checker requires the radial menu, stock action, Plant press and release, and following paused Tools sample for that same player and truck. The transition contributes no equipment samples. The older trigger-only reader is for historical comparisons. Full also records boot, wrist and skin movement on all four phases. Keep the images private and inspect the settled captures.
- **Traversal** sends movement through game-local controls. It samples both peers, terrain contact, stationary drift and the reason for return. Use 50, 65, 250 or 1000 metres. For the optional kilometre trip use a clean Git checkout, keep `-Driver Guest` and leave the Guest window in front. `-ParkAtBank` parks the Host with five reverse inputs before E. The test measures horizontal separation from that parked truck, checks both clients, then requires a walk back to within 1.8 m of the exit before Ctrl+Home. This command runs separately from the 65 m checks in `Test-Candidate.ps1`. See [the route and offline checks](../../../tests/Foot/README.md). The motor exercise shares one Unity keyboard with movement during a 65 m route. R and T transitions each have a frame to themselves because a second queued movement change can restore the previous whole keyboard state. Verify key-up on the device before accepting the next command. Hold R outbound, try T while stopped outside the radius, hold R on the way back, then release and press again. Require both native drums to stop before key-up and stay stopped until a fresh press.
- **Climb** surveys loaded surfaces within the specified radius. A valid result needs a supported ascent, measured over-height rejection, a safe return, and a driven comparison truck stalled on that line. A blocked approach, a vehicle that crests the bank or a missing peer invalidates the trial. For a standalone check, add `-HookClimb` for a second ascent carrying the stopped truck’s hook. The full release suite requires both ascents. This check leaves the stock line length unchanged.

Use `./tools/Parallel/Read-Field.ps1 -Controls -Recovery -Json` to summarize a combined candidate. The reader exposes fixed checkpoints and measurements. The original logs stay in the lab.

## Controls on Emerald Lake

Use the [Windows launcher setup](../README.md#first-setup-for-a-developer) and a clean, reviewed checkout. Reserve the desktop for the authorized session, close the ordinary game and confirm the disposable Player5 profile. Leave the keyboard and mouse free. The scripted route queues input on each private Unity instance. Manual play has no command reader.

The four sessions below make up the Controls portion of `./tools/Test-Candidate.ps1 -RunLab -RunControls -Json`. The candidate first includes the `-Exercise` cabin route. Add `-RunRescue` for the four separate recovery sessions. The joint release command enables `-DirectUse` for both Drive rows. Those runs record one E pickup and one physical E tree clip with separate aim traces, truck and hook identities and increasing ticks. The Anchor and focused runs retain the older shortcuts. Use the individual commands to investigate one case at a time.

```powershell
./live/Local/Start.ps1 -Controls -Driver Host  -Trial Full
./live/Local/Start.ps1 -Controls -Driver Guest -Trial Full
./live/Local/Start.ps1 -Controls -Driver Host  -Trial Picker -Own -Portable
./live/Local/Start.ps1 -Controls -Driver Guest -Trial Picker -Own -Portable
```

`-Driver` names the player who stays seated. The other player walks. Full uses the seated driver's front winch and a tree. With `-Own -Portable`, the walker uses their own rear winch and places a portable anchor through the stock Tools interface. Each run must finish with both players back in their original trucks.

The portable Q and Anchor trials first walk the operator behind the selected truck. The test projects a ground point behind its rear socket into the native placement camera, moves the game's bound Unity pointer and waits for a stable stock preview. The game evaluates the terrain, handles the inventory charge and creates the networked anchor. The test fails if the preview, object or endpoint disagrees. The pointer input and inventory selection are scripted, so a physical mouse still needs a separate playtest.

| Trial | Required observations |
| --- | --- |
| `Walk` | Start in hood view, toggle the exterior view, then exit with E. Verify the walker's first-person view, walk, sprint, jump and landing. The other player must see the movement and jump. Switch to follow view and move in all four directions over at least five seconds with no mouse turn. Camera yaw drift must stay within 2 degrees. |
| `Cabin` | Aim at the walker's driver door, a physical hook on the other truck and its passenger door. Verify the displayed E action before each use, cancel pickup, board, switch views, check both seats and exit. |
| `Picker` | Use Q to select the socket and point, cancel without changing stock or cable state, reopen and confirm with E. Match the attachment in both games beyond hand reach. Require a loaded R pull, T payout, release to neutral and sustained detach. The portable route also checks cancellation, one charge and exhausted stock. |
| `Full` | Complete Walk, Cabin and Picker in one pair. Walk or Cabin alone isolates a failure without earning Full coverage. |

**Seat sightlines.** The driver uses the native Hood setting. The passenger borrows the occupied truck's hood anchor while the passenger's own native controller stays on Orbit. On the same parked truck, the driver looks along the left side and down at the ground by the door while the passenger holds a forward view. Both return forward and swap the inspection role for the right side. Require a clear lens, the correct terrain hit, no steering input and overlapping forward and ground samples. The [Engine rehearsal](../../Duo/README.md#camera-rehearsal) covers a fixed wall and a banked turn with synthetic motion. The signed-in route selects `Parked`. A field claim for `Slope` or `Wall` needs fresh observations in that setting.

### What to look for on a recovery

After either walking tree clip, both players must agree the truck is stationary and attached. The walker takes short steps away from the cable and bumper when needed. The `cleared` checkpoint requires both players to see at least 0.80 m from the cable line and 3.05 m from the truck center on the same side of the line. These are test positions for the cabin trucks. Players can choose where to stand. Recovering home or losing the attachment during a stroke fails the exercise.

When Guest uses Guest's own winch, key release stops the local motor before the host confirmation arrives. Check the accepted request and stop sequences, the local and host motor readings and the return confirmation separately. The first release starts the local timer. A later confirmation cannot reset it. Each motor must settle within 400 ms of its own stop. The loaded trials also reject an expired-command warning on a successful pull. See the [picker fixtures](../../../tests/Hooks/PickerTrial.Tests.ps1) for matching and mismatched sequences.

For quick reproduction without starting Steam, the [walking fixtures](../../../tests/Foot/Test-Controls.ps1) replay relative timing, travel and jump height from a real two-window approach. The [seat fixtures](../../../tests/Seats/Views/MountTests.cs) cover the measured five-degree hood tilt. Keep only reduced measurements and synthetic identities in the tests. Repeat the affected live route after the fix, then run the full candidate on a frozen build.

## Signed-in Windows exercise

Use the prepared private local game copies and disposable cabin profile. The launcher checks the build, isolates the run and restores its test settings on cleanup. Keep the keyboard free while an exercise is active. Ordinary manual play does not send exercise keys.

| Command from repository root | Evidence |
| --- | --- |
| `./live/Local/Start.ps1 -Survey` | Parked co-op vehicles, native socket points, reachable trees, terrain and usable inventory |
| `./live/Local/Start.ps1 -Stock` | Solo stock game with Hill Crew disabled. Ordinary winch menu, tree, reel, payout, detach and tools UI |
| `./live/Local/Start.ps1 -Stock -ToolsOnly` | Solo tools UI before moving the vehicle, followed by the rear socket and the placed anchor under load |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Clip` | Guest exits and takes the parked Host truck's hook to a surveyed tree. Both games must read the same stock attachment |
| `./live/Local/Start.ps1 -Rescue -Driver Host -DirectUse -Until Drive` | Aim the walking Guest's camera at the Host truck's front hook and then the surveyed tree. Verify two fresh matching E offers before each press, use R/T/X, check both native cable endpoints under load and finish the passenger ride. Stop at Clip or Pull to diagnose a shorter section. |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Pull` | Adds a stationary control, loaded reel, release, payout and sustained physical detach |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Drive` | Adds direct passenger boarding, travel with the driver, exit and return to the operator's own truck |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable` | Walking tool shortcut, cancel, place and repeat with no available items left |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Anchor` | Aims the Unity pointer behind the other truck and waits for two stable in-range previews. Adds a loaded pull from the rear socket to that same registered object |
| `./live/Local/Start.ps1 -Exercise` | Cabin route including direct boarding and driving with both vehicle owners |

Set `-Driver Guest` to reverse roles. Run the two foreground checks separately from the candidate. For `./live/Local/Start.ps1 -FocusCheck`, select Guest and then Host as prompted. Wait for each player's plain E exit and Ctrl+Home return before switching. The cabin exercise also tests Ctrl+E. For `./live/Local/Start.ps1 -Rescue -Driver Host -Until Pull -FocusedWalker`, select Guest at the prompt and keep it focused throughout. The driver must report the background map and relay cable controls while its local controls stay paused. A physical keyboard or controller needs a separate playtest.

In a focused, unpaused sample, compare `nativeTopMap` and `orbitMapActive` with `inputMap`. The first two read the game's current map stack and walking camera state. `inputMap` records the earlier input poll and can still say `Driving` on the tick that E changes seats. Inspect the next observation and the whole pull before drawing conclusions. An empty native map or a missing flag is inconclusive. The paused client uses `maps`, `underlyingMap` and `drivingMapActive` instead.

## Reading the evidence

When checking a loose line, compare the drawn cable with the straight segment from socket to swivel. The [observer](HandsTrial.cs) reads all 13 world positions from Unity’s line renderer. Each interior point is compared to the height interpolated between the two pins at its index. The reported `peakRiseMm` is the largest upward error in the walking player’s samples, including offscreen carries. The [scorer](HandsTrial.ps1) allows 2 mm for numerical error and checks sag and both pins separately. A short loop over the tailgate can otherwise pass every endpoint check. Use `./tests/Runtime/Test-Hands.ps1` to replay the failure shape. Historic trigger-only traces have no measured rise and cannot qualify for release.

Each folder under `%LOCALAPPDATA%\HillCrew\Field\27598189\runs` is private. For a Controls failure, check `controls-error.json` and any `picker-*-divergence.json` first. In a supervised Controls run, the reader may save one private `*.picker.*.png` for each Q page. Inspect the selected item, crosshair and prompt against the terrain. For visual review, match each role's `*.view.*.png` to the same capture's `.ndjson` trace. Check the view, UI prompts and any clipping in the image. The automated reader checks PNG completeness and measured poses. When a walker is in the seated driver's view, look for the optional `*.hands.PartnerHook.png` and `*.hands.PartnerRemote.png` and compare `people[].gear` with the operator's `hands` samples. These use different cameras and hand poses. Check the hand and swivel on each client separately. A missing observer sample may reflect framing. A screenshot by itself cannot prove the peer held the other view.

Let the launcher close both processes before restoring screen settings and checking the saved inventory. If a window remains open, close it normally and follow the [recovery guide](../README.md#data-boundaries-and-recovery). Check `after.json` and the final `verdict.json` before accepting a result. A missing verdict or a save or mod difference needs investigation. Require `screenSettingsVerified` to be true. Zero writes can be correct when the entire display snapshot was unchanged. Keep the backup. Cleanup leaves raw images, motion and cable samples, coordinates, process IDs and logs on the test PC. Keep them private during review and remove unneeded captures only after resolving the run. Publish only reviewed summaries. One-PC loopback leaves online and two-PC play untested.

For stock comparisons use the folder name of a completed solo run as `$solo`. An optional `$walk` names a completed Portable or Anchor run. The following command rechecks the solo trace, compares the walking tools sequence with the same checks and prints a summary without positions, identities or raw game logs.

```powershell
./live/Local/Proof/Read-Stock.ps1 -Run $solo -WalkingRun $walk
```

`RECORDED` means the stored observations passed the offline comparisons. The command never changes a verdict or starts a game. The first mismatch stops the comparison. A failed paired exercise also records the failing stage and pair in `divergence.json`.

The cabin profile starts with one usable and one equipped portable anchor. Cancel must preserve both counts and create no object. Confirm must use the same item once, create one registered object at the candidate and leave the equipped count at one. A disabled repeat with zero available is the exhausted inventory case. It leaves replacement untested.

The tree endpoint is a fixed world point. For portable pulls the stock system stores a local point on a registered rigidbody. The checks require that body to remain kinematic and still, and its world projection to match the selected target. The server must move the dynamic truck toward the endpoint under tension, with zero throttle and no slip. The tests distinguish an isolated stall during a pull from sustained failure to move or return to neutral. Loopback evidence cannot establish online behavior.

## Optional invalid ground exercise

```powershell
./live/Local/Start.ps1 -Stock -InvalidGround
./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable -InvalidGround
```

These are separate refusal runs. The observer follows the same Unity pointer and submit bindings in both games. Keep the keyboard and mouse free. The stock checks must reject the same in-view hit on at least three recent frames before the exercise can press Submit. A refusal requires one stock confirmation, the placement preview still open and no charges or objects before and after Cancel. Both runs cancel and report `UNRUN` if no invalid hit can be confirmed. No game validator is invoked by the observer.

Use `Read-Stock.ps1` with the two refusal run names to compare recorded outcomes. For an obstructed point, the stock UI keeps the cursor hit and clears the placement candidate. The comparison requires the native clearance check to fail at that hit before Submit and again during the attempted action. It checks the item, operator, cost, object registry and return to gameplay separately on each run.
