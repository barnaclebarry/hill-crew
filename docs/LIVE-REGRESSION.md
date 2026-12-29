# Turning live observations into fast regression tests

Start with a question the game can answer. For example, when a player cancels placement, what does the original game do to the item, selection, and existing anchor? Observe that before deciding what a test should expect.

## Check the release package

Use `./tools/Test-FieldReceipts.ps1 -Directory artifacts/candidates/<id>` to recheck a finished baseline without relaunching a game. It compares all 18 final route reports with their original local verdicts. It checks distinct trip IDs, builds, exits, the display and the changes recorded for saves, slot 5, installed mods and Steam Cloud. For a completed group from `Test-FieldCases.ps1`, append `-CaseDirectory $slopeFolder,$impactFolder` using the directories under `artifacts/field-cases`. Combine this with `-Run $first,$second` for stand-alone trip IDs. Each group must end with a fresh pass. The reader checks both fresh and restored logs against the group receipts and original game records. Each trip counts once across the baseline, groups and stand-alone runs. The game and plugin must match even when observer code has changed. Inspect each route’s feature measurements separately. Keep the original closed trip folders on the test PC until review is complete.

After reviewing the signed-in trips, run `./tools/Record-TestedBuild.ps1 -Directory artifacts/candidates/<id>` and commit the small build record. Use `./tools/Test-Candidate.ps1 -RunLab -RequireTestedPair -Json` on the proposed release commit. This checks that the packaged DLL matches a reviewed local pair on the target Steam build. Plain `-RunLab` also works on a new build before the first signed-in run.

Read `matchesReviewedPair` for that package check. The separate `matchesRecordedPlugin` compares the DLL to the older replay fixtures in `live/Evidence/recorded`. A lab run alone leaves `signedIn` at `UNRUN`. Only a new game run can measure a new route.

## One case, from play to CI

1. **Establish the reference.** On the approved disposable setup, run the ordinary single-player action with the mod's gameplay overrides inactive. Record the build, equipment, starting state, action, observable outcome and any side effects. Include refusal and cancellation. For behavior unique to Hill Crew, use the agreed co-op rule and observe both players in a real game. Keep the source of a rule explicit.
2. **Change one thing.** Repeat through Hill Crew on comparable terrain with the same equipment. Identify the first point at which inputs, stock decisions, side effects or the two views disagree. The coordinator owns the signed-in sessions. Other workers can use synthetic ports and the isolated lab while waiting.
3. **Reduce the failure.** Retain only the necessary inputs, roles, relative times, stock responses and expected observations. Replace identities with roles and positions with relative distances. Record a failing test against the old behavior when fixing a bug. Compare actual observable outputs independently of the method under test.
4. **Replay and vary it.** Drive the production module with a test port and a simulated clock. Start from the observed case, then change one variable at a time. Try both roles, repeated or delayed messages, a replaced anchor, refusal, an input release and a missing update. Use deterministic seeds and report the failing seed. Label generated variants as synthetic. A trial that has no stock attachment is missing a prerequisite for a pull test.
5. **Verify at the right level.** Run the fast test on each edit. Use linked mod instances for authority and packets. Use the isolated Unity lab for engine bindings, transforms and input. On a reviewed candidate repeat the original field action, including the failure case, with the same production DLL as the package. Recheck live after an affected change or game update. A changed stock result calls for investigation before updating the fixture.
6. **Keep the result.** Commit the regression and its smallest reviewed reference together. Include its originating observation, command, remaining live check and evidence status in the PR. Link fresh results in [the verification report](../sprint/VERIFICATION.md). Use [the evidence format](../live/Evidence/README.md) for supported recordings. Keep raw logs, local paths, accounts, room codes, saves and generated game assemblies private.

## Existing example you can run

The [solo recording](../live/Evidence/recorded/Solo.json) on build `27598189` records 11 milestones over 57.724 seconds. The interval from exit to hook pickup was 588 ms. Cancellation followed 444 ms later. These intervals reproduce one trip. They set no timing requirement for the game.

[RecordedTrip.cs](../tests/Runtime/RecordedTrip.cs) uses those offsets with a virtual clock, a child-mounted winch, no nearby target and flat terrain. It feeds the mod inputs for exit, pickup, cancel, walk and return. The [People](../live/Checks/People.cs) and [Rigging](../live/Checks/Rigging.cs) observers check the nine milestones that can occur in this harness. The test also asserts zero attachments and checks that steering returns. The loader and first Unity frame require a real process.

On 26 December 2026, five direct runs of the already-built Runtime suite took 316–321 ms on the development PC, with a median of 319 ms for all 59 checks. One build and test invocation took 3.20 seconds. Those measurements describe iteration time on this PC. They exclude game startup and do not establish an equivalent live pass.

| Question | Run from the repository root | Meaning of success |
|---|---|---|
| Is the recording valid? | `./live/Evidence/Replay.ps1 -Suite Solo -Path ./live/Evidence/recorded/Solo.json` | **RECORDED**. The historical format and sequence validate. |
| Does the current code handle those conditions? | `./Build.ps1 -Suite Runtime` | **Offline**. The current mod passed the replay and other projected runtime checks. |
| What happens under packet loss and role swaps? | `./Build.ps1 -Suite Linked` | **Synthetic**. Two plugin instances exercised the communication and authority rules. |
| Would a broken game observation get rejected? | `./live/Local/Proof/Test-Route.ps1` | **Synthetic**. The checker rejected selected missing or inconsistent evidence. |
| Does the real cabin still work? | `./tools/Test-Candidate.ps1 -RunLab -RunField -Json` | **Fresh**, on an authorized prepared PC. Offline CI, isolated Duo and the signed-in cabin route agree on the DLL. The cabin route checks a free hook. |

These suites cover different questions. The current recorder supports reviewed Engine and Solo exports. The signed-in two-window route has its own proof. A cable or inventory trace needs explicit observations and tests before it can become a reusable recording. Do not relabel an existing cabin report as a rescue trial.

## Recovery regression cases in 0.5.0

Use an individual route while diagnosing a failure. [Field commands](../live/Local/Proof/README.md#recovery-routes) use fresh sessions. The combined run shares a single start with CI and the isolated Unity lab, and tests both players before the candidate is published.

| Observed behavior | Cheap regression | Live reference |
|---|---|---|
| The terrain collider can also be a trunk. A stock tree does not necessarily own a separate collider. | `./Build.ps1 -Suite Hooks` checks the in-game height and normal samples, occluded points, separate stump flags and reused vehicle identities. | Compare the independent Tree and Winchable queries with the selected endpoint and load. Check stump, portable and moving vehicle separately. |
| A local drop can precede the peer decision. The glove once retained a hook after the rope vanished. | `./tests/Runtime/Test-Hands.ps1` and `./Build.ps1 -Suite Foot` check delayed approval, matching truck, skipped handoffs, visibility and cable pins. | Inspect the pickup and cancellation in Full, the loose line in TowE, then both contacts on X. Confirm actual reel direction, release and clean stow. |
| A moving torso alone can conceal a frozen or detached rig. | `./tests/Foot/CharacterChecks.ps1` checks contact across frame rates. The Foot suite checks stance drift, stride, side clearance and airborne phases. | Compare glove and boot vertices to rig markers using four distinct Unity skin captures, then inspect the settled first and third person views. |
| A sprint crosses the 60 m motor radius between samples. Distance alone must never return the walker. | `./tests/Hooks/Test-MotorRange.ps1` checks outbound R, T outside and R held on return. `./tests/Foot/Test-Traversal.ps1` covers peer lag, stationarity and the repeated obstruction. | While walking, bracket cutoff with paired readbacks and verify rearming only after a new press. Record distance, terrain support and reason for every return. |
| At a bank seam, the ground under the capsule was 27° and the next contact 48°. | The Foot suite retains the short measured rise and a too-steep counterexample. It also distinguishes a jump from a ledge brace. | Measure a supported ascent, descent, rejection of an over-height probe and the real truck on the same approach. |

## Camera and interaction cases introduced in 0.4.0

The signed-in stock survey captured the starter truck's actual keyboard map and hood anchor on build `27598189`. V resets the vehicle, F opens feedback and Q opens the stock radial. The normal hood camera has a 60° yaw limit and a 15° downward limit. The extra walking and inspection behavior below is specific to Hill Crew. The [verification record](../sprint/VERIFICATION.md) ties the fresh runs to the tested DLL.

| Observation or failure | Small repeatable check | When to repeat in the game |
|---|---|---|
| The installed build exposes a Unity sphere cast whose generated implementation throws. | Run `./live/Local/Proof/Test-Bindings.ps1` with the prepared local cache. Run `./tools/Test-Candidate.ps1 -RunLab -Json` for the buffered cast, incline and clearance. | Inspect the actual side, ground and return frames on both seats when the camera or game build changes. |
| Reversing must leave the view independent of body travel. A wrong truck or inverted pitch can make a plausible-looking angle invalid. | `./Build.ps1 -Suite Seats` and `./tests/Seats/Views/Test-ViewTrial.ps1` replay wrong mounts, focus loss, clearances and altered traces. | `-Controls -Trial Full` with each driver. Compare the final rendered ray, occupied generation, five-second yaw drift, first person and follow. |
| The local keyboard, Unity simulation and network can advance at different rates. | `./tests/Foot/Test-MotionTrial.ps1` and `./tests/Foot/Test-Controls.ps1` use a held jump, idle intervals and peer samples. | Record both players in the same interval. Require one takeoff, flight, landing, remote motion, no parked vehicle movement and return to each original truck. |
| A tree silently substituted 12 cm from the chosen point could pass the older readback tolerance. | `./Build.ps1 -Suite Linked` replays both roles, stale selection, late substitution and a fresh retry. Also run Host, Hooks and Winch. | Compare actual truck, socket and object on both sides at Q selection and clip. Keep the short-reach E carry separate from cable range. |
| The two direct E actions must precede a physical loaded pull. | `./tests/Hooks/CarryUse.Tests.ps1` and `./tools/Parallel/Test-Candidate.ps1` reject a missing prompt, changing hardware or a reused frame. | `-Rescue -DirectUse -Until Drive` in both roles. Require a native attachment, pull, neutral, payout and release on that same cable. |

## Working together in 0.6.0

To test a tree after somebody else used it, run the following in a clean development checkout.

```powershell
./live/Local/Start.ps1 -Controls -Trial Picker -Driver Host -Standing -RepeatTree
```

Guest uses the host truck first, then Host gets out and uses that same truck. The test opens Q twice per person to check cancellation before confirmation. Both have to reel under load, pay out and detach for a full second in both games. The second choice must match the original truck generation, socket, point type and unique endpoint within 2 mm. A different tree or a stale handoff fails the run. Swap the driver to repeat on the other truck. The fast checks are `./tests/Hooks/PickerTrial.Tests.ps1` and `./live/Local/Proof/Test-RepeatTree.ps1`.

Use the following short sessions to diagnose a changed feature before running an entire candidate. Run each command with both driver assignments and finish every session before starting another. Each starts from `./live/Local/Start.ps1`.

| Add these switches | What the check must show |
|---|---|
| `-Controls -Trial Walk -CabinGear` | Both clients receive real boot contacts and flashlight changes. FMOD provides the 3D channel when Unity audio is disabled. |
| `-Controls -Trial Cabin -CabinGear -Shove -Radio -Navigation` | One grounded impulse with a later physics read, both door edges, a seated lamp, visible passenger map and actual music selection confirmed by both decks. |
| `-Controls -Trial Cabin -Driver Guest -Kit Repair -Repair` | One real kit charged to the walker. The other truck loses damage. The private test initializes a parked truck with controlled damage using the game’s own damage system. It requires disposable slot 5, live supervision and a source checkout. |
| `-Controls -Trial Cabin -Navigation -MapDrive` | Observe the passenger map before and during real travel. Add `-CaptureMap` for a local inset photo. |
| `-Controls -PairShove -Driver Host` | Both walkers brace against the same panel with separate press sequences. Count both contributions on the simulator. |
| `-Controls -Trial Cabin -Ignition -IgnitionAuthority` | Release check. Require one Q gesture and one native server input per change, both clients displaying the same fresh truck and generation, and a physical engine stop and return to idle. Preserve the separate client comparison. |
| `-Controls -Trial Cabin -Ignition -IgnitionDelivery` | Observe both copies of the input bit separately. The trace distinguishes stock client disagreement from owner delivery. |
| `-Controls -Trial Cabin -Ignition` | An outside Q gesture switches only the target truck. Compare its engine and RPM on both clients against the separate `-StockIgnition` control with I. |

On Steam build 27598189, pressing the game's **I** key reached both clients, yet the guest could still say the engine was running after it stopped. In a second test, the host measured 750 RPM after restart while the guest still showed zero. The mod uses a fresh reading from the peer simulating the vehicle for its own wheel and confirmation. It never writes engine state. Keep the stricter stock parity result visible even when both wheels agree. Replay both orders with `live/Local/Proof/Test-Radio.ps1`, `tests/Runtime/CabinTests.cs` and `tools/Parallel/Test-Together.ps1`.

The first truck can appear before its radio finishes loading. Leaving the driver seat must preserve that startup transition. The passenger restores their own pre-entry listening after leaving. The vehicle can report a completed repair without a separate inventory request callback. In that case require the actual button, one host application, both health notifications and both inventory deltas. Reproduce these observations in `CabinTests.cs` and `Test-Repair.ps1`.

For a full candidate, run `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -RunTogether -Json` on the prepared, available desktop. Use `./tools/Parallel/Read-Field.ps1 -Controls -Recovery -Together -Json` to see the first unfinished stage. Keep the local observations in their private run directory. Preserve only the smallest reviewed constants, timings and regression cases in the repository.

## Repeating the short live checks

From a clean development checkout, select only the changed features and driver assignments. The first command prints the planned field flags without touching Steam. The second needs the prepared Windows pair and a free desktop. It opens one disposable trip at a time. A failed trip stops the list.

```powershell
./tools/Test-FieldCases.ps1 -Case TreeReuse,LitWalk,Zoom,Wheel,Shove,Roof,Swim,Trail
./tools/Test-FieldCases.ps1 -Case TreeReuse,LitWalk -Driver Guest -Run
```

Keep CI and the isolated lab running alongside the pair as CPU and memory permit. Use `-Plugin` with the expected SHA-256 to pin the first launch. All later trips must use that same DLL, game build and revision. The runner rechecks both exit codes, the real action measurements and cleanup before writing the compact receipt to `artifacts/field-cases`. Leave the raw game logs on the test PC. Run `./tools/Parallel/Test-FieldCases.ps1` to check the receipt reader without launching Unity.

## What the 0.7 live checks measure

Use the named cases above to check both driver assignments. Repeat the relevant case whenever an update to the game changes the observations.

| Case | Required live evidence | Quick check or follow-up |
|---|---|---|
| Wheel | Both native panels must be visible and ignore pointer input. Compare all eight projected sectors at rest and with Camera selected. The original empty ring passed a pure action check. | `./live/Local/Proof/Test-WheelScreens.ps1` exercises the image and lens checks with synthetic data. Keep actual game frames private. |
| Photo within Wheel | A focused Polaroid screen once started at the eye, then moved 2.59 m onto the parked truck. Verify the actual lens, projected aim and Escape recovery through the whole focused interval. Only the test walker opens it. | `./Build.ps1 -Suite Runtime` replays delayed activation, ordinary aiming, a replacement camera and close. No shutter action is needed. |
| Roof | Reach a measured panel using ordinary jump and walking inputs. Check the rider's contact as the truck moves, then require a free jump carrying the truck's velocity. | `Test-FieldCases.ps1` now checks both rendered tracks automatically on Roof and Swim, including resumed trips. Replay one result with `./tools/Measure-TerrainVisuals.ps1 -Run <closed-run-id>`. |
| Roof presentation | On landing, one observer reported a 425 mm boot gap. Its next packet indicated deck contact while its skeleton still showed the last airborne pose. Capture the remote sample inside the frame dispatch before queued packets advance it. Require a fresh presentation frame, the same truck generation, valid contact, both boots and the measured hip on every scored row. | The replay reports `presentationFrames` and `nextPacketDetached`. A zero count for the former identifies a legacy recording. Do not use that recording to clear a contested landing. |
| Swim | Enter from dry ground, wade, swim over a missing bottom, tread for 30 seconds, change views and return to the entry bank. | Use the same terrain reader for lens and head clearance, stroke frames and water effects. |
| See a partner swimming | `./live/Local/Start.ps1 -Controls -Terrain Swim -SwimWitness -Driver Host` walks an observer down to the water. Require a clear face from the actual camera on the same frame as the saved picture, a swimmer at the measured waterline and an observer with firm footing. Both trucks must remain parked. | In the ordinary test the parked observer may be over 30 m away, with the swimmer outside the field of view. Passing the swim motion check alone cannot establish line of sight. Use `./live/Local/Proof/Test-SwimWitness.ps1` for the fast checks. |
| Opposite shore | `./live/Local/Start.ps1 -Controls -Terrain Swim -Driver Host -FarBank` surveys a connected path beyond the deep point. A crossing needs both dry shores and two verified swims. An entry-bank return alone cannot pass. | `./live/Local/Proof/Test-FarBank.ps1` contains the saved-data checks. |
| Trail and TrailFinish | Ride continuously through the stock gate and an independent waypoint trigger. A finish also needs the game's actual completion, the same passenger in the same seat, one session credit and a visible banner. | The initial selection of a waypoint cannot count as reaching it. The passenger tally does not modify the save. |
| Slow trail approach | Add `-TrailCrawl` only to the [private finish command](../live/Local/README.md). A second route survey may accept a slower dry slope when the normal lane fails. Verify driver and truck identity, a clear nose, three or more loaded wheels and bounded tilt and speed. Stop when any guard fails. | A survey, a partial trail or a timeout cannot qualify as a finish. Keep the first missed gate and last real progress marker for replay. The private forecast samples straight segments. Missing terrain, water or a steep section there cannot predict the result of a driven detour. Only measured forward progress at crawl speed can extend the clock. |

## Cases calibrated in 0.3.0

Repeat the [ordinary game traces and paired exercises](../live/Local/Proof/README.md) on a reviewed checkout when the game build changes. The [verification report](../sprint/VERIFICATION.md) separates those runs from offline results. Repeatable checks run in hosted CI on every branch.

| Observed in the game | What to vary offline | Fast command |
|---|---|---|
| A tree was eligible without a scene collider. The game queried its own terrain list using negative infinity and a zero vector. | Emit the same tree with a second plausible match, missing component, bad range or changed aim. Check socket identity and reject ambiguous targets. | `./Build.ps1 -Suite Hooks` |
| A trigger volume intercepted the Guest’s linecast 1.052 m before a visible socket on a tipped truck. The walking player still saw a gold circle. | Hit the same trigger twice with and without a solid wall behind it. Require a fresh socket on the correct body for E and Q. | `./Build.ps1 -Suite Hooks` |
| During the first pull, the simulated body led the displayed socket by 46.7 mm. The two stock endpoints and player stayed identical. | Reproduce the phase difference. Keep one cable ID, then actually move the slot or replace the player and reject the old input. Check the displayed, physical and local coordinates independently on both clients. | `./Build.ps1 -Suite Hooks` and `./live/Local/Proof/Test-RollSetup.ps1` |
| On the measured portable point the hook hit was about 0.943 m above the registered rigidbody root. The native target endpoint was body-local. | Separate the collider, registered body and hook under a transform. Change one end, replace the registered object or present a different body at the same spot. | `./Build.ps1 -Suite Winch` |
| Stock and walking placement both left the item equipped. Cancel spent nothing. Confirm consumed one use, created one anchor and left no spare. | Replay the actions in order. Change the item, owner, position, cost or registry record. Omit the cancel, duplicate a commit and check against both roles. | `./live/Local/Proof/Test-Route.ps1` |
| An already populated input packet could change even when its setter returned false. Local detachment on a guest could also be predicted for just one tick. | Read back the same packet, require one release edge, preserve unrelated buttons, replace the cable mid-press and replay the rollback. | `./Build.ps1 -Suite Callbacks` and `./Build.ps1 -Suite Winch` |
| When switching windows, the stock map stack changed from `Driving` to `GameHasNoFocus` above `Driving`. A new window can start with just `Driving`. | Exercise both stacks, stale Unity focus, a third app taking focus, a menu on top and a loading screen below the blur map. The inactive keyboard stays paused. Only a current peer stroke may move the cable. | `./Build.ps1 -Suite Linked` and `./Build.ps1 -Suite Runtime` |
| The stock UI retained a cursor hit but cleared its target when the truck blocked placement. | Remove the native obstacle failure, change one cursor sample, remove the Submit event, or consume a charge on cancel. Refuse to score any of these as a verified rejection. | `./live/Local/Proof/Test-Route.ps1` |
| Two guest views of one simulation tick had identical physics and a new control event between them. | Reject backwards ticks, missing inputs or changed physics. Preserve a confirmed control transition while counting a single physical sample. | `./live/Local/Proof/Test-Route.ps1` |
| A short native stall recovered during a pull. A guest driver received neutral later than the host. | Reject a persistent stall, resumed motion, late stop on the driver's clock or a one-frame detach. Require two-peer evidence for release, displacement under tension and both travel directions. | `./live/Local/Proof/Test-Route.ps1` and `./tools/Parallel/Test-Candidate.ps1` |

These distances and timings describe the recorded scene. Keep the genuinely variable values in the samples. A new truck or terrain patch can change them. Recheck physics with `./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json`. Use the small JSON result for a successful run and inspect the local divergence record only for the first failed step.

## What to test next

| Case | Fast checks once the reference is known | Remains a game test |
|---|---|---|
| Plant an anchor | Given a confirmed stock result, check a single stock menu action on the walking player's truck, cancellation, exhausted charges, duplicate handling and late confirmation. Check replacement and item changes against the observed stock behavior. | Actual preview and terrain validity, which player acts, stock item cost, object identity and replication. |
| Operate a cable | Feed attached, slack, stalled, changed and detached observations. Check winch buttons, untouched steering, release and stop. | Stock target selection, true rope movement, tension and truck displacement under load. |
| Lose a control message | For the mod's 400 ms rule, use the last accepted refresh at 1,000 ms. During an active stroke and no intervening event, test samples at 1,399, 1,400 and 1,401 ms. Require neutral from the deadline onward, reject a late command on the retired operation and leave the cable attached. | Check actual release at the driver's sample rate. Keep the [observer tolerance](../live/Rigging/README.md) separate from the logical deadline. |
| Ride and recover | Generate seat contention, blocked exits, stale focus, lost peers, changed trucks and return-home cases. | Character visibility, camera, ground contact, actual input device behavior and terrain streaming at distance. |
| Play online | Vary ordering, delay and drop patterns for both driver assignments in the linked harness. | Invitations, real inter-PC latency, independently operated controls and actual reconnects on two PCs. |

## 0.8.0 · Verify the right truck and seat

Run `./tools/Test-FieldCases.ps1 -Case BrakeDrive,GripMove` to inspect the jobs before using `-Run`. Each driver assignment starts a separate trip. Keep the game, plugin hash and reader revision with each result.

| Case | Fast check | What to observe in the game |
|---|---|---|
| Passenger brake | `./live/Local/Proof/Test-PassengerBrake.ps1` | With the driver’s parking brake clear, let the truck coast. A passenger holds **G**. Match the raw driver packet before the mod, both players’ accepted holds, the lever and the speed drop. Check key-up and the stop in both copies. |
| Grip | `./Build.ps1 -Suite Runtime` | Hold **Z** at the door, then release and board with **E**. The moving test checks a grounded rider losing contact. Hanging from a truck needs a separate observation. |
| Seats | `./live/Local/Proof/Test-FleetDrive.ps1` | Compare every occupant, door, view and release event on one actual truck. Four connected vehicles or a positive cabin scan alone cannot establish a four-person ride. |

The game can apply full service braking at rest when the driver first presses **W**. Check the original driver throttle and zero service-brake command in both recordings. Reject that physical brake after movement starts, during coasting or under passenger braking. Keep the normal feedback key **F** available. On the tested build **Z** is the horn while driving. Recheck enabled actions on foot and in the cab after game updates.

For vehicle-dependent cases, use `./live/Local/Start.ps1` with the flags below in a prepared checkout. Close any other game instance first.

1. Inspect the current model with `-Controls -Garage survey -Fleet 4`. The stopped-run reader in `live/Local/Proof/GarageSurvey.ps1` reports which layouts the game exposed. Keep an incomplete scan distinct from a measured two-seater.
2. To inspect a spare, pass `-Controls -Driver Host -Garage owned:<item-id>` using its observed game ID. No purchase or profile change is part of this test.
3. With a confirmed rear row, use `-Controls -Fleet 4 -FleetDrive`. When testing a spare, include the same `-Garage owned:<item-id>` again. For an eligible pickup, use `-Controls -Driver Host -Garage bed -Terrain Bed`. Record unavailable equipment separately.
4. Compare client frame timing and mod payload traffic with `./tools/Measure-SessionCost.ps1 -Run <closed-run-id>`. The figures cover the connected interval. They do not isolate the cost of the mod from the game.

## 0.9.0 · Separate rider force, injury and exposure

Keep the roof load, bank comparison, ejection and wet swim as separate checks. For the loaded roof and wet swim use `./tools/Test-FieldCases.ps1 -Case LoadedRoof,WetSwim -Run`. Reverse the roles on the same plugin. Keep straight Impact separate with `-Case Impact -Driver Host`. The Guest's straight approach is blocked by a tree and lacks a verified braking lane. Leave that case pending until there is a surveyed approach. Use `-Case BankStop -Driver Host -Run` for the marked sudden stop. A rider simply jumping clear proves no impact.

For the four-way weight comparison start from a clean, fixed revision. Each launch needs the signed-in desktop exclusively. Run this command once with each of **Empty**, **Center**, **Uphill** and **Downhill**.

```powershell
./live/Local/Start.ps1 -Controls -Driver Host -Terrain Roof -RiderLoad -BankLoad Empty
```

Keep the four closed run IDs, the full revision and the SHA-256 of the player DLL. Use them to replay both clients’ wheel and body readings without starting the game. The result reports the roll difference in degrees from the center to the uphill position. It cannot issue a new live receipt.

```powershell
./tools/Read-BankLoad.ps1 -Empty $empty -Center $center -Uphill $uphill -Downhill $downhill -Revision $sha -Plugin $dll
```

Compare roll and left-to-right wheel loads at matched stations. The bank already loads one side of the empty truck. Compare the change with the same truck under a centered rider. A force applied in the correct direction alone cannot establish the suspension response. Standing and hanging require separate evidence.

Run `./tools/Test-FieldCases.ps1 -Case GripLoad,GripHang -Driver Host -Run` for the two kinds of hand contact. The first keeps both boots planted and checks the driver’s door load through a short drive. The second starts with a stationary truck, a dry launch point and a reachable roof edge. Inspect the private first-person frame. Both gloves should curl over the edge. Check the paired hand and boot readings alongside the owner’s wheel loads and confirm release back onto the ground. This second check measures a parked hang. The moving roof test measures a standing rider.

For an independent two-rider comparison, launch `./live/Local/Start.ps1 -Controls -Fleet 3 -FleetHang -FleetThird` on the opposing edges. Repeat with `-FleetStack` in place of `-FleetThird` for two separate grips on the uphill side. The second launch point is measured again under the first rider’s load. Require the grounded approach, both observed takeoffs at reachable lips (9–49 cm), supported palms, full individual forces and two separate releases. Compare the empty, single, double and released readings. Add `-FleetCreep` only to a supported Host drive for a separate moving check.

After closing all three windows, `./tools/Read-FleetHang.ps1 -Run $id -Revision $sourceSha` reruns the measurement against the original motion tracks in seconds. It keeps the original result beside the new measurement. A stopped trip still needs a fresh live pass. `./live/Local/Proof/Test-FleetHang.ps1` exercises the measured hop limits and short second-rider input window offline, including rejected changes of rider, truck and contact.

`./live/Local/Start.ps1 -Controls -Fleet 4 -FleetWeather` lets all four owners step out using E at rest. It compares four wear channels on four body areas for every person from each of the four clients. The report counts matching observations and nonzero channels separately, so a clean coat never counts as proof of mud or snow. Once the trip has closed, run `./tools/Measure-SessionCost.ps1 -Run $id`. This route brackets frame intervals and Hill Crew payload bytes only while the four unseated models and their coatings are present. Timing includes the rest of the game and recorder. It measures the observed PC under load and cannot isolate GPU work or attribute a frame to one material.

### Distinguish wheel spray from rain

Run `./live/Local/Start.ps1 -Controls -WeatherCase Auto` as a separate trip. Both games read the weather twice while the drivers are parked. To reproduce just one condition, replace `Auto` with `Rain` or `Spray`. If the weather does not match, the route returns `UNRUN`. The nearby surface survey can suggest where to walk next. A sampled surface is evidence of terrain only.

* **Rain** keeps both trucks parked. Compare the separate rises for each person in `weather.rain.actors`, then inspect the damp and wet views. Confirm the coat changes while visible from the other game.
* **Spray** puts a crouching observer beside a measured wheel path in dry weather. Check that a stock plume reaches a visible body area, the material changes there, and the other client renders the same update. A pass beside the truck, a particle count or a ray blocked by bodywork is inconclusive.

A coat at 255/255 before entering the water leaves no room to test an increase. The wetting trial stops at camp for that case. Keep the weather and character unchanged. Use the rain comparison when it is raining, then repeat `WetSwim` under a clear sky.

Read the actual paired material state and inspect the private renders. Wet swimming can show water coverage and washing. To claim an observed spray or snowfall, also require that specific event and the receiving character’s response.

## Handoff to the next worker

Keep the case description in its test or a short adjacent note. Use one row per case in the handoff. The release reviewer can follow the link to the full case when needed.

| Case and reference | Inputs and invariant | Fast command and failing seed | Fresh proof still needed |
|---|---|---|---|
| Solo free hook, 0.2.2 recording | Exit, pickup, cancel with no target, walk, return. No clip. Steering restored. | `./Build.ps1 -Suite Runtime`, deterministic | Current game, actual ground and stock hook |

Store the current commit, plugin SHA-256, game build, scenario, roles, elapsed time, pass/fail/unrun status and first failed checkpoint for a live candidate. Keep the private diagnostic path in local handoffs only. Reproduce the exact failing seed first. Avoid dumping full success logs into worker chats.
