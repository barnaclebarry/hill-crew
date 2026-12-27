# RV Over the Hill Yet?

[![Windows build and regression](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml)

**Hill Crew** is an experimental Windows x64 co-op mod for *over the hill*. Park and press **E** to step out in first person. Walk, sprint or jump, grab a hook, place an anchor or ride beside a friend. Work either truck's winch directly. Each truck has one passenger seat.

## Try both players on one PC

On a prepared Windows PC, open Steam and double-click **Over the Hill - Local Co-op**. Two game windows automatically load Emerald Lake with the real trucks parked side by side. Click a window or use Alt+Tab to change players. Close either window to finish. See [setup, controls and live checks](live/Local/README.md) for the developer launcher, one-account setup and disposable save requirements.

## Install or update on both PCs

1. Close the game. Use a disposable save for testing. [Download Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) on each PC. GitHub sign-in is unnecessary.
2. For your usual Steam installation, double-click the installer. **For a separate test copy**, follow the [PowerShell instructions](QUICKSTART.md#install-or-update-on-windows-x64) to set `HILLCREW_GAME_DIR` and run the script in that same shell. Double-clicking can select your usual Steam installation.
3. Start the copy you installed to and invite your friend to a private game. Once the Hill Crew panels show **Host** and **Guest**, press **F9** in both trucks to compare versions.
4. Park, press **E** to get out and aim at the other truck's passenger door. Press **E** again to ride. Press **B** for an exterior camera. On foot, tap **Q** to choose a winch or hold **Q** and point right for Tools. Confirm with **E**. Hold **R** to pull or **T** to pay out.

The installer adds the pinned loader and multiplayer framework when missing, checks download digests, preserves compatible installations and settings, and backs up a replaced Hill Crew DLL. It leaves Wheel Tuning and other mods in place. See the [installer source](installer/Install-HillCrew.ps1), [controls and recovery](QUICKSTART.md) or [latest package](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest).

**Version 0.4.0** uses protocol 6. Update both PCs and follow the game's usual private co-op join flow. The separate-PC Steam connection still needs a playtest. [Verification](sprint/VERIFICATION.md) distinguishes background engine checks, the local game pair and online play. See the [playtest guide](sprint/PLAYTEST.md) for a short route through each feature.

## Build from a clean checkout

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 build tools, loader references and a framework fixture to the local Git directory. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

The command builds the plugin, runs the regression suites and writes the six release assets to `artifacts/publish/`. A source ZIP can also run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` followed by `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

For a quick local check run `./Build.ps1 -Suite Runtime` after preparation. This drives the plugin through the observed solo trip with simulated game inputs. The same observers check the result in Unity and offline.

**Practice yard.** [Play-HillCrew.cmd](Play-HillCrew.cmd) opens a separate [simulated course](live/Play/README.md) for quick tests without Steam. Press Tab to switch and F5 to reset. For the game map and real vehicle physics use [Play-OverTheHill.cmd](Play-OverTheHill.cmd) after [setup](live/Local/README.md).

On a prepared development PC, `./tools/Test-Candidate.ps1 -RunLab` runs CI and the two-player Unity lab together without signing into Steam. After reviewing the code and confirming the disposable profile, add `-RunField -Json` for the cabin route or `-RunControls -RunRescue -Json` for the two-driver movement, camera and winch suite.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). This repository excludes game libraries, personal mods and saves.
