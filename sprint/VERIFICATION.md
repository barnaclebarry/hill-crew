# Hill Crew 0.5.0 alpha verification

Use both copies of *over the hill* on Steam build `27598189` for Windows x64. We tested MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 (Windows build 2). Both players need the same Hill Crew build and protocol **7**. See the [controls](../QUICKSTART.md), [installation](../README.md) and [local pair](../live/Local/README.md).

## Match the build to the tests

**Local validation in progress. The public stable installer still serves the previous release.**

The tested DLL has SHA-256 `30ebfc8e7771a945afb334f1b164034b07805ab4efad987fadf0034d21b58b93`. Compare `pluginSHA256` in the published `BUILD.json` with this value. The ZIP also contains documentation and the Git revision. Its checksum changes when GitHub packages the squash merge. The hosted job has no Steam profile. Its `liveGame` field stays `UNRUN` even when this separate local record covers the same DLL.

## What the game did on its own

In two seated reference runs at `bc5153afac`, both starter trucks were active on Emerald Lake. With Host and Guest taking turns on the stock winch, the owning vehicle reported 0.468 m and 0.463 m of reel travel. Both runs paid out 0.616 m. The trucks closed by 0.414 m and 0.408 m under tension. The idle comparison changed by less than a millimetre. Both clients saw at least 16 detached observations. These are reference measurements for the [tow comparison](../live/Local/Proof/README.md#recovery-routes).

The new interaction layer identifies both live truck mounts and asks the game to attach. Native attachment, tension, vehicle motion and placement inventory stay with the game. The carried rope animates a loose end without applying a force. Screen-facing rings, gloves, character motion and the remote are Hill Crew presentation.

## Regressions from development

- An unsupported object near a native truck socket could leave the operator with a visible choice that the owner refused. The [vehicle tests](../tests/Hooks/VehicleTargets.cs) reproduce it for both drivers, withdraw ambiguous points and bring them back after the obstruction clears.
- The walker could be in reach of a socket almost 81° to the side while the ring lay outside the frame. [Control tests](../tests/Runtime/CrewControls.cs) put the target behind the eye, at the edge, outside the image and back in view. The same projection now governs the ring and E. Q retains its separate cycling path.
- The capsule met a steeper bank before the centre ground ray crossed the seam. [Movement tests](../tests/Foot/MotionTests.cs) replay the measured 27° to 48.4° and 43.5° to 46.4° transitions. A supported neighbouring surface can change the clearance calculation. The complete capsule must still fit.
- The supervised distance test took a 27-second detour without gaining radius. [Navigation tests](../tests/Foot/TraversePathTests.cs) exercise a 120 m inward turn and repeated replanning from a standstill. Only new measured waypoints on an outward route count as motion. Arrival still depends on actual separation from the home truck.
- In two development runs, the walker still saw a loose hook for two samples after the truck reported a stock cable. The projected rope now reads its source on every draw. A busy menu alone leaves the hook in hand. The [runtime replay](../tests/Hooks/RuntimeTests.cs) checks delayed crew messages, a cached aim point and a reverted attachment. The [live scorer](../live/Local/Proof/HandsTrial.ps1) checks the independent stock flag for the right truck and generation.

## Tests on the player build

The rendered single-client Unity lab at `e79b4d10e0` passed 3 boot and 34 engine checks in 150.69 seconds. The lab used the real renderer on a private virtual display. The remaining game trials used two signed-in game windows on one Windows PC, connected over loopback on Emerald Lake. We used disposable slot 5 and checked the saves, normal mods, Steam Cloud cache and screen settings after each run.

At `30bf424cc0` the local offline suite passed 5,162 assertions, 24 extended linked trips and 29 script fixtures. The separate isolated pair passed 6 boot, 68 engine and 120 linked checks in 97.1 seconds. The Windows installer at `7de9d9268d` passed 128 checks. That change affects the installer and its test only.

The first signed-in pair boarded and shared one truck for 5.60 m. The second driver travelled 3.20 m. In the first hill run, a walker climbed 4.30 m up a measured 46.4° bank and returned on foot. The truck stopped 1.384 m across the measured line. That misses the 1.35 m limit, so the comparison was rejected.

The earlier 250 m round trip and two full hill comparisons used a development DLL without the final fix for the loose line. Keep using the current stable release until this candidate has its own complete signed-in checks.

## Character and capture review

The [original Trail rig](../art/Character/README.md) uses 55 transforms, 18,558 vertices and 26,248 triangles. The new full-size figure and first-person gloves share their material palette. The third-person capture showed the stitched back patch, boot silhouette and elbow patches above and through the grass. In first person the glove held the hook shank. The remote showed a moving thumb over the two motor buttons and a separate index movement on release.

In a development comparison with the same walking role as 0.4.0, the camera callback ran 316 times over 5.25 s versus 314 on the prior release. The 95th percentile interval was 31 ms for both. Callbacks cannot establish displayed frame rate or GPU cost. The field captures and skin samples cover a limited set of poses. They cannot establish continuous foot planting or a perfect fit to every interior. Close branches can obscure the cable and remote, especially beside a standing pine.

## Repeat the checks

Use the [team procedure](../docs/TEAM.md) on a clean reviewed revision. The offline command is `./tools/Invoke-CI.ps1`. The complete local command is `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -Json`. Run the [focus and long-distance checks](../live/Local/Proof/README.md#recovery-routes) separately. Keep game files, captures, logs and saves private.

**Coverage limit.** The loopback pair tests two real game clients and two moving vehicles. A second PC, Steam invitations between two accounts, a late join over the internet, other maps and every vehicle or equipment combination remain unverified. Only points the game exposes and the mod can resolve unambiguously are offered.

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
