# Two-PC passive trial

Use **two consenting testers on separate, isolated Windows test PCs** with disposable saves. Each tester controls their own PC. The wrapper delegates backup, staging and restore to the native operator. It never launches the game, joins a lobby, drives a character or exchanges files.

## Before either launch

Both testers need the same Hill Crew commit, matching game build and compatible MelonLoader and JoofOTHFramework installations. Use a clean lab installation with the framework under `UserLibs` and no existing Hill Crew or scripted test mods. Keep both lab environment overrides unset so the native markers apply.

With the game closed, open PowerShell 7.2 or later at the root of a **clean Git checkout on each PC**. Build the native bundle containing the plugin and [passive probe](../Probe/README.md) before staging. Run the default build without `-Scripted`. Keep the checkout clean and on the same commit through staging. Rebuild if the revision changes.

```powershell
./live/Native/Build.ps1
```

On each PC enter that machine's **absolute test paths**.

```powershell
$tool = './live/Paired/Run.ps1'
$pc = @{
    SteamDir = Read-Host 'Isolated test Steam directory'
    GameDir  = Read-Host 'Isolated test game directory'
}
```

One tester runs `$trial = & $tool -Action NewRun` and reads out `$trial`. The other enters `$trial = Read-Host 'Shared trial ID'`. Compare all 32 lowercase hexadecimal characters. Agree who drives first. The ID only correlates evidence.

After both people consent, **each tester** runs the following backup locally. Check both backup results for the shared ID before either tester stages.

```powershell
& $tool -Action Backup -Run $trial @pc -BothConsent
```

Then each tester stages locally.

```powershell
& $tool -Action Stage -Run $trial @pc -BothConsent
```

Stage requires the native operator's `-Paired` support. It enables multiplayer with the production plugin and passive probe only. No scripted fixture or solo arming step is used. The [probe markers](../Probe/README.md) expire within two hours of staging.

## Manual trip

1. Both people launch normally, select **unused disposable profiles** and manually join each other in a private session. Stop if either tester withdraws consent. Park both trucks near a reachable tree.
2. The guest exits with **Ctrl+E**, walks at least 2 m and boards an empty passenger seat at the driver's truck with **Ctrl+J**. Confirm both screens show the passenger immediately. Check passenger controls stay gated while the driver travels at least 5 m.
3. Stop near a tree and dismount with **Ctrl+E**. The guest uses **Ctrl+G** to take the driver's hook, **Ctrl+B** to cancel, then takes it again and walks to a reachable tree. Clip with **Ctrl+C**. Check the cable and its endpoints on both screens. Boarding and clipping should require no driver input.
4. The guest holds **[** until the rope shortens, releases and waits a second. Hold **]** until it lengthens, release and wait again. Check the motor stops on release. Start another movement and have the driver press `\` to stop it. Check the driver retains steering throughout. Detach with **Ctrl+X**. The guest uses **Ctrl+Home** to recover the original vehicle. See [controls](../../QUICKSTART.md).

## Restore and score separately

Both testers quit normally. Each restores their own installation, including after an aborted launch. Keep the same paths and trial ID.

```powershell
& $tool -Action Restore -Run $trial @pc
& $tool -Action Status -Run $trial @pc
```

Check that the run is restored and disarmed. If staging or restore failed, inspect Status before proceeding. Restore a matching active trial only after the game closes. Preserve backups and changed files for private review. Never force removal, overwrite a save or refresh markers. Start a fresh trial after resolving any conflict.

Each tester scores only their own completed file. Choose the role just played.

```powershell
$events = Join-Path $env:LOCALAPPDATA "HillCrew/Lab/native/$trial/events.jsonl"
$role = Read-Host 'Driver or Guest'
& $tool -Action Score -Run $trial -Role $role -Path $events
```

Local scoring validates the [Observe stream](../Evidence/README.md) and the selected role's Paired milestones. Exit codes are 0 for local PASS, 1 for FAIL and 2 for UNRUN. Compare verdicts verbally. Local scores cannot verify the other PC, cross-check versions or establish a combined Paired verdict. Keep all evidence and backups private on each machine.

**Reverse roles** after both PCs are restored. Generate one fresh shared ID, perform new backups and staging on both, repeat the trip with the other driver, restore and score using the new roles.

## Offline checks

`pwsh -NoProfile -File ./live/Paired/Test.ps1` uses a recording substitute for the native operator and synthetic logs with the actual evidence reader. It requires neither game installation nor live session.
