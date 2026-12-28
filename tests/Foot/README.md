# Walking and seated humans

Run `./Build.ps1 -Suite Foot -Jobs 1` from the worktree. The .NET 6 tests use synthetic terrain and a queued ICrew. UnityFixture.cs provides test-only in-memory types for Host.Live. No installed game, loader, save, or mod is used.

## Optional boot measurements

Run `pwsh -NoProfile -File ./tests/Foot/Measure-BootContacts.ps1` for a table or append `-Json`. The report compiles the rig in memory and moves it straight ahead on a synthetic level floor at 2.15 and 5.4 m/s. At each rate it measures the first half second, seconds one through three and the first half second after stopping. Each start includes the last resting pose. Each stop includes the last moving pose.

`Contacts` counts intervals of two or more consecutive samples of the same sole within 0.01 mm of the floor, using the height check in `StrideChecks`. `MaxTravelMm` is the largest horizontal distance from the first sample in an interval. `MaxUpdateMm` is the largest horizontal movement between consecutive samples in an interval. Both take the maximum across both boots. Blank values mean no qualifying contact.

Live movement checks record ankle separation. This optional report estimates sliding from the rig’s sole positions at fixed update rates. It has no pass threshold. The stop phase depends on stride timing. Check the animation in the game after making changes.

## Offline evidence

The suite covers both doors, the rear fallback, missing and uneven support, slope and water limits, capsule clearance, synchronized exits, returning to the home vehicle, menus, gravity, wall slides, walking and sprinting, hook pickup and cancellation, attached-cable confirmation and the exact right-glove target. It samples the stance foot for 100 frames at each of four speeds.

The movement rules below are Hill Crew choices. The ignored layer pair comes from the Unity wall observation in `UnityFixture.cs`. All new timing, terrain, animation and packet variations are synthetic.

| Case | Evidence |
| --- | --- |
| First person, free orbit, steering | Body yaw follows look while strafing or backing up in first person. Free orbit allows facing travel. First person hides the local character’s head and torso section. The glove stays visible and the other player’s character keeps its full rig. |
| 30, 60 and 120 Hz | Holding Space yields one takeoff, roughly 0.87 m above the starting floor. A 100 ms grace period follows a ledge and a 120 ms buffer preserves a press shortly before landing. Tests cover both sides of each window, limited air control, a low ceiling, wall slide, an upward slope beyond a gap and missing terrain. |
| 10 Hz pose replay | The viewer receives either a free or a carrying walker at each frame rate above, with 0, 90 and 240 ms of delay, 35 ms alternating jitter, one lost sample and two consecutive losses. Feet converge after landing. Rendered hand and authoritative hook state agree throughout. |

Remote poses interpolate over 100 ms with no extrapolation. A local floor sample at packet arrival supplies the visual knee tuck. If terrain is unavailable the arm and leg pose can differ, while the received position remains authoritative. A silent peer stops animating after 350 ms and disappears after 3 seconds until fresh data arrives. Seated actors use the current seat transform as soon as it arrives.

The host confirms who carries a hook. Loss or reordering of motion packets must leave that decision intact. The remote animation tests deliver stale poses after pickup, rejection, cancellation and cable readback. The linked tests drop all pose packets at pickup and cancellation with each driver assignment.

The simulated Unity checks exercise keyboard, gamepad, scaled time, heading, ground rays, water volumes, collision queries, CharacterController movement, skinned mesh assembly, material reuse, failure rollback and teardown. Only a local walker owns a controller. Four skinned sections share a rig and palette atlas. No decorative colliders are created. Missing or steep ground can stop the walker or restore their last supported position. A failed controller can request ReturnHome. A deliberate jump can cross a ray gap within the 1.2 m drop limit. When a descending jump catches on an edge, the walker can retreat up to 3 m to supported, clear takeoff ground along a capsule-tested path. Tests block a return through walls or onto occupied, submerged or missing ground. A stuck capsule that cannot retreat retains emergency recovery. A rejected request preserves manual ReturnHome.

## Host integration

- `WalkerModule()` uses UnityFootPort in the plugin. Call `Suspend()` on menus, text entry and focus loss and `Resume()` on return to play. These suppress movement input and new exit requests. The seat module controls driving maps, camera and brakes.
- The host passes look direction through `SetView` and held sprint and jump states through `SetModifiers`. Release held modifiers after a seat transition, menu or focus change before using them again. WASD or the left stick walks at up to 2.15 m/s, Shift or stick click sprints at up to 5.4 m/s, and Space jumps. Carrying caps ground speed at a walk.
- Register `IWalkingInput.ReadAxes()` to supply scripted axes, heading and buttons on the frame clock. The ordinary Unity adapter uses scaled game time. `IFootPort` replaces the whole adapter for tests or a specialised backend. The creator disposes any injected port.
- The seat module supplies seat positions at pelvis height. Hand.World follows the right glove. Walking camera targets are 1.55 m above the feet. New SeatPose values update both model and hand immediately. The network module owns network rate limits and permission changes.
- Ground probes exclude triggers, moving rigidbodies, layer 2 and the named Water layer. `WaterBodyRegistry.TryGetWaterSurface` supplies the surface elevation, with a separate ray and volume overlap as a fallback when the binding is absent. A registered `IWaterProbe` takes priority. Invalid depth blocks the exit.
- Default door centres are 1.65 m to either side and 0.18 m forward from the vehicle root, with a 2.8 m rear fallback. The full capsule is 1.82 m tall and 0.30 m in radius. Limits are 0.35 m/s for exiting, 42 degrees for slopes, 0.32 m for a step and 0.42 m of water. These are provisional tuning choices.

## Field motion observation

Run `./tests/Foot/Test-MotionTrial.ps1` to replay synthetic PowerShell cases. The test reads both JSON object and dictionary forms, checks 50 and 100 ms sampling, and rejects altered input, clocks, identities, hand or capsule drift, camera swings and incomplete jumps.

The coordinator collects `MotionTrial.Sample(player, active)` in the field snapshot for the controls run. Dot-source `live/Local/Proof/MotionTrial.ps1` and call `Measure-CrewMotionTrial -Rows $rows` with the complete first-person interval from a single walking player. Begin at rest on clear flat ground with no mouse movement. Walk for at least 300 ms, sprint for 350 ms, stop for 200 ms, hold Space for 1.1 seconds and remain still for 250 ms after release. Sample approximately every 50 ms. For `-RequireDirections`, include each cardinal direction before sprinting. The reader measures stable intervals and compares keyboard state, actual capsule displacement, body heading, rendered camera, glove, torso and landing. The caller establishes the candidate and the provenance of the trace. Measurements from synthetic or historical data never count as a live result.

## Kilometre route

Run `./Build.ps1 -Suite Foot -Jobs 1` for the route regressions and `./tests/Foot/Test-Traversal.ps1` for the paired scoring checks. Three live walks reached a blocked northern approach between 977 and 988 m from the parked truck. The cabin case starts at the observed heading and offset. It offers a synthetic southern exit, then seals it to check that a route with no exit earns no pass. A separate narrow obstruction checks that even a plan made at 614 m samples the final ridge closely.

The southwest test covered about 1.2 km on foot while reaching only 243 m from the truck. If the first survey offers only a short leg under 250 m, the kilometre guide tries the northern opening once. A turn at 845 m led to a stop at 908 m. An earlier northwest turn ended on a high spur at 788 m.

From the bend near 615 m the guide first looks for a complete northwest route. If that search ends short, it checks continuity on the lower trail to 800 m, then starts a new search near 760 m with a preference for eastern turns. Partial legs from the lower trail keep their endpoints at least 65 m from the high spur. They may end inside the 75 m exclusion around the northern dead end when a checked path leads at least 40 m sideways or more than 20 m beyond it. Complete routes can cross either area. A tight retreat follows at most 16 occupied waypoints and earns no arrivals.

Synthetic courses cover the high spur, a dry shelf and a flooded cut, a flank that loads late, a hairpin with missing breadcrumbs and a closed border. Only the live walk can establish which exits exist in the current map.

Verify the real route with `./live/Local/Start.ps1 -Traverse -Driver Host -DistanceM 1000`. Check that the walker reaches the requested horizontal separation from their parked truck on solid ground, stays still while the other truck drives away, and walks back to the starting door before deliberate recovery.

The opt-in variant `./live/Local/Start.ps1 -Traverse -Driver Host -DistanceM 1000 -ParkFirst` starts south of the cabin. The future walker uses at most seven stock reverse inputs before the first E. Both clients must measure 32–50 m southward and agree that both trucks have settled. The original row locates previously walked bends for the search. All ground and capsule checks run again. The walk, parked-truck reference and return trail start only after exit. The drive earns no distance credit and the original time budget still applies.

Alternatively, run `./live/Local/Start.ps1 -Traverse -Driver Guest -DistanceM 1000 -ParkAtBank`. The Host reverses five times and exits only if both clients independently measure 22–25 m south from the Host spawn, agree on the position west of the Guest and meet the same rest checks. The Host's previous fifth stop was 23.38 m south. A sixth reverse gained just 2 cm. The Guest stays in place until the Host reaches the full distance on foot.

From that fifth stop, the furthest point of an earlier grounded walk would have been 1,000.02 m away, short of the 1,000.35 m turnaround trigger. Five of ten earlier northern survey endpoints project to 1,006–1,010 m. The guide therefore searches west of the Guest's reverse lane and toward the last northern shelf. These projections only guide the search. The trial still requires actual walking, independent vehicle movement, return to the parked truck and recovery.

Review `traverse-park-origin.json`, each numbered parking checkpoint and the native input readbacks before `traverse-start.json`. The verdict reports setup under `traverse.parking` with `atBank` true for the five-stop variant. A failed setup or blocked route cannot establish a kilometre walk.

For a closed kilometre run, group nonempty `body.survey` records in `traverse.ndjson` by `id`. The last completed search is available for one second. `end` distinguishes reaching a planning target, exhausting the frontier, and hitting an edge or time cap. `rejected` counts the first failed check per attempted edge. `History` means a previous obstruction was avoided. `TryFloor` means the ground query returned no usable result.

Each sector points away from that search's start, with north along +Z. Its farthest connected endpoint and farthest rejected sample are independent observations. Coordinates use X/Z offsets from the parked truck. `pathM` is the surveyed link length to the endpoint. `clear` counts successful standing checks. `wideChecks` and `wideClear` cover only existing larger endpoint probes near the finish. Only the capsule trace and paired observations can prove a walk.

## Pending isolated live checks

The isolated Unity fixture verified ground, an avatar, walking, a blocking wall, a moving seat and cleanup. The signed-in solo trip verified a dry exit, hand pose, short walk and driver return. Use [the playtest matrix](../../sprint/PLAYTEST.md) for the remaining combinations below.

1. Verify Unity projection names, keyboard/controller actions, actual heading and loss of focus. Confirm that walking never also drives the parked truck. Check menu and chat navigation.
2. Try each door and rear exit on differently sized vehicles. Test a slope, cliff edge, wheel, closed space, river, bridge, moving platform and unloaded terrain. Confirm ground and water representation before relying on depth rejection. Check for truck-root offsets and missing layer bindings.
3. Have both players inspect the model, player colors, shader, face, seated height and arm reach. Confirm no visible gap between the glove and cable. Check the passenger follows a turning and rolling truck at 50, 250 and 1,000 m from home. Verify camera clearance and cab clipping.
4. Exit, carry, attach, release, board, recover, rejoin and repeat with reversed roles. Check one active local CharacterController only while walking, no active primitive colliders, and no leftover objects or materials on reset or unload. Measure frame time for two animated humans. Confirm late joins and network loss retire obsolete actors.
