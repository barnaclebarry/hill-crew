# Hill Crew live regression

For real co-op on one PC, use the [Emerald Lake launcher](Local/README.md). It starts two signed-in game windows with one Steam account, a private local connection and disposable slot 5. For fast changes use the isolated [Duo fixture](Duo/README.md) or the recorded solo trip. All commands run from a trusted Windows x64 Git checkout using PowerShell 7.2 or later.

**Manual play** uses **Over the Hill - Local Co-op** or [Play-OverTheHill.cmd](../Play-OverTheHill.cmd). Click a window or press Alt+Tab. [Play-HillCrew.cmd](../Play-HillCrew.cmd) opens the separate [practice yard](Play/README.md) with simulated vehicles and Tab switching.

While someone is playing another game, use a prepared cache and reduce the background workload in a dedicated PowerShell process. The example limits CI to one worker and each container to three CPU equivalents. Duo uses two containers. No visible game, desktop input or signed-in slot is needed.

```powershell
$env:HILLCREW_JOBS = '1'
$env:HILLCREW_LAB_CPUS = '3'
./tools/Test-Candidate.ps1 -RunLab -Json
```

The optional per-player CPU limit accepts 1 through 6 and defaults to 6. The launcher verifies the quota before starting each container. Very tight budgets or heavy host load can cause an incomplete run. Retain the failed attempt and repeat on the same commit when resources permit. Only complete matching evidence counts.

**Candidate checks** run offline CI and Duo concurrently with `./tools/Test-Candidate.ps1 -RunLab -Json`. With approval for signed-in testing on a prepared Windows PC, the coordinator can add `-RunField` for the cabin route and a comparison of all three DLL hashes. Reserve the desktop, both private game copies and disposable Player5 for the entire signed-in run. GitHub Actions runs synthetic checks of the field rules.

For a release candidate, run the combined check from a clean, reviewed checkout.

```powershell
./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -RunTogether -Json
```

`-RunTogether` adds a paid repair in each direction and checks radio, remote ignition, passenger map, shove, lights and footsteps during the Full routes. The default distance brings the total to 18 signed-in trips. The cabin route runs once alongside CI and Duo. The launcher then runs each signed-in pair separately. `-RunControls` adds two Full runs with the other truck's winch and a tree, then two Picker runs with the walker's own winch and a portable anchor. `-RunRescue` adds four recoveries covering both drivers and both anchor types. `-RunRecovery` adds four real truck-to-truck tows, two walks and one uphill comparison. A full pass includes a loaded standing tree and a distinct stump, both fingers on X, independent native cable measurements and motor cutoff while the operator stays on foot. Each pair must close and pass its cleanup checks. Run the [stock comparison](Local/Proof/README.md), `-FocusCheck` and `-FocusedWalker` separately. These commands describe required tests. They confer no signed-in result on an untested revision.

Use the [live regression procedure](../docs/LIVE-REGRESSION.md) to decide what to capture, replay, vary and recheck in the game. The [verification record](../sprint/VERIFICATION.md) lists measured results and remaining playtests.

## Repeat a feature on the real map

Preview the named trips first. Add `-Run` to start the signed-in copies on the available desktop. Omitting `-Driver` repeats each trip with both hosts and guests driving. Use PowerShell array syntax from the project root.

```powershell
./tools/Test-FieldCases.ps1 -Case Map,Shove,Roof,Swim,Trail
./tools/Test-FieldCases.ps1 -Case RollHand,RollQ -Driver Guest
./tools/Test-FieldCases.ps1 -Case TrailFinish -Driver Host
./tools/Test-FieldCases.ps1 -Case Map,Shove -Driver Host -Run
./tools/Test-FieldCases.ps1 -Case Roof,Swim,Trail -Run
```

For a release, pass `-Plugin` with the SHA-256 of the DLL from the reviewed package. Each fresh run uses the same commit, DLL, Steam build and game version. The selector stops on the first failed trip. Inspect only that trip’s private log under `artifacts/field-cases/`, then run its name and driver again. Each summary lists fresh trips under `live` and previously completed trips under `rechecked`. Use each receipt’s `runId` to find its private pair of recordings or replay a terrain measurement. This is extra evidence alongside the complete candidate check.

To finish an interrupted set on the same commit, repeat its command with `-Plugin` and `-ResumeFrom` followed by the 32-character field-cases ID. Each reused report must have the original hash, role, action measurements and clean shutdown. The final trip always runs again to confirm the installed game version. A single-case command is always fresh and takes no continuation ID. Omit `-ResumeFrom` after a fix.

* **Map** follows the passenger's marker under a real throttle input. **Zoom** adds a parked 4× → 8× → 4× → 2× → 4× cycle before the moving check. **Shove** measures two independent pushes in one hold.
* **Roof** measures movement, jump and release on a real vehicle. **Swim** requires deep water, a 30-second tread, and a return to land.
* **Trail** requires a real gate and the first paired checkpoint. **TrailFinish** continues through the native finish. The driver’s progress and the passenger’s notifications must agree. The passenger must keep exactly one session credit after the banner fades. Personal rewards remain a separate check on eligible profiles.
* **RollHand** and **RollQ** use Guest as the winch truck. A single test impulse tips the host truck before the operator exits. Both game clients must report that truck on its side or roof at the first loaded connection. The rest uses the usual E or Q route, native winch motor and a sustained release.

### Inspect frame time and network traffic

For a closed `-Controls` trip or fleet survey, pass its private ID to `./tools/Measure-SessionCost.ps1 -Run $id`. Compare equivalent trips on the same machine. Only intervals between two consecutive connected, unpaused samples count. Each row covers one window, including local recording and the work of running several games on this PC. Frame time measures the interval between Unity updates. The median and 95th percentile round up to milliseconds, with `-1` for the overflow bin starting above 999 ms. The maximum includes stalls.

Traffic counts Hill Crew messages and payload bytes after batching, before Base64 and transport overhead. These are sends through the framework. They say nothing about receipt or the total bandwidth used by the game. A fleet observation keeps its original status. To check the counters and report reader offline, use `./live/Local/Proof/Test-SessionCost.ps1`.

### Recheck a completed trial

Use `./tools/Parallel/Test-FieldCases.ps1` without a game to check the selector, evidence rejection and role reversal. The moving map, joint push and roof cases use small values from the signed trials.

For a closed **Controls Full** run, use `./tools/Measure-FieldAudio.ps1 -Run $id`. It joins the same foot and door events by player, sequence and contact type. It counts playback only if both games report a matching unpaused FMOD channel with advancing playback, positive audibility and no virtualization. No desktop or microphone audio is recorded. This verifies mixer activity. Speaker output and sound quality still need a listening check.

For a closer look at a completed **Roof** or **Swim** trip, copy the replay command printed above its final result. The same command accepts multiple private run IDs.

```powershell
./tools/Measure-TerrainVisuals.ps1 -Run $swimId,$roofId
```

The replay reads both stopped recordings. It checks the rider’s body and shadow meshes, then reports camera clearance, strokes and particles in water or foot placement on a moving truck. The visual sample covers all supported movement, including the landing after a jump. It can span more frames than the timed driving leg. A rendered mesh outside the camera frame can still pass its pose check. Keep the raw traces, identifiers and game captures on the test PC.

## Choose the smallest useful test

| Change | Fast check | Fresh test before claiming the behavior works |
|---|---|---|
| One module or rule | `./Build.ps1 -Suite Seats` or the affected suite | Repeat the applicable row below for a behavior change |
| Runtime integration or shortcuts | `./Build.ps1 -Suite Runtime` | Engine keyboard checks and supervised Solo with a free hook |
| On-foot controls, E prompts, Q winch selection or camera views | `./Build.ps1 -Suite Seats` and `./live/Local/Proof/Test-Bindings.ps1` with the prepared cache | Engine, then [Controls](Local/Proof/README.md#controls-on-emerald-lake) with both driver assignments |
| Character, collision, passenger pose or line renderer | `./Build.ps1 -Suite Foot`, `Seats` or `Hooks` | Engine, then Solo for world-dependent behavior |
| Winch inputs, stop, timeout or release | `./Build.ps1 -Suite Winch` and `Linked` | Engine for input bits, passive Rigging with a real attached stock cable for rope motion |
| Co-op logic, passenger controls, shared winching or link recovery | `./live/Duo/Test.ps1` or `./Build.ps1 -Suite Linked` | `./live/Lab/Run.ps1 -Suite Duo` runs both driver assignments automatically |
| Real vehicle replication, framework delivery or remote field controls | `./live/Local/Proof/Test-Route.ps1` | `./live/Local/Start.ps1 -Exercise` on the signed-in PC, plus `-FocusCheck` for input changes |
| Steam lobby, two-PC latency, reconnect or remote hardware | Local field route for game and mod behavior | Passive Paired with two PCs, then swap the driver |
| Observer, cleanup, CI or installer | `./tools/Invoke-CI.ps1 -Slice Fixtures` or `-Slice Package` | Repeat affected live steps for changes to actual game interaction |

### Fast loop without Steam

Run `./tools/Invoke-CI.ps1` on a clean revision once. It prepares the private SDK, loader references and framework archive. Subsequent runs reuse those downloads. A worker can use `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` to start focused tests sooner.

```powershell
./Build.ps1 -Suite Runtime
./live/Evidence/Replay.ps1 -Suite Solo -Path ./live/Evidence/recorded/Solo.json
./live/Evidence/Replay.ps1 -Suite Engine -Path ./live/Evidence/recorded/Engine.json
```

[RecordedTrip.cs](../tests/Runtime/RecordedTrip.cs) reads relative times from the Steam run, simulates keys and walking on flat ground with a child-mounted winch, and exercises the current plugin. The same [people](Checks/People.cs) and [rigging](Checks/Rigging.cs) observers independently derive the gameplay milestones from the resulting session. The test compares action order, control restoration and the session events. The two Unity startup milestones need a real player. A fresh frame rate, different terrain or new truck can still expose problems.

The two replay commands check the [recording format](Evidence/README.md) and relative times without starting Unity. They always label their results **RECORDED**. The package reports the historical DLL digest and whether it matches the new binary in `BUILD.json` under `recorded`. The hosted build reports `liveGame` and `twoPCs` as `UNRUN` because that invocation runs offline.

## Isolated real Unity player

Prepare once on a development PC with a local Docker Desktop Linux engine, enough space for a private game copy and the Wine image, and a licensed installation of Steam build `27598189`. The first capture needs matching IL2CPP references already generated by MelonLoader 0.7.3. Quit the game before capture. Run the complete offline build above first. For another Steam library, pass the absolute game path with `-GameDir`.

```powershell
./live/Lab/Prepare.ps1 | Out-Null
./live/Lab/Run.ps1
```

The first run builds a local image. Each trial verifies the cached inventory, builds in isolated output folders, runs the actual Unity player with the production DLL and separate test assemblies, then removes its own containers. The cache and fixture mount read-only. The player has no external network, Steam credentials, normal saves or other gameplay mods. Duo gives both isolated processes the same private loopback network. The engine fixture uses owned test geometry and IL2CPP input values. Startup stops at the account boundary. A loaded game world and physics on an attached cable require separate tests.

The cache under `%LOCALAPPDATA%\HillCrew\Lab` is independent of the game's current Mods and UserData folders. Use `-Refresh` only to deliberately recapture the supported build while closed. Keep using the existing snapshot if MelonLoader or Wheel Tuning is removed. After a game update treat the old cache as evidence only for the old build. Use `-RebuildImage` after changing the image definition.

### Repeat with one command

Once the cache and local image are prepared, use a clean, reviewed commit and run the following.

```powershell
./tools/Test-Candidate.ps1 -RunLab
```

This runs full CI alongside the two-player Unity lab. It requires both Boot and Engine runs plus the [Duo route](Duo/README.md) and verifies both plugin hashes against the package. It checks the Git revision before and after. Add `-Json` for one machine-readable summary or `-SinglePlayer` for the lighter one-player lab. Neither mode touches signed-in Steam. Hosted CI exercises the route in two managed processes and tests the scoring rules using synthetic inputs.

| Command | Result |
|---|---|
| `./live/Lab/Run.ps1 -Suite Duo` | Two copies of the game, two independent keyboards, a private connection and both driving roles |
| `./live/Lab/Run.ps1 -Suite Boot` | Check the probe, a Unity frame and the loaded plugin |
| `./live/Lab/Run.ps1` | Boot plus 34 Engine milestones for the keyboard, winch, walking, seat, cameras and hook |
| `./live/Lab/Run.ps1 -Mode window` | Same checks on an isolated virtual display with software rendering. This mode allows 360 seconds for the engine course and 480 seconds for the whole player after startup. The 180-frame safety limit and all milestones remain in force. |
| `./live/Lab/Run.ps1 -Json` | Machine-readable summary, including per-file hashes and missing checks |

Each player needs all [34 current Engine milestones](Evidence/README.md#separate-engine-trial). The 26-milestone Engine recording preserves a historical 0.2.2 run. The [camera rehearsal](Duo/README.md#camera-rehearsal) uses real Unity physics with private geometry. The signed-in Controls route checks the two occupied seats on a parked truck. Online play still needs separate two-PC tests.

Exit 0 means pass. A failed check or invalid evidence fails the run. Missing evidence returns 2. Investigate a startup exit, memory limit or timeout using the private `artifacts/live/<run>/summary.json` and logs. A later successful run is a separate attempt. Do not silently retry a failed check.

## Supervised Steam

Use the [native operator guide](Native/README.md) for the full procedure. The coordinator owns this step. Start with an authorized, disposable profile and a fresh backup. A separate folder can still use the same account and cloud state. Keep unreviewed code away from signed-in Steam.

- **Solo.** Stage the `-Scripted` bundle. Select the correct save, Single Player, The Valhallas and Emerald Lake using the game UI. At Staging, use `./live/Native/Trip.ps1 -Run $trial -Profile 5 -Depart -RequireHook` with the confirmed slot number. The supervisor selects the visible cabin if the map opens. The game-local keyboard handles departure and the four shortcuts. The route supplies walking axes. A failed boarding recovery never earns a normal return. See the [route](Solo/README.md).
- **Stock cable.** Use a passive solo trial and the [rigging checklist](Rigging/README.md). Require physical rope-length readback for both directions, stop, release and detach. Pickup alone cannot prove a working motor.
- **Two PCs.** Use [the paired guide](Paired/README.md). Both testers consent, back up and stage passive probes with one shared run identifier. Confirm driver and passenger observations, then repeat with reversed roles and a fresh identifier. No account or second player is simulated in this tier.

Always quit normally, restore the staged files, check the inventory and score the completed logs. The operator never rewrites saves or changes Steam Cloud. Keep backups and raw logs private. Only the two small [reviewed recordings](Evidence/recorded/) belong in Git. To refresh them, compare the actual DLL hashes in the lab summary, native lease and candidate package before exporting. The repository requires both records from the same binary. See [measured results and gaps](../sprint/VERIFICATION.md).
