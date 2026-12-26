# RV Over the Hill Yet?

[![Windows build and regression](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml)

**Hill Crew** is an experimental Windows x64 co-op mod for *over the hill*. Get out, ride with a friend, carry a hook to a tree or ground anchor and work the winch together. Friends can board and use the equipment directly.

## Try both players on one PC

On a prepared Windows PC, open Steam and double-click **Over the Hill - Local Co-op**. Two game windows automatically load Emerald Lake with the real trucks parked side by side. Click a window or use Alt+Tab to change players. Close either window to finish. See [setup, controls and live checks](live/Local/README.md) for the developer launcher, one-account setup and disposable save requirements.

## Install or update on both PCs

1. Close the game. Use a disposable save for testing. [Download Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) on each PC. GitHub sign-in is unnecessary.
2. For your usual Steam installation, double-click the installer. **For a separate test copy**, follow the [PowerShell instructions](QUICKSTART.md#install-or-update-on-windows-x64) to set `HILLCREW_GAME_DIR` and run the script in that same shell. Double-clicking can select your usual Steam installation.
3. Start the copy you installed to. Press **F9** from a truck. Try **Ctrl+E** to get out and **Ctrl+J** by the passenger door to get in. Hold **[** or **]** to work a connected winch.

The installer adds the pinned loader and multiplayer framework when missing, checks download digests, preserves compatible installations and settings, and backs up a replaced Hill Crew DLL. It leaves Wheel Tuning and other mods in place. See the [installer source](installer/Install-HillCrew.ps1), [controls and recovery](QUICKSTART.md) or [latest package](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest).

**Test status for 0.3.0.** Two real game processes on Steam build `27598189` completed a tree recovery, a passenger drive and a portable-anchor recovery on Emerald Lake. The game handled terrain, equipment charges, rope tension and vehicle motion. Separate-PC Steam play is still unverified. See the [verification report](sprint/VERIFICATION.md) for results by role and the [playtest steps](sprint/PLAYTEST.md) for the remaining checks.

## Build from a clean checkout

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 build tools, loader references and a framework fixture to the local Git directory. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

The command builds the plugin, runs the regression suites and writes the six release assets to `artifacts/publish/`. A source ZIP can also run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` followed by `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

For a quick local check run `./Build.ps1 -Suite Runtime` after preparation. This drives the plugin through the observed solo trip with simulated game inputs. The same observers check the result in Unity and offline.

**Practice yard.** [Play-HillCrew.cmd](Play-HillCrew.cmd) opens a separate [simulated course](live/Play/README.md) for quick tests without Steam. Press Tab to switch and F5 to reset. For the game map and real vehicle physics use [Play-OverTheHill.cmd](Play-OverTheHill.cmd) after [setup](live/Local/README.md).

On a prepared development PC, `./tools/Test-Candidate.ps1 -RunLab` runs CI and the two-player Unity lab together without signing into Steam. After reviewing the code and confirming the disposable profile, add `-RunField -Json` for the cabin route or `-RunRescue -Json` for the complete two-driver field suite.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). This repository excludes game libraries, personal mods and saves.
