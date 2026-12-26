# Native Windows trial

Use a trusted, clean Git checkout, PowerShell 7.2+, the prepared .NET 6 and MelonLoader reference cache, and a dedicated Steam test installation with isolated saves and cloud state. The operator expects app 2929250, installed build 27598189 and MelonLoader 0.7.3. A human or an agent with explicit permission must supervise the session and confirm the disposable slot. Keep `HILLCREW_LAB_RUN` and `HILLCREW_LAB_DIR` unset.

## Back up and stage

Quit the game normally, let cloud sync settle and use the repository root. Slot 5 is an example. Confirm that you can discard all progress in that slot. Use the same `-SteamDir` and `-GameDir` overrides on every operator and trip command if needed.

```powershell
$ErrorActionPreference = 'Stop'
$slot = 5
./live/Native/Build.ps1 -Scripted
$backup = ./live/Native/Run.ps1 -Action Backup | ConvertFrom-Json
$trial = $backup.run
$lab = Join-Path $env:LOCALAPPDATA "HillCrew/Lab/native/$trial"
./live/Native/Run.ps1 -Action Stage -Run $trial -Scripted -Profile $slot
```

Keep the run ID and folder private. Backup hashes and copies local data, Steam cloud cache and mod files. Stage rechecks the snapshot and the mode-specific, revision-pinned DLL hashes. It refuses pre-existing target files and other active trials. Rebuild after changing revisions. Never copy a DLL from an ordinary build directory into a trial.

## Supervise the trip

1. Launch through Steam after staging. Select the confirmed slot, Solo, map and vehicle yourself. Use the Emerald Lake starter with a free hook and room at the driver door. Leave the game focused at **Staging**. The last line of `$lab/solo-state.txt` must be `lobby`.
2. From a supervisor shell that keeps the game focused, run the following once. If already parked with state `ready`, omit `-Depart`. Use `-RequireHook` to reproduce the full recorded trip.

```powershell
./live/Native/Trip.ps1 -Run $trial -Profile $slot -Depart -RequireHook
```

3. Watch the game. Depart requests one in-game Enter press. If an older map presents a spawn selector, click an uncovered cabin in the game UI. The script cannot choose it. Once parked, release the controls and let the [solo replay](../Solo/README.md) finish.

Trip waits up to 10 seconds for Enter release, 90 seconds for parking after departure and 26 seconds for the solo result. It requires a fresh trial, matching active markers, one matching game process launched after staging, one local Steam account, the selected `PlayerN` metadata and file, and passing Observe evidence. The native permit lasts at most two hours.

## Verify and restore

`-RequireHook` adds `rig-pickup` and `rig-cancel` to the nine Solo checks. The standard Solo suite requires the five Observe milestones plus exit, avatar and hand, walking and normal driver return. A total count alone cannot identify the checks.

Quit normally and let cloud sync settle. Restore after every staged attempt, including a timeout or failure. Review the completed log separately so an evidence error cannot prevent cleanup.

```powershell
./live/Native/Run.ps1 -Action Restore -Run $trial -Profile $slot
./live/Native/Run.ps1 -Action Status -Run $trial -Profile $slot
./live/Evidence/Read.ps1 -Path "$lab/events.jsonl" -Run $trial -Suite Solo -Json
```

Require exit 0 and `PASS`. Check `Trials[0].Passed` for the hook IDs when required. Restore removes only unchanged files owned by the trial. It never rolls back local progress or cloud data. Review all change counts, including new profiles, slot-specific changes, metadata and cloud cache. Omit `-Profile` on Status to count all slots as protected.

On failure, stop testing and keep the private backup and logs. Do not retry one-shot requests, edit markers to force a pass or overwrite changed files. If cleanup refuses a changed file, inspect the ownership record and differences privately. Use a fresh backup and run for the next attempt.

## Passive trials

Build without `-Scripted`. Stage without switches for passive solo, or use `-Paired` on each of two prepared development PCs with JoofOTHFramework. Use matching builds and the same fresh run ID on both PCs, supplied via `-Action Backup -Run $trial` on the second. Each PC owns its own backup and restore. Never use Trip or ArmSolo for paired trials. Give the [evidence reader](../Evidence/README.md) the driver's log as `-Path` and the passenger's as `-PeerPath` for the applicable paired suite.
