# Hill Crew 0.9.0 alpha verification

**Partial qualification** on *over the hill* **26.12.22_4754739**, Steam build **27598189** on Windows x64. We used wire protocol **12**, MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). The verified player DLL has SHA-256 `5c5be8a65ad2d03ef58ecb9df8df9a4168167d546e19c3e73b3eb4b959f2051c`.

The 18 baseline trips and 9 additional trips used the same mod binary. All 54 clients closed normally. We rechecked the original reports, including the exit codes, saves, installed mods, display settings and the local Steam Cloud cache. Signed-in play used two real game windows on the same PC, local loopback and disposable slot 5. The 27 accepted trips took 3,409 seconds in total. Failed and diagnostic runs are excluded. The baseline used revision `157e530e2745538081302525f733946e1cae340f`. Changes to observers, fixtures and documentation did not change the player DLL.

## Results on this binary

Both walkers passed 65 m and returned on foot. The climbing route gained 4.3 m on the 46.4° bank where the truck stalled. We used E and Q with both drivers. Each of the four vehicle-to-vehicle pulls moved the target at least 0.40 m toward the winch. The stock winch also pulled against a standing tree, a stump and both placed anchors. Each passenger made a single Q selection that the two stock radios confirmed. One earlier passenger selection reported index 10 in a ten-entry list. The test rejected it and retained the log. A fresh repeat passed. We have not established why the game returned that index.

| Additional check | What we measured |
|---|---|
| Door grip with feet down | 32 loaded samples, including six moving samples. Average force 122.1 N, about 15.6% of body weight. The door moved 0.124 m during the hold. |
| Parked roof-edge hang | 2.17 seconds at 784.8 N. At least 128.8 mm under the boots. The rider's camera showed both gloves at the lip. The authority measured a change of 844 N across the tires. |
| Moving roof, each driver | 2.57 and 3.01 m of vehicle travel. The truck authority applied 784.8 N with one standing rider in both trials. |
| Hard stop on the bank | At 5.1 m/s a full brake sent the exposed rider off after 23.1 m. Both games reported one ejection and restored walking. The parked truck stayed at rest for 3.73 seconds. Maximum joint-length error was 9.83 mm on the Guest and 17.76 mm on the Host. The rock left the driver a clear view for only 7 of 76 fall frames. The rider's camera hid the body when it was too close. The driver had no clear photo of the entire fall. |

### Driving across a side slope

We compared four passes across the same bank of about 8.6°. In the three loaded passes the rider stood on the roof. Each loaded pass was matched to the empty truck by position, speed and steering. The roll and wheel load columns show the changes from the empty truck at those positions.

| Rider position | Matched positions | Added force | Roll torque | Change in roll | Change in right minus left wheel load |
|---|---:|---:|---:|---:|---:|---:|
| Standing in the center | 6 | 784.8 N | +314 N·m | +0.96° | −1,247 N |
| Standing uphill | 6 | 784.8 N | −246 N·m | −0.50° | +580 N |
| Standing downhill | 6 | 784.8 N | +710 N·m | +1.95° | −4,179 N |

The uphill rider reduced roll by 1.46° compared with the rider standing in the center. Moving to the other side reversed the torque. All wheels stayed loaded at the matched positions. We did not measure recovery from wheel lift in these passes.

## Incomplete checks and exclusions

* **Falls.** The bank brake was the only verified ejection. The straight Host run retained its rider, and the Guest approach stayed below the speed gate. A tree limits the Guest lane. Do not extend that forward input. Early runs also exposed a late pedal observation and the wrong local brake field in the private probe. The revised probe needs a new run. Collisions, bumps, rollovers, crouched recovery, deep landings, hanging while moving and simultaneous hanging riders lack live qualification.
* **Weather.** We matched 57 and 50 pairs of material observations on the moving roofs. There were zero material changes. The Guest-driven run recorded nine paired wheel emissions, which cannot establish transfer to a person. No live pass on this DLL for rain, mud, sand, snow, melting, spray deposits, washing, wet-swim exposure or four-player weather. Earlier spray and rain attempts and a swim before the last binary change do not count. The 0.7 swim results below are for that release.
* **Carryovers from 0.7 and 0.8.** Passenger progress reached 3/11 in a previous build. The full route, session finish and independent saved rewards are open. A previous four-window test used two separate cabins. A single four-seat truck, rear doors, a real pickup bed and blocked exits on stock terrain remain unverified. Blocked exits and extra seats have lab coverage. The late-brake exit race has replay coverage. There was no Photo shutter check or listening test. The two early disposable thumbnail writes, their restoration and a hung exit are described below.
* **Stability and scope.** Excluded trials include an unresponsive private client during shutdown and a multi-client crash. We cannot establish that all such failures are resolved. We did not test internet latency, independent Steam identities and saves, invites, late joining or precise music sync. The test PC compared the local Cloud cache only. No results here apply to later equipment or recovery-line builds.

We measured 23,284 frames across both full controls trips. Across the four client recordings, averages were 59.1–59.7 fps and the 95th percentile frame time was 19–22 ms. The longest individual frame took 193 ms. Each player sent 56–249 bytes per second of Hill Crew payload on average. These timings include the game, recording and the mod. The payload excludes transport overhead.

## Rechecking the evidence

Use the [field guide](../docs/LIVE-REGRESSION.md) and the original private records. `tools/Test-FieldReceipts.ps1` checks the closed baseline, feature groups and individual run IDs. `tools/Read-BankLoad.ps1` recomputes the four matched slope passes. The two grip cases, both loaded-roof trips, four slope runs and one bank stop are the nine supplements. The bank stop is counted only once.

# Hill Crew 0.8.0 alpha verification

We tested **Over the Hill 26.12.22_4754739** on Steam build `27598189` for Windows x64. The games used protocol **11**, MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). The tested `pluginSHA256` is `a248bd913e2a2a9df379acc325903d4a05c009714e84980d4c17670c0b0ae30c`.

## What we rode in

We connected **four game windows on one PC**. The crew split into two pairs. All four players saw each E press put the passenger in seat 1 of the intended truck. Both trucks moved under driver input, covering 5.47 m and 3.20 m. The hood and passenger cameras remained clear through 104 moving observations. Each passenger selected music from the radial menu. Two different selections stayed with the intended pair. The other cabin kept its own selection.

We then checked each of the three owned vehicles using the stock garage. The starter truck’s 307 active parts included 53 batched renderers. The garage survey read all 53 shared mesh references without copying the models. None of the three vehicles provided enough evidence of a second cabin row. The seat indicator offered two slots. Among 21 catalog entries, four advertised a bed and none of those four were in the test inventory. We did not buy, unlock or borrow one.

In a separate Unity course, a synthetic truck carried four crew IDs in slots 0 through 3, then offered only the two front seats when the rear row was hidden. On a moving test bed the rider stood, walked, contacted a rail, crouched, sat and got up again. These checks used one Unity process and test geometry. A drive with four people in one cabin and a ride in a real pickup bed both remain open.

## On the road

| Check | Observation |
|---|---|
| Passenger handbrake | With the Guest riding, an 815 ms G hold slowed the truck from 2.47 m/s. With the Host riding, an 805 ms hold slowed it from 2.10 m/s. Both games measured each stop below 0.01 m/s. Both holds renewed seven times and the last brake confirmation cleared within 349 ms. |
| Grab and release | On the slope each player tried a door hold with their boots on the ground while a friend drove. The doors traveled 0.228 m and 0.258 m during the holds. After release, the two drives reached 5.48 m and 3.19 m respectively. Hanging is a separate test. |
| Other checks | Both clients played all 77 matched sound events across the two full control trips, including 20 door sounds and 57 steps on grass and gravel. We saw the passenger map in both roles. Four stock winch pulls moved the target truck 0.405 to 0.417 m. |

The Host’s view of a Guest-driven truck can have an empty last-confirmed input packet. The initial moving brake test stopped at setup. The revised observer reads the current frame on the authority and the local driver. Other observers use the confirmed packet. A driver’s real brake, the passenger’s G key, both displays and the truck’s motion have to agree. The observer never sets a brake value.

## Passenger challenges

In an additional trip, the passenger’s game showed the stock challenge at waypoint 3 of 11 with the passenger still enrolled in seat 1. The test driver could not find a continuous dry approach to the next gate. The trip ended there and is excluded from the completed totals. We have not demonstrated a finish or saved passenger rewards.

We replayed the 40 observed updates from a trip to waypoint 3 of 11, checking each passenger seat separately. We also tested swapping drivers, two trucks on the same trail, late boarding, disconnects and a fresh retry. A partial trip must not count as a finish. Hill Crew stores ride credit in memory for the session. The game awards saved progress according to its own rules.

## Lab and repeat runs

In the isolated Unity lab we blocked the side exits with temporary curbs. Drivers and passengers tried a short press, a cancellation and a full one-second hold. All four held exits landed using the alternate route. That extra run covered 1,214 steps, seats 0 and 1 and both driver assignments. It does not establish a rear-door exit or an obstruction on stock terrain.

We repeated the 18 baseline trips and seven additional checks on the same game and plugin. The extra checks consisted of two stationary and two moving brake runs, two separate moving door holds and one four-window convoy. Each of the 52 game processes across those 25 trips had a clean exit. The signed-in trials took 3,256 seconds. Startup accounted for 1,648 seconds across the 24 trips with a separate startup measurement. The release review read each original local game verdict, exit record and post-run comparison again. No changes to the profiles, metadata, mod files, game configuration or Steam Cloud cache were recorded in these runs. Display settings matched after each run.

The four-client test pairs trucks by their positions, which can vary with the order people join. An earlier test measured the driver releasing the handbrake after 245 ms. The passenger’s copy confirmed release after 487 ms, outside our 450 ms target. The trace now continues through both players’ release windows, and we limit only this timed four-window test to 768 × 432 per window on large displays. Interactive play keeps the normal window layout. One further test saw a clear brake after 455 ms. We now take a fresh observation on any intervening input confirmation, whether pressed or released. The two passengers in the final convoy pressed G while parked for 806 and 829 ms. The drivers measured release after 189 and 244 ms. Passenger confirmations cleared after 415 and 429 ms. The other vehicle had no brake events from those inputs.

The stock music screen appeared 99 ms before one radial finished closing. That transition earns no menu credit. The test checks the painted option and requires the wheel to finish closing by the next observation within 175 ms. Another trial completed the driving checks and then a private Guest hung in the game’s quit callback. We stopped that unresponsive copy after six minutes and two normal window close requests. We verified the backup and the display settings and excluded the entire run. The fresh four-client result above includes four normal exits.

The first two spare-vehicle surveys changed the disposable profile’s truck picture. We restored the previous image from the private backup and added a private guard for the game’s separate thumbnail writer. Each repeat blocked one attempted write. The profiles, metadata, game configuration, installed mods, display settings and local Steam Cloud cache matched their pre-trip checks for both repeats. The first two surveys are excluded.

See the [local setup](../live/Local/README.md) and [checklist](../docs/LIVE-REGRESSION.md). Use a disposable slot 5. For the moving brake and grips, run `./tools/Test-FieldCases.ps1 -Case BrakeDrive,GripMove -Run`. Inspect a parked four-client fleet with `./live/Local/Start.ps1 -Controls -Fleet 4 -Garage survey`. Add `-Controls -Fleet 4 -FleetDrive` to a separate field launch for the two paired rides. Repeat the isolated cabin and bed course with `./live/Engine/Run-Cabin.ps1 -Json`. The signed-in trials used local loopback on one PC. We have not verified independent profiles, saved passenger rewards or internet play.

# Hill Crew 0.7.0 alpha verification

We tested **Over the Hill 26.12.22_4754739** on Steam build `27598189` for Windows x64. Both copies used wire protocol **10**, MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). The matching `pluginSHA256` in `BUILD.json` is `41a4dac5cb70c0b60d44dfa9ff0186d7768385aeca10773842353e51f9ca07fc`.

## What the game windows confirmed

We used Emerald Lake on one PC with signed-in Steam, disposable slot 5 and local loopback. All 18 baseline trips and 11 extra trips passed with the same plugin. The Guest Q trial needed a retry. One sample still showed the release button 101 ms after detachment, while both winches were already off. We retained that failed run for diagnosis, rechecked the previous ten passing receipts and repeated the original check before continuing. After each trip the launcher checked the exit codes, display settings, saves, installed mods, game configuration and local Steam Cloud cache.

| Check | Observed in game |
|---|---|
| Use Q on foot | Seven available icons and one muted ignition matched the stock car layout. A deliberate selection changed 217–218 pixels inside Camera from cream to gold. Quick presses returned to first person, opened and closed the map and entered the compendium and Polaroid screens. |
| Keep Photo at the walker | The initial test missed a shift onto the truck roof. The corrected camera held the walker’s position across 28 rendered frames for the Guest and 26 for the Host. The largest measured turn was under 0.00002°. We did not trigger the shutter. |
| Recover a tipped truck | Both the E carry and Q selector found socket 4 on the overturned host’s vehicle. A setup impulse tipped each target. The up-vector alignment rose from −0.062 on its side to 0.987 upright in both runs. The truck travelled 0.894 m and 0.843 m toward the winch. |
| Ride a moving roof | The trucks went 2.06 and 3.31 m with a rider on top. Jumps rose 0.70 and 0.78 m. The midpoint between the soles stayed within 6.3 mm of the measured support height across 229 rider and observer frames. |
| Wade, swim and come ashore | The two swimmers reached 16.26 m and 9.06 m, treaded water for over 32.8 seconds each and returned to their starting banks. The lowest camera position measured 12 cm above the surface to the nearest centimetre. These runs recorded 182 paired deep-water samples. A third trip reached dry land 73.28 m away. The Host swam 57.80 m out and 57.39 m back, treading for over 32.6 seconds on each leg. Across the two legs we recorded 908 paired deep-water samples and a maximum position difference of 39 cm, rounded up. The fourth trip put an observer in the shallows. They took one sidestep around a rock to see the Guest’s face 3.52 m away. The face cleared the water by 19.5 cm. |
| Walk with a partner | Both walkers covered at least 65.4 m. Across both runs, 233 foot contacts matched. The 95th percentile delays were 172 and 186 ms. One additional climb gained 4.30 m over a 46.4° slope. |
| Check sound playback | The game reported all 76 paired sources playing, including 20 door events and 56 grass or gravel contacts. These are mixer readings. Listening quality remains a human check. |
| Operate the winch | All four E and Q trips, with both players driving in turn, pulled the other truck 0.396–0.417 m toward the source. The stock line reeled in 0.450–0.472 m and paid out 0.574–0.630 m. Both drivers also pulled against fixed points under load. The direct-use trials found a standing tree and a stump. |
| Share the cabin | Each passenger used the game’s Music panel once. Both radios reported the same selection without a second edit. The maps kept their fog and recorded 37 and 41 repaints. Each driver received one shove. In two additional trips the person on foot spent one repair kit from their own inventory. Damage on the other truck went from 20 to zero, confirmed on both clients. |

## Guest exits

A two-player replay reproduced the unwanted return when the parking brake changed after confirmation and just before the host’s decision arrived. The original input lock and camera now stay in place for that matching, approved departure. Hill Crew asks the game to restore the brake. An unconfirmed or moving departure still fails. We replayed the timing change with both roles. In the two signed cabin runs the clients agreed on all 20 accepted transitions. Each rider exited five times, once from the passenger seat. Each of the six returns matched a deliberate key press. The eight recorded exits from a driver’s seat retained their input and camera state. The late brake change did not occur during these runs.

## Challenge progress

The Host drove the 423 m approach to a trail. In 123 seconds the driver and passenger registered the start and the first checkpoint together. In a separate attempt at a full trail, the driver reached the real start volume and the first following trigger 44.71 m farther on. The passenger saw the same start, 2/11 and 3/11. All 423 observer samples kept the same rider and visible caption over 40.13 seconds. The driver then stopped on a slope with only two wheels under load. The session count stayed unchanged. This is evidence of progress only. The finish remains unverified. We found no verified way to grant saved progress to individual passengers on this build. Hill Crew never edits mission state, achievements or saves. Checking persistent rewards requires two independent eligible profiles.

## Repeat the checks

The Windows build passed 15,548 offline assertions and 47 fixture scripts. The isolated lab passed six startup checks, 68 engine checks and 120 two-player checks with 67 dropped messages. The tests here do not establish behavior across the internet. No separate two-PC Steam session was run.

Run `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -RunTogether -Json` in a [prepared local lab](../live/Local/README.md). Run the extra checks with `./tools/Test-FieldCases.ps1 -Case RollHand,RollQ -Driver Guest -Run` and `./tools/Test-FieldCases.ps1 -Case Roof,Swim,Wheel -Run`, followed by `./tools/Test-FieldCases.ps1 -Case Trail -Driver Host -Run`. All live runs require a disposable slot 5. See the [calibration notes](../docs/LIVE-REGRESSION.md) for the separate `-FarBank -Driver Guest` and `-SwimWitness -Driver Host` swim routes and the optional full trail.

# Hill Crew 0.6.0 alpha verification

We tested **Over the Hill 26.12.22_4754739** on Steam build `27598189` for Windows x64. Both games used wire protocol **9**, MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). Compare `pluginSHA256` in the release’s `BUILD.json` with `839e106c0329a2159ea1814869f6790535f42182aabb33e32990c1fefa7f5d14`.

## What the two game windows confirmed

On December 28 we tested Emerald Lake on one PC with signed-in Steam, disposable slot 5 and local loopback. All 18 baseline trips and 13 additional checks passed with this DLL. The repeat after a delayed exit receipt included a new cabin run and both portable picker routes. We checked clean game exits, restoration of screen settings, the regular saves, installed mods and Steam Cloud cache.

| Check | Result |
|---|---|
| Repair a friend’s truck | Each person spent one kit on the other truck from under 2 m away. Both games observed the damage drop from 20 to 0 each time. |
| Lights and sound | Both players toggled a 26 m beam on foot and in the passenger seat. Both clients registered matching footfalls on grass and gravel. The cabin recorded distinct entrance and exit events. Listening quality still needs a human check. |
| Sprint and return | The walkers reached 65.35 m and 65.41 m. Their peers matched 115 and 119 footstep events. The 95th percentile delay was 181 ms and 169 ms. The climb gained 4.31 m on a 46.4° bank where the truck stalled. |
| Passenger controls | Both music decks read back the passenger’s selection once per change. The two cabin checks rendered 43 and 33 inset map frames with the game’s fog intact. |
| Winching | Four vehicle pulls with E and Q closed the gap by 0.40–0.42 m. Both operators reeled in, paid out and detached. A standing tree, a stump and two portable anchors took real loads. |
| Reuse a standing tree | Two walkers took turns using the same tree and truck socket. With the host’s truck both pulls reached 25.0 kN. With the guest’s truck they reached 11.34 and 10.56 kN. The anchor positions matched on both attempts. |
| Push a truck together | Each player applied a measured push to the rear panel. Both windows saw the movement. We recorded 283.6 and 281.7 N·s total across the two driver assignments, with two separate contributions each time. |
| Flashlight while running | Across two 65 m runs the observing game saw the beam aligned for 294 of 294 and 291 of 291 paired samples. |
| Walking wheel | Each player changed camera twice, opened and closed the map, opened the Compendium and entered photo mode. The stock photo camera started at the walker’s measured position and angle. No shutter was triggered. |
| Passenger map | Each passenger scrolled through 4×, 8×, 4×, 2× and 4× while parked. The driver registered zero scrolls. With the inset open again, the trucks drove 5.60 m and 3.20 m with 33 and 20 moving map updates. We did not change zoom during motion. |
| Foreground Q | We switched from Guest to Host and used E, Q and Ctrl+Home in each active window. We measured 103 and 105 focused walking frames, including 26 and 27 wheel frames. The pointer stayed hidden with one corrected confinement change on Host. No mouse delta was recorded during this pass. |
| Foreground remote | With the other game in the background the guest reeled in 0.61 m and the host reeled in 0.71 m. Both paid out 0.62 m and detached. Peak tension reached 25.0 kN and 20.63 kN. |

We ran 11,315 offline assertions, 6 boot checks and 68 engine checks. Two clients in the isolated network simulation passed 120 checks in 980 steps, including 67 dropped packets. The [regression guide](../docs/LIVE-REGRESSION.md) explains what each environment measures.

**Known limits.** Both wheels displayed the host’s ignition reading and the driver’s truck received two presses and returned to its initial state. With the host driving we observed disagreement in the guest game’s own engine state. This can also happen with the game’s native ignition key. The cab radio test checks the selection on each deck. It does not measure sample synchronization or speaker volume. Separate computers, online latency, late join and Steam invitations remain unverified.

# Hill Crew 0.5.1 alpha verification

Tested with *over the hill* `26.12.22_4754739` for Windows x64, Steam build `27598189`, MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). Both clients used wire protocol **8**. Match the `pluginSHA256` in the release's `BUILD.json` to `b24f90209d1f4e64f20a5e42a1641ed0f852553f7108073a3f03f1b5243a7cac`.

## What we observed on December 28

Two real game windows ran on one signed-in Windows PC on Emerald Lake over local loopback. All 16 required sessions passed on the same DLL. Each session checked disposable slot 5, the normal saves and mods, Steam Cloud cache and display settings on exit. We found no changes.

| Check | Observation |
|---|---|
| Seats, cameras and controls | The cabin trip and both full control and picker routes passed with either driver. Each walking capsule measured 1.82 m standing and 1.27 m crouched. The other client observed each stance. |
| Walking and climbing | Both walkers reached 65.4 m, then returned on foot. A walker gained 4.32 m on a bank measured at 46.4° where the test truck stalled. We repeated the climb carrying a hook. |
| Extra distance check | The host walked 1,000.38 m away, waited there, then walked back. The other client still saw the walker at the far stop, with a position difference of 0.011 m. We used Ctrl+Home only after reaching the truck. |
| Loaded cable | Both E and Q connected to the other vehicle in both directions. The four pulls closed the gap by 0.40–0.43 m. Both clients observed payout and release. The tree and portable anchor routes passed with both drivers. |
| Cursor | A separate foreground test covered E, holding and releasing Q and a manual return in both windows. A native confinement change on the host was corrected before rendering. Both windows retained a hidden pointer through the walking samples. |
| Foreground remote | With the walking window focused, the guest reeled in 0.59 m and paid out 0.59 m. After exchanging roles the host reeled in 0.70 m and paid out 0.56 m. Both pulled under load and detached. |

The matching offline run passed 8,520 assertions. The isolated Unity runs passed 6 boot checks and 68 engine checks. The two-client simulation passed 120 checks across 980 steps including 67 dropped packets. The [test procedure](../docs/LIVE-REGRESSION.md) distinguishes these checks from field evidence.

Separate computers, a Steam invitation between accounts, online latency and late join remain unverified. Automated obstruction and rollover cases do not establish that every door or rolled truck in the world is reachable.

# Hill Crew 0.5.0 alpha verification

We ran two copies of *over the hill* on Steam build `27598189` for Windows x64. We tested MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). Both players need the same Hill Crew build and protocol **7**. See the [controls](../QUICKSTART.md), [installation](../README.md) and [local pair](../live/Local/README.md).

| Area | Result |
|---|---|
| Two real windows | All 16 required signed-in routes on Emerald Lake passed, including both driving assignments. |
| Pulling and releasing | Four truck-to-truck pulls and eight pulls on trees, a stump or portable anchors. Both clients recorded the releases. |
| Walking | A walker climbed a bank where the test truck stalled. Guest walked 250.41 m from the truck. Host reached 1,000.43 m on a separate trip. Both trips ended with a walk back to the door. |
| Camera and controls | Both seats looked down the vehicle and at the ground. We also switched windows and tested each player at the remote. |
| Other PCs | A Steam invitation between two accounts, internet latency and late join still need a separate [playtest](PLAYTEST.md). |

## Match the build to the tests

The tested player DLL has SHA-256 `933f5a80c83ce202f556eca13254a6a879b2860d6374cc359fcf6883acc3b9df`. Compare `pluginSHA256` in the published `BUILD.json` with this value. The ZIP also contains documentation and the Git revision. Its checksum changes when GitHub packages the squash merge. The hosted job has no Steam profile. Its `liveGame` field stays `UNRUN` even when this separate local record covers the same DLL.

## Tests on the player build

The rendered single-client Unity lab at `d7a75e7c11` passed 3 boot and 34 engine checks in 210.08 seconds. The lab used the real renderer on a private virtual display. We also tested two real game windows sharing one signed-in Windows PC. They connected over loopback on Emerald Lake. We used disposable slot 5 and checked the saves, normal mods, Steam Cloud cache and screen settings after each run.

At `d7a75e7c11`, local CI passed 5,262 offline assertions, 29 test scripts, 24 extended two-player simulations and 128 Windows installer checks. Two isolated Unity clients passed 6 startup, 68 engine and 120 linked checks in 211.1 s.

All 16 sessions in the required suite used the same player DLL and test revision. Each reported unchanged saves and mods, zero Steam Cloud cache changes and verified screen settings. They took 40 min 39 s in total, including 25 min 59 s to get both trucks ready. These times exclude retries and the isolated lab.

We later extended the route and installer tests without changing the player DLL. At `20e5018d53` and `6892560e0e`, both offline runs passed 5,299 assertions, 29 test scripts, 24 simulated trips and 135 installer checks.

Seven more signed-in sessions used the identical player DLL (1 at `20e5018d53`, 4 at `d7a75e7c11`, 2 at `6892560e0e`). They covered the 250 m and 1 km walks, E clips to portable anchors with the roles reversed and three real window focus tests. These sessions added 24 min 19 s. All 23 accepted sessions had a clean local save, mod, configuration and Cloud cache comparison. Display settings matched after both clients closed. These checks did not inspect Steam’s remote storage.

The signed-in checks used ordinary game controls delivered inside each Unity client. The driver of each vehicle remained under native physics. The test helper read the camera, input maps, character, inventory, rigid bodies and native cable. It did not move the vehicle to meet a waypoint. The optional window tests also switched foreground windows in Windows. The separate pair of Unity clients in the lab used scripted scenarios. The [procedures](../live/Local/Proof/README.md) explain how to run the tests separately.

The first session covered both seats, hook pickup, cancellation and the manual return. The passenger boarded directly and had no steering input. The host measured 5.49 m during the shared ride and 3.20 m when the second player drove.

### Moving and changing seats

The two controls runs checked E once at the driver's door and once at the passenger’s door on the other truck, with the roles reversed on the second run. Each prompt matched the resulting seat. The seated checks used parked trucks. Nearby trees can obscure the view.

With Guest and then Host walking, jump height was 0.870 m and 0.871 m. The observers saw rises of 0.827 m and 0.795 m. The movement checks measured no yaw drift at 0.1° precision. Both players exercised first person, follow, hood and exterior views. All four parked-seat checks looked 172° along the occupied side. At 134° toward that door and 83° down, all four rays hit the ground.

The two full controls routes sampled the skinned character 185 times. Across eight baked poses, the largest distances between the boot and glove reference points and their nearest mesh vertices were about 0.2 mm and 5.3 mm respectively. These are sampled rig measurements.

We checked 2,529 frames across 30 captures. The frames were consecutive within each capture. All 151 frames in the last 450 ms of the six E aims for hooks and doors stayed within 0.028° of their targets against the [0.5° limit](../live/Local/Proof/ViewTrial.ps1).

During the two walking direction changes we recorded 583 camera callbacks. Each run lasted 5.25 seconds. With no mouse input, the body turned up to 178.08° from its starting heading while the camera kept its yaw and pitch. The largest change in camera position between callbacks was 7.48 cm relative to the parked truck. These samples do not cover every transition or the feel of zoom and dragging.

### Climbing the same bank

The walker climbed **4.32 m** over 4.81 horizontal metres and came back down on foot. The average incline was 41.9°. The steepest ground sample on the survey line was 46.4°. A separate clearance probe rejected a 1.11 m obstruction.

After a 39.26 m approach, the starter truck stalled for **2.10 s** at full throttle. We measured both front tyres on the bank across 23 samples. They reached 2.52 m and 3.22 m along the line at the final sample. The axle centre stopped 0.94 m to one side and 1.93 m short of the walker. The truck pitched up 42.2° and angled 25.8° across the line. This result applies to that approach and vehicle.

The walker then took the hook from socket 3 and gained **2.37 m** on a route angled 23° from the first one. The steepest surface sample was 47.8°. The loose line reached 6.07 m of a 10 m allowance. The walker cancelled with X at the top. The game made no native attachment on this climb.

### Truck-to-truck towing

| Method | Driver | Operator | Source → destination socket | Reeled in | Paid out | Gap closed |
|---|---|---|---:|---:|---:|---:|
| E carry | Host | Guest | 4 → 3 | 0.473 m | 0.602 m | 0.417 m |
| E carry | Guest | Host | 3 → 4 | 0.451 m | 0.588 m | 0.396 m |
| Q menu | Host | Guest | 4 → 3 | 0.459 m | 0.616 m | 0.405 m |
| Q menu | Guest | Host | 3 → 4 | 0.455 m | 0.574 m | 0.400 m |

Measurements use the source vehicle’s native winch and the distance between the two moving attachment points. The maximum idle drift was 0.24 mm. The largest difference between clients in the change of socket separation was 0.59 mm. Both clients observed each release for at least 14 samples.

Each source truck made one native connection. Across 760 attached observations, the largest distance between the predicted moving mount and the reported endpoint was 17.9 mm. Against the [seated comparison](#stock-comparison), reel travel differed by up to 12.8 mm, payout by 42.0 mm and the change in separation by 12.6 mm. Peak tension differed by up to 7,055 game units. We verified the same mounts and native operation. Force and timing varied.

Both clients reported a fully cleared line within 352 ms of X. The stock and Hill Crew readings sometimes changed on adjacent samples. In both Guest-driver tests, the Host still showed the prior attachment for one sample after the game released the source. In the reverse Q tow the far end cleared one sample after the source. Both clients continuously reported a clear line for at least 2.20 s after release in each run. These intervals measure sampled state.

### What the circles meant

In the two E tows the selected pickups were 1.062 m and 0.930 m from the hand. We saw the white guide at 1.985 m and 2.214 m with no clip offer. After moving closer, the operator aimed at a gold ring and clipped at 0.791 m and 0.887 m. The last sampled gold circles before each clip matched the submitted sockets. On the second pickup one frame in the sampled trace still showed the old gold marker after acceptance. It offered no further pickup. The first sample without it was 100 ms after the decision. [Use](../src/Host/Interaction.cs) rechecks the target when E is pressed.

In both Q tows, the selected source was outside the set of drawn rings. The chooser let the operator confirm by label and direction. The selected gold destinations were 3.56 m and 3.86 m from the hand, beyond E reach.

### Trees, stumps and portable anchors

| Method | Target | Winch owner | Operator | Reeled in | Paid out | Truck moved toward target | Slowest stop |
|---|---|---|---|---:|---:|---:|---:|
| Q | Standing tree | Host | Guest | 0.509 m | 0.630 m | 0.252 m | 194 ms |
| Q | Standing tree | Guest | Host | 0.563 m | 0.588 m | 0.520 m | 217 ms |
| Q Tools + Q | Portable | Guest | Guest | 0.493 m | 0.476 m | 0.473 m | 250 ms |
| Q Tools + Q | Portable | Host | Host | 0.530 m | 0.588 m | 0.495 m | 130 ms |
| E carry | Standing tree | Host | Guest | 0.521 m | 0.644 m | 0.257 m | 180 ms |
| E carry | Stump | Guest | Host | 0.717 m | 0.588 m | 0.272 m | 223 ms |
| Anchor check | Portable | Host | Guest | 0.522 m | 0.588 m | 0.477 m | 134 ms |
| Anchor check | Portable | Guest | Host | 0.558 m | 0.588 m | 0.539 m | 201 ms |

The two E pickups and clips had a painted circle with a matching target, socket and prompt. At the tree and stump, the operator was 1.09 m and 1.14 m from the clip point. Each operator boarded with Ctrl+J after detaching and rode 5.50 m and 8.18 m respectively. Both Q tree selections were beyond hand reach at 5.53 m and 8.36 m. Both portable placement checks covered cancellation, confirmed placement and an unavailable second charge.

The stop column takes the slower of reel and payout on the truck’s controlling client, measured from that client’s motor command ending. The maximum was 250 ms against the 400 ms limit. Maximum idle drift was 0.22 mm. Both clients recorded at least 12 detached samples per run.

In two additional runs, each walker opened Tools on their own truck, placed a portable anchor and took the other truck’s hook to it with E. The two clips matched the placed anchor IDs at hand distances of 0.61 m and 0.81 m. With Host and then Guest driving, the native winch reeled in 0.529 m and 0.565 m and paid out 0.616 m and 0.560 m. The trucks moved 0.484 m and 0.546 m toward their anchors. The slowest stop took 183 ms.

We checked six placements on the same player DLL. In each, cancel kept the operator’s charge. Placing the anchor spent it. Attaching and releasing the cable cost no further charge. The other player kept theirs. Both games still registered the anchor after X. Each run attached once. Across 4,758 inventory readings we saw one change from one charge to zero per operator. The first zero followed the consumption event by 23–123 ms. Each new anchor was present in both games before the clip. Replacing the anchor remains untested.

The Tools trials used the game’s interface. The Q tests opened Tools on foot, submitted the anchor option, aimed the preview and confirmed it with E. The two shortcut checks in the table used Ctrl+P, native confirmation and Ctrl+C. The reports cover the UI actions without a physical mouse click on the menu item.

### Hands, remote and rope

We recorded 4,387 operator samples across four tows, four controls runs and two E recoveries. The loose line sagged by up to 0.421 m. We saw a line at the swivel in all 297 carrying samples, with no measurable gap. The hook passed the screen position check in 292 samples.

In all 843 samples recorded as fully raised, the point between the two motor buttons stayed at least 2% inside the screen edges. All 259 of those with button travel also passed the projection and renderer checks. Of these, 232 recorded a held command, with 130 IN, 80 OUT and 22 two-finger releases. The remaining 27 caught the buttons pressing, returning or lifting. Each control travelled 4 mm, including the rear trigger. During holds, the largest distance between tracked fingertip and button reference points was 0.15 mm. This measurement does not establish clearance between the visible surfaces. A press can span several samples. Both motor directions and stowing were observed in all ten runs.

We compared equipment on both screens within each run. For each gear sample that passed the observer’s screen check, we took the earliest unused operator sample in sequence with the same person, tool, truck and generation. We allowed up to 125 ms between readings and 0.40 m between reported positions of the same hip. This matched 233 of 239 hooks and 382 of 382 remotes. Six hook samples had no separate match in order. When we also required the operator’s screen check to pass, we matched 231 hooks and 379 remotes. The totals exclude 16 hook samples that failed the observer’s screen check and periods without a camera observation. These measurements use the view before the last camera update.

We separately reviewed a photograph of IN, OUT and X in each of these ten sessions and both extra E placement sessions. All 36 showed the thumb on the intended control. The housing hides the index finger on the rear trigger. Its largest measured gap on release in the main suite was 0.13 mm. Branches crossed the sleeve in the standing-tree screenshot. Earlier development runs showed that they can obscure the remote.

A second check followed six carries from the main suite and the two extra hand clips to a placed anchor. In the main suite, 292 of 297 operator hook samples and 239 of 255 measurable peer samples passed the screen check. Across all eight carries we measured all 13 points of the loose line in 449 operator samples and 255 peer samples. No measured point rose above the straight segment between the pins. The grip and swivel stayed aligned. We found no sampled overlap between a loose line and a stock attachment. The two extra carries to portable anchors took place outside the other player’s camera view, so they add no peer line measurements. On the operator’s screen, six direct clips had 97–129 ms between the last observed loose line and first stock attachment. The two other carries ended in cancellation before the player used Q.

### Walking away and coming back

The two walkers reached 65.38 m and 65.43 m from home. The other truck drove 8.53 m and 7.14 m while they stayed out. Both walked back before using Ctrl+Home. In a separate part of the second trip, the Host walker controlled the Host truck's own cable. The operator went from 59.517 m to 60.057 m. Both peers observed neutral while the button was held. Coming back into range with the key still down did not resume pulling. The owner measured 0.535 m of cable reeled in on a fresh press.

The mod sent its neutral command 769 ms before the first R release. The drum first reported Still 124 ms after neutral on Host and 202 ms after neutral on Guest. On Host the observed cable shortened by another 112 mm after the first reading beyond 60 m. The truck owner and the observer counted 99 and 99 neutral samples. The drum stayed still for all 9 samples of T held outside the radius. The operator held R for another 843 ms inside the boundary, then released and pressed it again. These checks used a slack cable. We checked tension separately at closer range.

An extra diagnostic assumed the native pull flag would clear in the very first stationary sample. It failed once on Guest. At 202 ms after neutral, the drum was stationary at 6.367 m with no operator, but the flag was still set. It was clear 97 ms later. All 103 Host and 102 Guest observations from the first stationary reading until the fresh press held the same line length. The [release check](../live/Local/Proof/TowTrial.ps1) requires both flags off, no operator, no drum motion and stable length starting at 450 ms after neutral. Both clients passed. The [replay](../tests/Hooks/Test-MotorRange.ps1) reproduces the delayed input and rejects a variant that remains set through 451 ms.

| Walker | Distance from home | Other truck moved | On foot at door | Observer samples in view during drive | Largest interval |
|---|---:|---:|---:|---:|---:|
| Guest | 65.38 m | 8.53 m | 1.27 m | 62/62 | 127 ms |
| Host | 65.43 m | 7.14 m | 1.27 m | 54/54 | 120 ms |
| Guest | 250.41 m | 8.10 m | 1.27 m | 61/61 | 116 ms |
| Host | 1,000.43 m | 7.25 m | 1.28 m | 53/53 | 131 ms |

The door column is the horizontal distance from the exit position before pressing Ctrl+Home. Each walker stayed on foot through the trip, with no accepted seat transition between checkpoints. Both games recorded the deliberate return to driving after the walk. The observation count requires the rendered figure and its hip in the observer’s frame during the drive. It cannot establish whether foliage, terrain or distance hid the character. The last column shows the longest gap in the two clients’ sampled views during each walk.

The 250 m and 1 km figures measure straight-line separation in the horizontal plane. With turns, the walkers covered about 566 m and 2,356 m respectively, including the return trips. The kilometre route first reached its target after 222 seconds. The other player observed the hip within 91 mm of the reported position at the far stop. Across 5,947 first-person samples on these two trips, the camera reported a clear view. This checks camera collision. Foliage can still obscure the view. The largest moving difference between the two clients’ reported hip positions was 2.14 m.

The [kilometre test](../live/Local/Proof/README.md#recovery-routes) used five ordinary reverse inputs to move the Host truck 23.35 m before E. Both games observed the stop. The walk began there, with no credit for driving. We recorded 4,741 grounded walking samples. All 63 observations in the last 25 m through the first confirmed arrival showed a supported walker. The two games agreed on the final hip position to within a millimetre. The return shortcut came 287 ms after arrival. Both players were seated and the Host was back in hood view within 382 ms of arrival.

### Switching windows

We selected Guest and then Host in the real Windows pair. Each window received E to get out and Ctrl+Home to return. The inactive client stayed connected while paused. In separate trials we gave the Host walker, then the Guest walker, focus for a recovery on the other player’s truck. They reeled in 0.720 m and 0.576 m and paid out 0.616 m and 0.602 m respectively. The winch truck’s owner reported neutral within 202 ms of receiving the stop. Across both games, the longest observed interval from key-up to a still drum with no operator was 349 ms. Both games saw both releases. The focused recovery used Ctrl+E, Ctrl+G, Ctrl+C, the bracket keys and Ctrl+X. The separate pickup and clip runs used plain E. We tested keyboard events inside the game with the actual foreground window switched. These sessions cannot establish the timing of two independent keyboards.

Across the two pulls, the game’s walking camera map was on top and enabled in all 593 walking samples. The other client relayed controls in all 601 background samples. All 755 readings across both games from pickup through release met the control checks. The [loaded pull test](../live/Local/Proof/Load.ps1) requires both the native map and the input label to agree throughout the measured stroke.

The separate diagnostic that expects the input label to match the mode on every sample flagged the Host’s initial exit. The earlier input poll still said Driving while the game’s map was already `UIWithCameraZoomAndOrbit` and active. The label matched 84 ms later. During this transition both games retained two actors, but each omitted the walker from one visual sample. The entries returned after 84 ms on Host and 102 ms on Guest. The Guest-led test had no such discrepancy. We could not determine from these samples how many displayed frames the transition took.

## Character and capture review

The [original Trail rig](../art/Character/README.md) uses 55 transforms, 18,558 vertices and 26,248 triangles. The new full-size figure and first-person gloves share their material palette. The third-person capture showed the stitched back patch, boot silhouette and elbow patches above and through the grass. In first person the glove held the hook shank. The thumb moved over the two motor buttons. The rig recorded separate index-finger movement on release.

In two 5.25 s follow-camera checks the Guest and Host recorded 307 and 276 camera callbacks respectively. The median interval was 16 ms for both, with 95th percentiles of 31 and 32 ms. Some adjacent timestamps repeated. These counts cannot establish displayed frame rate or GPU cost. The walking and sprint segments measured about 2.15 and 5.40 m/s, matching the speeds set in 0.4.0. The field captures cover a limited set of poses and vehicle interiors. Earlier captures at a standing pine showed branches across the cable and remote. Nearby vegetation can obscure them.

A boot can slide briefly when starting or stopping. In the [level-ground replay](../tests/Foot/Measure-BootContacts.ps1) at 60 Hz, the largest horizontal travel with a sole at ground height was 31 cm when starting to walk and 33 cm when starting a sprint. Stopping after three seconds produced 6 cm and 9 cm respectively. The same measure stayed below 1 mm during steady strides. These are rig estimates. The game traces recorded ankle separation and cannot measure the individual sole positions.

We compared CPU work in a separate .NET 6 Release benchmark of 0.4.0 and 0.5.0. Five warmed processes per build alternated versions. A walk update took a median 9,461 and 22,581 thread cycles respectively. A grip update with 13 points of rope took 10,265 and 26,741. Both versions allocated zero managed bytes in those loops. In the separate drawing test with simulated transforms, the median allocation per walking actor fell from 41,560 bytes to zero. The new skeleton takes more work to pose. The simulation excludes the Unity renderer, actual engine transforms, physics and GPU time.

## Repeat the checks

Use the [team procedure](../docs/TEAM.md) on a clean reviewed revision. The offline command is `./tools/Invoke-CI.ps1`. The complete local command is `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -Json`. Run the [focus and long-distance checks](../live/Local/Proof/README.md#recovery-routes) separately. Keep game files, captures, logs and saves private.

**Coverage limit.** The loopback pair tests two real game clients and two moving vehicles. A second PC, Steam invitations between two accounts, a late join over the internet, other maps and every vehicle or equipment combination remain unverified. Both stock menus offered four moving truck sockets, two standing trees and two stumps at the starting location. They exposed no other fixed scenery point there. Generic fixed points have offline tests only. Only points the game exposes and the mod can resolve unambiguously are offered.

## Stock comparison

In two seated reference runs at `bc5153afac`, both starter trucks were active on Emerald Lake. With Host and Guest taking turns on the stock winch, the owning vehicle reported 0.468 m and 0.463 m of reel travel. Both runs paid out 0.616 m. The trucks closed by 0.414 m and 0.408 m under tension. The idle comparison changed by less than a millimetre. Both clients saw at least 16 detached observations. These are reference measurements for the [tow comparison](../live/Local/Proof/README.md#recovery-routes).

The new interaction layer identifies both live truck mounts and asks the game to attach. Native attachment, tension, vehicle motion and placement inventory stay with the game. The carried rope animates a loose end without applying a force. Screen-facing rings, gloves, character motion and the remote are Hill Crew presentation.

## Regression evidence

- An unsupported object near a native truck socket could leave the operator with a visible choice that the owner refused. The [vehicle tests](../tests/Hooks/VehicleTargets.cs) reproduce it for both drivers, withdraw ambiguous points and bring them back after the obstruction clears.
- The walker could be in reach of a socket almost 81° to the side while the ring lay outside the frame. [Control tests](../tests/Runtime/CrewControls.cs) put the target behind the eye, at the edge, outside the image and back in view. The same projection now governs the ring and E. Q retains its separate cycling path.
- The capsule met a steeper bank before the centre ground ray crossed the seam. [Movement tests](../tests/Foot/MotionTests.cs) replay the measured 27° to 48.4° and 43.5° to 46.4° transitions. A supported neighbouring surface can change the clearance calculation. The complete capsule must still fit.
- The supervised distance test took a 27-second detour without gaining radius. [Navigation tests](../tests/Foot/TraversePathTests.cs) exercise a 120 m inward turn and repeated replanning from a standstill. Only new measured waypoints on an outward route count as motion. Arrival still depends on actual separation from the home truck.
- In two development runs, the walker still saw a loose hook for two samples after the truck reported a stock cable. The projected rope now reads its source on every draw. A busy menu alone leaves the hook in hand. The [runtime replay](../tests/Hooks/RuntimeTests.cs) checks delayed crew messages, a cached aim point and a reverted attachment. The [live scorer](../live/Local/Proof/HandsTrial.ps1) checks the independent stock flag for the right truck and generation.

### When a jump gets stuck

In a development kilometre walk the player reached 977 m, caught the toe of the capsule on a descending jump and hung about 26 cm above dry ground. After half a second without a safe move the game pair accepted an automatic return to the truck. Both clients stayed connected. We rejected the run. The cause was a blocked landing. There was no distance trigger.

The [movement code](../src/Foot/FootMotor.cs) now tries the original takeoff point when a descending jump catches an edge. It uses the same controller and checks the whole capsule along the route. The takeoff must still be supported and clear, within 3 m, and the controller must actually reach it. A blocked or unsafe retreat retains emergency recovery. A missing or changed surface, water, an occupied takeoff, an intervening wall, an immobile controller and excessive distance each have a [negative test](../tests/Foot/MotionTests.cs). The positive replay covers 30, 60 and 120 Hz, empty-handed and carrying.

We added a low obstacle to the [Unity jump test](../live/Engine/PeopleEngine.cs). The centre floor ray misses its leading edge. With the earlier player DLL the jump failed 283 mm above the ground and emitted a home request. With exactly the same Unity fixture, the new DLL recorded 450 ms of blocked samples there, then regained stable footing at takeoff with the same controller. Only the player DLL changed between those two isolated runs. The free jump reached 870 mm and the low-beam jump reached 326 mm.

### Follow camera replay

In two isolated client pairs, Unity's sphere cast shortened the camera arm to 0.745 m against a wall. The first step in the clear measured 1.653 m. The arm returned to 4.25 m in 30 simulated steps. These trials use a Unity collider and a scripted pose. The [camera tests](../tests/Seats/Views/WalkingTests.cs) also drive the production adapter with a simulated mouse and an explicit frame clock at 30, 60 and 120 Hz. We added 18 checks for left and right drag across the yaw wrap, wheel zoom, wall contact and reapplying the view when another callback overwrites it. In a separate negative replay we hid the frame clock on the second callback. The camera advanced twice and the new test failed at 30 Hz. The real game measurements above cover direction changes without mouse input.

### Checking the shape of the carried rope

The first full pass at `3e8ddfb107` measured the gap at the bumper and at the hook. Both pins were connected. A later close-up on the same player DLL showed a tight loop standing above the rear bumper as the glove reached forward. A downward probe for ground could hit the truck, and the previous test ignored the shape between the pins.

We reproduced the fold with a short [pickup fixture](../tests/Runtime/HandTests.cs) at the observed 9.6 m remaining on a 10 m drum. In this model the first point inside the span rose from 0.544 m to 0.998 m. Those heights describe the fixture. The field photo does not measure the height of the tailgate. The [renderer](../src/Hooks/HookRenderer.cs) now ignores hits on rigid bodies, and the [loose cable](../src/Hands/CableDrape.cs) discards stale ground above its pins and limits upward movement. This is a visual change before attachment. The game still controls the attached cable.

On `d7a75e7c11` the [observer](../live/Local/Proof/HandsTrial.cs) read the 13 actual positions on the rendered line. For each interior point it compared the height to the straight line between the pins at that index. We reject a peak above 2 mm. The [offline checks](../tests/Runtime/Test-Hands.ps1) also reject a folded line with good pins and an offscreen hook. We repeated the complete release tests with this check.

The repeat at the rear of the Guest truck showed the short hanging span at reach and in the settled grip. All 72 operator samples over 6.8 seconds recorded 0 mm of upward rise and no measurable endpoint gap. The largest sag was 0.355 m. At attachment we saw no loose line over the stock cable. The walker stayed outside the parked driver’s frame throughout this carry.

### Which tests we repeated

The following observations are from development. We updated the test driver before repeating the scenarios on the release build.

- Two approaches left the axle centre 1.384 m and 1.484 m to the side of the measured line. We rejected both against the 1.35 m limit. A later approach qualified, but the truck rolled back between the stop and the second exit. The route now steers from measured front tyre contact, compensates for steering lag and waits for both games to report continuous rest. In another comparison the truck slowed from 4.74 to 1.46 m/s within 91 ms and then stopped nearly 17 m before the bank. On the corrected player build a truck approaching at 3.74 m/s also stopped 18 m short. Neither failure counts as a hill comparison. The same driver completed the bend on the next attempt.
- One guest keyboard was unavailable before the first carry. Another route stopped on the first camera sample at the driver's door. All nine samples after the exit offered the correct seat. No boarding press was sent. The trace retained the exception type, so we could not distinguish an unavailable mouse from a rejected mouse event.
- The automated walker tried to release sprint and R in the same Unity input update. A keyboard event replaced the earlier release. The motor still stopped. Both clients then showed 7.07 seconds of unchanged cable length. The run did not demonstrate return across the boundary. The [test driver](../live/Local/FieldCheck.cs) now gives R and T transitions separate frames and verifies key-up. The [range regression](../tests/Hooks/Test-MotorRange.ps1) rejects a missing key-up and a release seen only at shutdown.
- Two portable runs caught a one-frame transition into the stock Tools screen before input paused. The old checker labelled these rows as mixed equipment. The [hands fixtures](../tests/Runtime/Test-Hands.ps1) require an empty hand, the wheel closing, the game's Tools action, a Plant press and release on the same tick, and the following paused Tools view for the same player and truck. Both replays isolated one transition each. It contributes no hand or stow samples. We rejected 39 invalid variants and ran fresh checks for the release.
- In a reverse Q tow, the three adjoining host frames spanning the first exit took 467 ms. The middle frame had changed to Walking but had no hand pose yet. The next frame had the matching pose. The tow moved, but the 350 ms observation limit disqualified that run.
- During the extra E carry to a placed anchor the game lost focus after a Q preview closed. Both forward pulses arrived while the walker was paused. We found 14 forward input samples and no movement in that interval. The walker’s starting position was within 6 mm of a successful approach. We kept the same path and arrival checks. The next trial confirmed the E clip and reel, then lost focus during payout. The walker test now reports a lost gameplay map separately from a blocked path. A pre-pulse replay sent no movement while paused.
- A reverse portable Q run failed the [release check](../live/Local/Proof/Load.ps1). The other client recorded the source truck’s release bit once, 292 ms after X and between two clear readings. The cable remained disabled and still at 5.233 m with no active operator. We saw one accepted X and a single native detach. The pulse was consistent with delayed input replication. The [replay](../live/Local/Proof/Test-Route.ps1) rejects a detached row with this bit set. We retained that test and made a fresh attempt.
- In the first reverse E run after placement, the live checker rejected the pickup. Both saved traces had exactly one accepted pickup followed by one clip, with one charge spent and one stock attachment. The original check passed when we replayed those traces. We could not identify the failed condition at the time, so that run remains excluded. The [checker](../live/Local/Proof/PickerTrial.ps1) now reports the observer and failed condition separately. The [tests](../tests/Hooks/PickerTrial.Tests.ps1) cover a missing pickup or clip, duplicates inside and outside the time window, two ordered events in one millisecond and mismatched sockets or positions. A fresh reverse run passed with the same player DLL.
- A Q tow with the Host driving reeled in and paid out. Both trucks reported 3.550 m of cable at rest after payout. The Host stopped producing samples before both clients could meet the 1.1 s hold check. The Guest repeated a simulation tick, then lost the crew view. We could not determine why the Host stopped updating. There was no X command, so this attempt proves neither the required hold nor release. We retained the timeout and repeated the route.
- In the first focused trials the Host walker paused for one sample before pickup, after a gap longer than 400 ms. Both games kept the same foreground selection. In both roles the input label still said Driving in one sample after the player stepped out. When we repeated the approach the Host showed the same mismatch 3 ms after accepting the exit. The next sample 94 ms later showed both rigs and the walking camera map. Both players completed their pulls, but the earlier observations did not record the native foreground map. We excluded these attempts from the seven supplemental sessions. The [recorder](../live/Local/Proof/FieldProof.cs) now reads the native top map and orbit state independently of the input label. The [input regression](../live/Local/Proof/Test-Route.ps1) replays a pause, lost relay, stale input label, covered map or disabled orbit during a loaded pull in each role. Even one bad sample fails the check.

The supervised runner now checks both keyboards and the first exit offers before it starts. The first walking aim can wait up to 800 ms for a mouse. A held button, loss of an acquired mouse or an input failure stops the capture. The [view fixtures](../tests/Seats/Views/Test-ViewTrial.ps1) exercise startup, acquisition, button and expiry checks. Replaying the recorded door position with a simulated mouse sent one ordinary delta at 799 ms and none on timeout. The replay runs without a game or desktop input.

### Choosing a route to 1 km

In development the long-distance guide reached 967.7 m and 987.6 m, then ran out of room. In the first attempt on the corrected player, the walker reached 978.0 m and backed up twice. A probe found no floor ahead, but all 2,891 walking observations had floor, clearance and physical support. The two clients recorded only the initial exit. That run did not complete the round trip.

At `ed2204a0f9`, we searched for other ways out from the cabin. The [test guide](../live/Local/Proof/TraversePath.cs) checked the last 60 m at intervals of 15 cm even when the survey began much earlier. The [synthetic regressions](../tests/Foot/TraversePathTests.cs) cover an open fork, a sealed fork and a narrow barrier. The first attempt to bypass the northern pocket travelled about 1.2 km including turns and detours, but reached only 243.0 m of separation from the truck. In the last 19 seconds the guide issued no walking input while looking for an exit. The character stayed on clear, supported ground. A recent rejected probe labelled the failure `Wall`. The test stopped on lack of progress. It provides no evidence of a collision or distance recall.

At `5220a4074c`, when its first search produced a short spur, the guide also checked the northern opening. It used a 2.5 m grid approaching the fork and kept all collision, distance and timing limits. The kilometre test sends walking controls through the regular motor. Only the route selection changed. Short walks and the comparison climb use separate guidance. The walker covered about 1,108 m along the route but reached only 908.3 m from home. Two retreats failed to find an exit. The last rejected probe was a clearance check. We could not infer the cause of the stall from that label. We excluded the run.

At `2bd8ce438f` we turned northwest earlier, around 615 m from home. This reached a high ridge. We traced 1,278 m of walking but only 788.3 m of separation. All 3,092 samples showed the walker on the ground. The guide backed up four times and then stopped. We excluded this run too.

At `7d986919cd` the eastern search gave us eight directional reports per plan. We traced another 1,451 m of walking. The player reached 910.0 m of separation with no recall in 3,664 grounded samples. In the last 19 seconds the player was backing out of a tight spot. The last rejected probe reported a wall. Each of the last ten searches exhausted its 4,200-edge budget while it still had routes left to explore. The survey found a connected point at 987.6 m. We credit only the distance actually walked and excluded this attempt.

We also tried parking before the walk using ordinary reverse controls. In the Guest truck’s lane the four stops were 7.20, 14.47, 18.28 and 18.29 m south of the start. The final attempt advanced only 4 mm. Both clients agreed that the vehicle had barely moved. The [parking test](../live/Local/Proof/TraverseTrial.ps1) stopped before exit, with no walking credit.

In the Host truck’s lane the fifth stop put the vehicle 23.38 m south of its original position. The sixth reverse advanced only 2 cm. Neither parking attempt qualified for the initial 32 m setup. For the next attempt we used the measured fifth stop as a separate departure point. The [test](../tests/Foot/README.md) verifies each stop in both games before the walker can get out. The 1 km target and return check both start from the new parked truck. The approach earns no walking distance.

On the first five-stop run, the Host walked 1,199 m along the trail and reached 1,000.39 m from the truck. Guest drove 7.24 m during the hold. After 938 m walking back, Guest's game reported loss of focus and paused. The walker was still on foot 222 m from the truck. The paired test stopped immediately. We excluded the incomplete run.

### Windows installation and simulated disconnects

A separate Windows PowerShell 5.1 replay started with the previous 0.4.0 release DLL. It covered an update, an interrupted copy, a locked mod, restoring the backup and disabling and re-enabling the loader. The loader and Wheel Tuning survived those tests. The [Windows installer fixture](../tools/Test-Installer.ps1) now repeats the update with a synthetic 0.4.0 assembly. It requires a no-write refusal when the MelonLoader proxy is disabled, an exact backup on retry, preserved custom settings and an unchanged second install after restoring Wheel Tuning. The new proxy check reads the file structure without loading code. It cannot determine whether an arbitrary custom loader works in the game.

The extended [linked harness](../tests/Linked/Program.cs) at `d7a75e7c11` ran 1,024 simulated trips, 512 per driver. The starting seeds were 303015, 304559, 748221 and 241226 with 128 trips per driver per seed. Across 336 simulated two-way message blackouts and 1,049,749 stress assertions, the longest delay to stop was 400 ms. We repeated 9,112 messages and dropped 9,713 of 49,232 walking poses. All four seeds reproduced the earlier counters at `7de9d9268d`. The roster stayed connected while the tests interrupted traffic. They measured recovery after message loss. Steam logout and internet reconnect were outside the test. To reproduce the run, build `tests/Linked/Linked.Tests.csproj` in Release, then run `dotnet tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 128 <seed>` once for each seed.

---

# Hill Crew 0.4.0 alpha verification

The Windows x64 target is *over the hill* Steam build `27598189`, MelonLoader 0.7.3, JoofOTHFramework 1.2.0 for Windows (build 2) and protocol 6. Both players need to update. See the [controls](../QUICKSTART.md), [test recipes](PLAYTEST.md) and [one-PC setup](../live/Local/README.md).

## How to match a build

The player DLL that passed the live tests has SHA-256 `c03d430457146c67571ef6d260f6ed147003e3c6a55dfb97d8da081369db4ff2`. Compare that value to `pluginSHA256` in the release's `BUILD.json`. GitHub builds from a clean checkout without a Steam profile, so its own `liveGame` field says `UNRUN`. The signed-in observations below come from this development PC. The public ZIP also includes documentation and commit metadata, which change its archive checksum.

## Original controls and placement

With Hill Crew gameplay disabled, an 82-second solo survey at `4a7b511e4c9540cf39c8b3477ae0419ae9ae6123` recorded the starter truck switching from Orbit to Hood and back. The stock hood anchor was 1.45 m up and 0.75 m forward. It allowed 60° yaw, 30° up and 15° down. The game mapped V to reset, F to feedback, Q to radial navigation, Space to the parking brake and Left Shift to upshift. B toggles the view and T pays out the winch on foot, leaving V and F available to the game.

A second 81-second solo survey on `72c7d9ce683c1f6c280b508c37b3531342f91c18` observed both stock Q actions. The driving map stayed enabled underneath `RadialMenuNavigation`, then `UIWithCameraZoomOrbitAndMouse`. The [Runtime fixture](../tests/Runtime/CrewControls.cs) replays that exact order while E and B are held and requires fresh presses after the menu closes. The truck moved 0.236 m toward a tree under native tension. Cancelling a placement cost nothing. Confirming a valid point spent one charge and created one object. A second placement was unavailable.

A [stock refusal and an on-foot replay](../live/Local/Proof/README.md) on the same revision ran for 63 and 84 seconds. At two obstructed locations, the game's `HasObstacleClearance` check failed for 11 and 12 preview frames. In each run the stock Submit action rechecked that run's cursor hit, left the preview open for cancellation, spent no charge and created no object. This comparison used the native Submit binding. The valid Q placement tests below used E. The only player change after the refusal runs was the help text for seated winching and dropping a loose hook.

## Fast checks and isolated Unity tests

The release candidate ran 4,552 offline assertions, 24 extended linked trips and 23 fixture scripts. The Windows installer suite passed 113 checks, including a saved 0.3.0 configuration and preservation of other mods. The same revision's [development release](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/dev-0.4.0-36.1) matched all six staged files and passed the installer suite after anonymous download.

The two-player Unity course took 107.41 seconds. It logged 6 bootstrap observations, 68 engine observations and 120 paired observations over 980 steps. The simulated link sent 329 packets with 67 deliberate drops. An additional software-rendered pass on a virtual display completed all 3 startup and 34 engine observations in 178.51 seconds, including 120.033 seconds to the last engine observation.

| Fixture | Observed in both isolated players |
|---|---|
| Movement | 2.16 m of backward sprint in 400 ms, one 0.870 m jump while held and a 0.326 m jump under a low beam. Both landed. |
| Eye view | The local head and jacket were hidden. The glove and remote player stayed visible. The local body returned in follow view. |
| Camera obstruction | A wall shortened the camera arm to 0.745 m. It reached 1.653 m on the first clear step and 4.250 m after 30 steps. |
| Independent occupied views | The 77-step course included a 13° pitch, 8° bank and 7° turn. Opposite views reached 1.378 m sideways, with 0 mm of measured drift. A barrier limited travel to 0.795 m. |

The course uses synthetic geometry in Unity with simulated network conditions. Terrain, inventory, the live stock winch and real truck loads are checked separately below. The older 0.2.2 recording remains a historical fixture.

## Two windows on Emerald Lake

On 2026-12-27 UTC the [combined candidate](../tools/Test-Candidate.ps1) passed on `2b5a5bce086a430d5f4f2cd7e81c5bf1452df550` in 1166 seconds. CI, the isolated Unity course and the first cabin run ran in parallel. The nine signed-in sessions shared one Steam account, so each pair closed before the next launched. Each used two instances of the actual game, stock starter trucks, a disposable slot backed up before launch and Fusion Host and Client over local loopback.

The cabin run took 103 seconds, including a 17-second exercise. Both players measured a 1.50 m walk, a 5.61 m ride and 3.20 m of independent guest driving. The largest measured disagreement was 0.001 m. Boarding required no driver prompt. Holding W as a passenger for 1.55 seconds did not move either truck. This trial did not separately test passenger steering. The walking operator could pick up and drop a hook, then return home.

### Movement and sightlines

| Walking player | Walk / sprint | Travel on both peers | Jump height on actor / peer | Time airborne |
|---|---:|---:|---:|---:|
| Guest | 2.15 / 5.40 m/s | 3.381 m | 0.871 / 0.850 m | 622 ms |
| Host | 2.15 / 5.40 m/s | 3.418 m | 0.870 / 0.871 m | 601 ms |

Each player held Space, jumped once and landed before releasing the key. Remote height comes from the replicated body position, which can be outside the observer’s camera. Both trials matched the [short movement replay](../tests/Foot/Test-Controls.ps1). Across ten exits and six drive, hook and passenger interactions, the prompts identified the intended seat or socket. Both players returned to their original truck.

Review covered 32 camera traces with 2,885 samples and the matching private captures. First person hid the local head. B restored the body and a 4.25 m follow view. Both 5.25-second walking sequences recorded 0° of heading drift. On the parked trucks, the driver looked 172° left and the passenger looked 172° right. Both looked down 83° with the camera aimed 134° toward the occupied side. The downward rays hit terrain 1.32–1.35 m from the center line. The other camera stayed forward. All four returned to center.

Branches and grass can obscure the view. A tree marker can project over a nearer truck because cable clearance starts at the selected socket. Only the isolated course tested the camera on a moving truck on a slope.

### Winches, tools and rides

The first two sessions used Q to attach a friend’s truck to a tree. The portable Q sessions placed an anchor through Tools and used the walker's own truck. The next two recoveries used E for exit, pickup and clipping, then R, T and X. Their passenger ride continued with the older boarding, exit and recovery shortcuts. The final two used the older shortcuts (Ctrl+P, native Submit, Ctrl+G, Ctrl+C, `[` and `]`, Ctrl+X) to place the walker’s portable anchor and operate a rear hook carried from a friend’s truck. They validate physical carrying and the stock attachment. The Q and E routes above test the new bindings. All eight routes checked actual stock cable length, tension, vehicle movement toward the attachment, neutral input after release and sustained detachment on both clients. The game handled cable tension and vehicle motion.

The times include game startup and exit. Pulled and paid-out distances are changes in cable length. Toward point measures the change in truck distance to the attachment under load. Driver settle measures the time from local command retirement to a still cable.

| Route | Operator | Truck owner | Time | Pulled | Paid out | Toward point | Slowest driver settle |
|---|---|---|---:|---:|---:|---:|---:|
| Q to tree | Guest | Host | 154 s | 0.596 m | 0.616 m | 0.245 m | 197 ms |
| Q to tree | Host | Guest | 149 s | 0.629 m | 0.574 m | 0.284 m | 218 ms |
| Q to portable | Guest | Guest | 116 s | 0.476 m | 0.490 m | 0.455 m | 215 ms |
| Q to portable | Host | Host | 120 s | 0.525 m | 0.616 m | 0.489 m | 150 ms |
| E to tree | Guest | Host | 128 s | 0.618 m | 0.574 m | 0.246 m | 201 ms |
| E to tree | Host | Guest | 144 s | 0.733 m | 0.560 m | 0.275 m | 168 ms |
| Carry to portable | Guest | Host | 119 s | 0.509 m | 0.588 m | 0.465 m | 167 ms |
| Carry to portable | Host | Guest | 121 s | 0.541 m | 0.588 m | 0.521 m | 184 ms |

The four Q routes matched the intended native endpoints within 0.6 mm. Their points were 2.89–9.50 m from the operator’s hand, beyond physical reach. On both portable Q routes the game charged nothing on cancel, spent one charge on valid confirmation and registered the same anchor in both clients. The depleted item could not be used a second time. Two late cleanup requests after accepted stops produced no motor restart or expiry warning.

Before the E tree pulls the guest stepped 0.86 m away from the line and the host was already clear in the reverse case. The distance from each operator’s recorded position to the cable segment in the horizontal plane stayed above 0.97 m during the pull and payout. No driver throttle was required. The host’s stock winch briefly reported a stall before resuming under load. After release the operator boarded the recovered vehicle. The truck traveled 5.39 m with the host driving and 7.64 m with the guest driving. The passenger traveled 5.37 m forward on the first ride and 7.60 m in reverse on the second. Both players returned to their own trucks. The two logs agreed on ownership and travel. During the ride, only the guest's log showed vehicle input axes, so this trial does not establish matching per-frame input readback. The [held-input regression](../tests/Runtime/CrewControls.cs) also simulates forced recovery with the movement keys held through a menu and a focus change. A forced return under those conditions was not part of this signed-in route.

That clearance measurement applies only to the two E tree pulls. In one rear-hook test the walker's position came within 0.106 m of the straight line between the socket and portable mount in the horizontal plane. The test measures the winch response and does not ensure clearance for the operator. Step aside before applying tension.

All nine sessions closed the game processes and verified the original saves, other mods, configuration, Steam cloud cache and screen settings. The fixtures use Unity input and native menu actions. They do not measure how camera motion feels to a human player.

## Foreground input and cable stops

Three additional signed-in runs used the same player DLL and checkout. The 100-second switch test brought the Guest window and then the Host window to the foreground. Each accepted plain E to exit and Ctrl+Home to return through Unity's keyboard while local input on its peer stayed paused. Both inactive drivers could continue to relay cable commands.

| Focused operator | Background driver | Run | Pulled | Paid out | Truck motion toward tree | Longest driver settle |
|---|---|---:|---:|---:|---:|---:|
| Host | Guest | 108 s | 0.690 m | 0.588 m | 0.259 m | 185 ms |
| Guest | Host | 104 s | 0.597 m | 0.602 m | 0.236 m | 200 ms |

In these two recoveries, driver logs matched 36 host-authorized movement pulses and four neutral pulses. The last positive pulse in flight arrived no later than 24 ms after key release. Neither motor restarted. The game reported a still cable within 269 ms of key release in all four strokes. Driver settle time measures from local retirement to a still cable. All 218 focus and relay observations matched the expected roles. This comparison measures accepted commands on this PC and cannot establish packet loss before the host or performance over the internet.

An earlier live pull on `33ab2c6` took 971 ms to deliver a stop to the other truck. The fix keeps the driver's motor pulse, removes redundant broadcasts for accepted renewals and refreshes identical stationary poses every 400 ms. Moving, turning and changing the carried hook retain the 100 ms update interval. The 400 ms motor timeout is unchanged. The same direct-use route on `9b1c3b9` measured 204 ms for stop delivery and 192 ms for local settling. In the final candidate the same Host-to-Guest pull delivered the stop in 134 ms and settled locally in 168 ms. Frame rates varied across runs. [Stroke](../tests/Net/StrokeTests.cs) and [pose](../tests/Net/PoseTests.cs) fixtures check the message counts and timing without requiring the game.

## Reproduce the release checks

From a prepared development PC with the game closed, a backed-up disposable slot and exclusive use of the desktop, run the following command.

```powershell
./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -Json
```

Use `./tools/Parallel/Read-Field.ps1 -Controls -Json` for a compact progress report. The [focus, switching and stock comparisons](../live/Local/Proof/README.md) run separately. The [parallel workflow](../docs/TEAM.md) describes how to test a change before the full run. Raw traces, game files and screenshots stay on the test PC.

## Coverage limits

This is an alpha for friends. The local pair ran on a single PC with a single Steam sign-in. Separate-PC invitations, WAN latency, physical keyboard and mouse input, controllers, long-distance terrain streaming and vehicle models beyond the cabin trucks need playtesting. The installer checks preserve existing Wheel Tuning files and custom settings. These live runs did not load Wheel Tuning. Replacement of a previously placed anchor with a second charge remains unverified.

---

# Hill Crew 0.3.0 alpha verification

The Windows x64 target is *over the hill* Steam build `27598189`, MelonLoader 0.7.3 and protocol 5. Both players need the same version. See the [controls](../QUICKSTART.md), [test recipes](PLAYTEST.md) and [one-PC setup](../live/Local/README.md). Each player ZIP contains `BUILD.json` with its source commit and plugin digest. Compare the plugin digest to the one below before applying these results to a build.

## What players can do

Players can get out, walk as an articulated human character, board one available passenger seat directly, bring either truck's hook to a tree or a portable anchor and operate it without a driver prompt. The driver retains the wheel. Interactions still require the right vehicle, a reachable point and a current cable. The game controls placement, inventory use, cable load and vehicle motion.

## Measured on Emerald Lake

On 2026-12-26 the [five-session candidate](../tools/Test-Candidate.ps1) passed on the prepared Windows PC with source `1c86743fdca6ab529e9139a37fba3cd8dccbbad2` and player DLL SHA-256 `cb6750bac3580d695ab560d534a8f1fba6f89b0c52e235cfed2cd29bc9832d2b`. Total wall time was 624.1 seconds. The foreground checks and the separate on-foot obstruction check used this same player DLL. The public ZIP has its own checksum because it contains the build metadata and player documentation.

Two actual game processes loaded the Emerald Lake cabin and stock trucks under a single signed-in account. They ran Fusion Host and Client over private loopback on one PC. Each run backed up the disposable profile, checked the two game views and closed both processes. Saves, installed mods, configuration and the Steam Cloud cache were unchanged. The launcher restored the screen settings.

**Cabin.** Guest walked 1.53 m, boarded without a driver action and could not drive from the passenger seat. Host measured 5.60 m together and Guest measured 5.59 m. Guest exited, picked up and canceled the hook, returned home and drove 3.20 m independently.

### Four loaded recoveries

In each row the other player handled the line on foot. The two tree recoveries continued through direct boarding, a ride, exit and return. The portable runs tested cancellation and a new placement before the recovery. H and G denote the Host and Guest observations.

| Driver | Point | Length before, in, out | Toward point | Slowest driver stop | Clear samples H / G | Passenger H / G |
|---|---|---|---:|---:|---:|---|
| Host | Tree | 7.59 → 6.98 → 7.59 m | 0.2433 m | 166 ms | 13 / 12 | 5.63 / 5.63 m |
| Guest | Tree | 2.45 → 1.58 → 2.32 m | 0.3257 m | 235 ms | 13 / 12 | 8.21 / 8.21 m reverse |
| Host | Portable | 9.64 → 9.16 → 9.79 m | 0.4190 m | 132 ms | 12 / 12 | Separate ride run |
| Guest | Portable | 9.67 → 9.11 → 9.85 m | 0.5245 m | 194 ms | 12 / 13 | Separate ride run |

A pass requires a shortening cable under positive tension, motion toward the selected point above measured parked drift, zero throttle, payout and stable neutral. The driver stop is measured from the driver's own receipt of neutral. Travel time to a remote driver is checked separately. After detach each process must remain clear for at least one second and 25 simulation ticks, without counting repeated client ticks twice. The once-per-second attached-cable refresh is covered by a late-discovery regression. It does not repeat a button press.

The cabin took 101 s. The four recoveries took 125 s, 145 s, 124 s and 128 s in table order.

### Switching windows

The exit and return test verified Guest, then Host, in 79 s. Two additional pulls started in the driver's window, then selected the walker's window for the rest of the recovery. We repeated the test with each driver. Local input on the inactive side stayed paused. The game reported its own `GameHasNoFocus` layer over `Driving`. The active player reeled in, paid out and detached both times. Measured truck motion was 0.237 m and 0.339 m with Host and Guest driving, respectively. The winch stopped within 201 ms and 203 ms of the respective driver's receipt of neutral. The Guest driver received neutral after 428 ms and 343 ms. The server saw the two stops after 505 ms and 450 ms. The simulated lost-input deadline below measures local behavior after the last input.

One earlier approach brought the helper within 0.73 m of a trunk. The mod lost valid footing and returned the helper home. The successful retest used shorter final steps and stopped as soon as the game offered the point, about 1.46 m from the trunk. Leave room around the hook. The safety return remains enabled. The exact cause of the footing loss is unresolved.

## Single-player reference

The [stock exercises](../live/Local/Proof/README.md) observed the game with Hill Crew gameplay disabled. They used earlier instrumented builds to establish a baseline. The tree observation ran on `58d9ae6415` in 75 s, the portable observation on `710e2d6f4e` in 73 s and the obstructed preview on `56e1fa34a8` in 59 s. Stock tree and portable runs moved the truck 0.239 m and 0.325 m respectively under positive tension. Those distances belong to the reference starts. The paired tests use independent starts and check a shortening line, tension, displacement above baseline drift, extension and a neutral hold after each stroke.

| Check | Observation on build 27598189 |
|---|---|
| Tree | The game supplied a point through the terrain tree list. A collider was unnecessary. The socket passed to the stock attachment method was in truck body space. |
| Portable | The hook could hit a child collider above the registered kinematic body. Converting the local offset back to world coordinates resolved the endpoint. The observed offset of about 0.943 m is fixture data. |
| Cancel and confirm | Stock and both on-foot assignments started with one available and one equipped. Cancel kept those counts and created nothing. Confirm consumed one use, left one equipped and registered one object. A second placement was unavailable. |
| Obstruction | At an obstructed cursor hit, the game failed its clearance check and cleared the target. The solo and walking runs observed 11 and 12 rejected preview frames respectively. A real Submit failed in each, the preview stayed open and cancel left the charge and registry unchanged. |

The [offline replays](../docs/LIVE-REGRESSION.md) cover ambiguous targets, changed bodies, a repeated guest physics tick with a new control message, predicted detach rollback and a late peer discovering an attached cable. Live measurements require fresh sessions.

## Other coverage

| Check | Result |
|---|---|
| Offline build | 1,291 assertions, 24 extended linked trips, 17 fixture scripts and six verified assets. The synthetic fixtures include 429 route checks and 58 installer checks. |
| Additional linked stress | 512 simulated trips, 128 per seed. P1 drove seeds 303015 and 304559. P2 drove seeds 304441 and 305985. All passed with 524,856 stress assertions and a worst simulated input cutoff of 400 ms for each driver. |
| Isolated Unity lab | 6 boot, 52 engine and 120 Duo checks with 477 packets. Both driving assignments ran on the isolated test connection across 980 steps. |
| Local assembly bindings | 138 reference hashes and 21 members checked, typed build passed. |
| Source ZIP | A fresh extraction built with the pinned SDK and loader references reproduced the exact player DLL and passed all nine managed suites without the game installed in the build folder. |
| Installer | Tested in temporary game directories, including repeat installs, upgrades from 0.2.3, settings preservation, backup and conflict handling. An explicit test folder worked in PowerShell 7 and Windows PowerShell 5.1. An invalid folder stopped installation. A stand-in for Wheel Tuning checked file preservation. |
| Repeat cabin run | A clean `7b32748b23` build repeated the signed-in cabin test in 105 s with the same DLL. The two windows measured 5.62 m and 5.61 m together, then 3.20 m independently. The offline and isolated lab gates ran concurrently and passed. |
| Window switch | Passed in 79 s on `93bcda295c` with the same player DLL. |
| Focused walker with Host driving | Passed in 117 s on `8ccd935ffa` with the same player DLL. |
| Focused walker with Guest driving | Passed in 116 s on `bad8514bb4` with the same player DLL. |
| Obstructed placement on foot | Passed in 90 s on `ebbbe02c29` with the same player DLL. |

The hosted build reports its own results. It has no game installation and labels live checks `UNRUN` in `BUILD.json`. Earlier recorded traces use a different plugin and only count as replay.

## How to repeat

Use a clean checkout. Run `./tools/Invoke-CI.ps1` for the offline gate. The [team workflow](../docs/TEAM.md) lists the smaller checks for each change. For a fresh live run, first set up the [isolated lab](../live/README.md) and [signed-in pair](../live/Local/README.md) with a backed-up disposable slot 5. Close the ordinary game.

```powershell
pwsh -NoProfile -File ./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json
```

CI, the Unity lab and the first game pair can start together. Each signed-in pair has exclusive use of the desktop and profile. Check progress in another shell with `./tools/Parallel/Read-Field.ps1`. This reads saved observations and does not launch another game. For a focus change, also run `./live/Local/Start.ps1 -FocusCheck` and the two [foreground winch checks](../live/Local/README.md).

## Remaining playtests

A second PC with a separate Steam account is still needed for online invites, real network delays and simultaneous human steering and winching. The starter kit has one charge, so replacement with multiple charges is untested. Other vehicle interiors, controllers, long-distance streaming and gameplay with Wheel Tuning are unverified for 0.3.0. The route runner sends Unity inputs inside the game. Window selection was tested on the desktop.

<details>
<summary>Earlier 0.2.3 and 0.2.2 results</summary>

## Hill Crew 0.2.3 alpha verification

The test target is Windows x64, *over the hill* Steam build `27598189`, MelonLoader 0.7.3 and .NET 6. See [QUICKSTART](../QUICKSTART.md) for installation, controls and removal. The release ZIP's `BUILD.json` gives the exact revision, plugin digest, test counts and binding status of that archive.

## Two signed-in windows on one PC

On 2026-12-26 the [local field fixture](../live/Local/README.md) ran two independent game processes with one Steam account and a Fusion host bound to `127.0.0.1`. The production DLL SHA-256 was `0116F6F6637A8C7FC27A2AC11018E7E86DF709079E64DC608856FBFCE4F5EC9B`. These figures describe an observed run. Hosted CI reports its own live status separately.

| Check | Recorded result |
|---|---|
| Map | Both clients entered Emerald Lake with two visible seated players and two dynamic trucks on the server. |
| Boarding | Guest walked 1.40 m and boarded after Host approval. Guest throttle moved neither vehicle while riding. |
| Movement | Host and Guest both measured 5.61 m for the ride and 3.20 m for the independent Guest drive. Maximum truck disagreement at the two stopped checkpoints was 0.005 m. |
| Hook | Guest exited, picked up a free hook and canceled it. Both views confirmed each change before Guest returned to the original vehicle. |
| Selection | A separate focus run selected Guest, then Host. Only the selected window accepted the in-process Unity exit and return commands. The other driver stayed seated. |
| Time and cleanup | A pinned launch took 60 s to readiness and 82 s through shutdown. The route took 18 s. Saves, mods and Steam Cloud cache were unchanged. Eight display settings were restored. |

The focus check uses Unity keyboard events. External automation taps were unreliable. Test physical keyboard and controller feel during manual play. Public lobby joining, latency between PCs, real hook attachment, payout and pull under load remain unverified.

## Earlier 0.2.2 evidence and offline coverage

| Check | Result for this development target | What it establishes |
|---|---|---|
| Private snapshot | 138 files verified against the capture manifest. Three loader libraries match the pinned release byte for byte. | Repeatable local reference set independent of the current play installation. |
| Member lookup | 21 expected members present. | Required names exist. |
| [Typed API checks](../tools/Bindings/Probes.cs) | Seven groups compiled with zero warnings and errors. | Session, input, seats, walking, winch, anchors and UI calls match the checked signatures. No game code runs. |
| [Managed Harmony callbacks](../tests/Callbacks) | PASS | The pinned Harmony library applies a postfix to our fixture, edits a local outgoing sample, changes to one fallback on a simulated failure, and removes the patch. |
| [Runtime simulation](../tests/Runtime) | PASS | Keyboard and overlay, mixed control modes, water depth, tree and ground-anchor identity, menu, focus, vehicle loss, interrupted projections and unloading. |
| [Two plugin instances](../tests/Linked) | PASS | A simulated host and guest exchange serialized messages, swap driver assignments, handle denial and acceptance, walk, board, clip, operate, detach, disconnect and rejoin. Both clients advance and dispose the split player iterators. A five-second silent link restores passenger controls. |
| [Module suites](../tests) | PASS | Authority, command expiry, motor override, exits, visual motion, seat ownership, hook range and inventory state with synthetic data. |
| [Isolated Unity](../live/Evidence/recorded/Engine.json) | PASS, three Boot checks and 26 Engine checks | Unity 6000.0.75f1 under Wine, actual IL2CPP input structs, virtual keyboard, collision, avatar and moving seat, rendered line geometry and teardown. Both batch and virtual display modes passed. |
| [Signed-in scripted solo](../live/Evidence/recorded/Solo.json) | PASS, 11 milestones | Windows, Emerald Lake starter truck, Wheel Tuning 1.5.0 loaded. A real session, new outgoing input, visible rig and matching hand, exit, hook pickup, cancel, walk and return to driving. |
| [Two local Unity players](../live/Duo/README.md) | PASS, two independent Boot and Engine runs plus 60 Duo checkpoints per process | Two game executables, local test connection, both driver assignments, virtual controls, hook and seat decisions, synthetic winch and link recovery. Online joining and real vehicle replication remain field checks. |
| [Live stock cable and two PCs](PLAYTEST.md) | UNRUN | No clip candidate was available at the spawn. Actual attachment, pull, payout, release, load, passenger travel, remote consent and reconnection need further playtests. |

The [public HillNet API](https://github.com/Jeffrharr/JoofOTHFramework/blob/master/HillNet.cs) informs channel registration, discovery, messages and ticking. The linked tests simulate the framework. Observing an installed gameplay mod load during the solo smoke test establishes only that configuration and route.

## Recorded runs and regression

The two recordings identify the same SHA-256 for the production DLL. The raw logs, game installation, profile and test assemblies stay private. For any release compare `recorded.samePlugin` in its `BUILD.json` before applying these observations to that build. Each hosted invocation performs offline verification and labels fresh live tests `UNRUN`. See the [live test guide](../live/README.md) for repeatable commands and the boundaries of each test.

- With two local game processes, the headless route and the slower software-rendered route each ran 980 synchronized steps. The pair exchanged 537 Hill Crew packets including 234 poses. The test intentionally dropped another 101. Both traffic digests matched across the two processes. These counts describe the verified run and can change with protocol updates.
- Two early attempts with software rendering ended before completion. One guest exited with code 9 before initialization. The next trial timed out after 53 of 60 checks per player. Separate displays at 640 × 360 and an extended deadline passed in 324.4 seconds. A deliberate guest interruption in a separate trial reported player 2, exit 137, a failed pair and successful cleanup.
- The isolated batch invocation took 56 seconds including startup. Its engine milestones spanned 7.55 seconds. A windowed attempt exited before the probe started with code 9. A separate windowed trial passed in 81.9 seconds. The lab reports startup exits and missing checks separately.
- The successful signed-in trial took 12.5 seconds from Staging through return, including selection of the unlocked cabin. The probe recorded 57.7 seconds from load to return. The game-local keyboard exercised Enter, Ctrl+E, Ctrl+G, Ctrl+B and Ctrl+J. Scripted axes took the walker about 2.1 m from the door and back. This did not test a physical controller or wheel.
- [Runtime replay](../tests/Runtime/RecordedTrip.cs) uses the recorded action intervals on a flat fixture. It derives nine session and gameplay milestones through the same passive observers. Unity boot and the first frame stay outside managed coverage. The test rejects missing milestones, reordered actions, a clip when no anchor is available, or a failure to restore steering.
- A local comparison on the same pre-release revision and warm tool cache took 110.8 seconds with one worker and 32.2 seconds with eight. Both ran 978 managed assertions, 24 additional simulated trips, 40 installer checks and 11 fixture scripts. The Windows and source archives matched byte for byte. Timings depend on the machine.

## Findings applied to the build

- In the Unity lab, the character could move 0.8 m through a wall on the default layer. The walker now tests capsule clearance along each step in increments of at most 7.5 cm. Terrain and real vehicle variations remain field checks.
- On the starter truck the winch lives on a child component. Resolution now checks the nearest vehicle and any available owner references before use. The managed fixture exercises conflicting and missing owners.
- Ctrl+F opened the game's Feedback screen. Boarding now defaults to Ctrl+J. The old stock layout migrates in memory. Explicit custom shortcuts remain under player control. Both simulated driver roles also check that the former default never requests a seat with the new layout.

- The local input callback is `VehicleInput.Fusion_INetworkRunnerCallbacks_OnInput`. Its second argument is a Fusion `NetworkInput` value. The mod uses typed `TryGet` and `Set`, preserves unrelated input, and avoids resimulation. A missing callback or incompatible projection moves to one fallback at a time. The `GetFrameInput` fallback is solo only.
- IL2CPP exposes `ActivePlayers` through wrappers. The generic iterator supplies `Current`. Its separate non-generic and disposable projections expose `MoveNext` and `Dispose`.
- The winch candidate method takes the socket, a camera-filter flag and a unit camera direction. An empty addition count still requires checking the current list. The vehicle owner repeats range, collider and identity checks against local objects before selecting a point.
- A registered portable anchor can be clipped after ordinary in-game placement. Replacements at the same position must receive a new ID. No walking action spends inventory or calls a placement RPC.
- The water registry reports surface altitude. The mod subtracts ground height and refuses invalid or deep water. The layer-based query remains available if the registry binding is absent.
- An interrupted game read ends the old session, drops control grants and restores local controls before retrying. A passing simulation cannot establish how the native camera or a missing vehicle responds.
- A blackout could previously lose the only cancellation message and leave a stale operator on one peer. Packet format 4 compares existing grants every 250 ms and retires exact mismatches. Checks cannot issue commands or keep a motor running. A reapproved operator must release a held key before a new press can move the cable.
- In 0.2.0, stress seed `241226` exposed a visual mismatch at simulated time 3,093,025 ms. The driver could receive a pickup decision while still drawing empty hands until a new movement packet arrived. The 0.2.1 animation uses the accepted hook decision and cable readback. The linked suite drops all movement packets across pickup and cancellation for both driver roles. It checks the hands before movement resumes.

## Extended multiplayer test

The [stress test](../tests/Linked/Stress.cs) uses two copies of the managed fixture at a 25 ms timestep. Commands arrive in order after one to four ticks. The simulator duplicates about 5% of commands, loses about 20% of poses, alternates which player updates first and discards all messages during every third pull. It leaves the operator's key down after contact returns. The driver must keep steering, the passenger must never generate the driver's winch signal, and fresh control requires a new approval.

| Case | Trips | Full outages | Longest observed cutoff |
|---|---:|---:|---:|
| Host driving, guest with tree hook | 360 | 120 | 400 ms |
| Guest driving, host with pre-placed anchor | 360 | 120 | 400 ms |

Each row combines two runs of 180 trips. The cutoff measures simulated time since the test cut the link. Real network latency, winch force and rope behavior need separate measurement. The standard build repeats three trips per assignment. Hosted packaging adds 12 per driver. The two stress scenarios count once each in the standard suite total. The per-frame checks in the long run are separate.

After a full build, run the longer version in the checkout with the private SDK.

```powershell
$dotnet = Join-Path (./tools/ToolPath.ps1) 'dotnet/dotnet.exe'
& $dotnet ./tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 180 748221
& $dotnet ./tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 180 241226
```

## Reproduce locally

Use the commands in the [build guide](../README.md) for the self-contained offline suites. With an existing verified snapshot, the following commands run entirely in the Git checkout. They do not read the current Steam build or use the live game directory.

```powershell
$cache = Join-Path (git rev-parse --path-format=absolute --git-common-dir) 'crew-refs'
$key = (Get-ChildItem $cache -Directory -Filter '27598189-*' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).Name
./tools/Test-Bindings.ps1 -SnapshotKey $key
./tools/Stage.ps1 -SnapshotKey $key
```

The private snapshot stays in the development checkout. On another machine use the SDK and pinned loader references to build from source. Without a snapshot, `./tools/Stage.ps1` records the binding check as UNRUN. The package verifier rejects extra entries and checks all five payload digests against `SHA256SUMS.txt`. The Git archive supplies the source for the same commit.

## Next live checks

Repeat the [solo trial](../live/Native/README.md) for changes to the local input or vehicle paths. For new field coverage start at a reachable tree and then a pre-placed ground anchor. Use the [two-PC trial](../live/Paired/README.md) in both driver roles, including a lost stop, rejoin and travel away from the parked vehicle. Check cab alignment, the camera, terrain streaming and controller behavior separately.

</details>
