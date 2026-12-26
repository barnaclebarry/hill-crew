# RV Over the Hill Yet?

[![Windows build and regression](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml)

**Hill Crew** is an experimental Windows x64 co-op mod for *over the hill*. Step out, ride as a passenger, carry the winch hook to a tree or an existing ground anchor, and operate the cable with the driver's approval. Walking players cannot plant new anchors yet.

## Try both players on one PC

On a prepared Windows PC, open Steam and double-click **Over the Hill - Local Co-op**. Two game windows automatically load Emerald Lake with the real trucks parked side by side. Click a window or use Alt+Tab to change players. Close either window to finish. See [setup, controls and live checks](live/Local/README.md) for the developer launcher, one-account setup and disposable save requirements.

## Install or update on both PCs

1. Close the game. For initial testing, use a separate test install and disposable saves.
2. [Download a fresh Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) and double-click it on each PC. Get this copy once for the 0.2.3 networking fix. Keep it for future updates. GitHub sign-in is unnecessary.
3. Start the game through Steam. Press **F9** from a truck. Try **Ctrl+E** to get out and **Ctrl+J** by the passenger door to request a seat. The driver confirms with **Ctrl+Y**.

The installer adds the pinned loader and multiplayer framework when missing, checks download digests, preserves compatible installations and settings, and backs up a replaced Hill Crew DLL. It leaves Wheel Tuning and other mods in place. See the [installer source](installer/Install-HillCrew.ps1), [controls and recovery](QUICKSTART.md) or [latest package](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest).

**Test status for 0.2.3.** On Steam build `27598189`, two local game processes passed the [Emerald Lake route](live/Local/README.md). The guest got out, walked, requested and took a seat, rode with the host, handled a free hook and drove their own truck. Both foreground assignments passed separately. Online co-op, a stock cable under load and physical anchor attachment still need field tests. See the [verification report](sprint/VERIFICATION.md) and [playtest steps](sprint/PLAYTEST.md).

## Build from a clean checkout

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 build tools, loader references and a framework fixture to the local Git directory. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

The command builds the plugin, runs the regression suites and writes the six release assets to `artifacts/publish/`. A source ZIP can also run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` followed by `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

For a quick local check run `./Build.ps1 -Suite Runtime` after preparation. This drives the plugin through the observed solo trip with simulated game inputs. The same observers check the result in Unity and offline.

**Practice yard.** [Play-HillCrew.cmd](Play-HillCrew.cmd) opens a separate [simulated course](live/Play/README.md) for quick tests without Steam. Press Tab to switch and F5 to reset. For the game map and real vehicle physics use [Play-OverTheHill.cmd](Play-OverTheHill.cmd) after [setup](live/Local/README.md).

On a prepared development PC, `./tools/Test-Candidate.ps1 -RunLab` runs CI and the two-player Unity lab together without signing into Steam. Add `-RunField -Json` to also run the signed-in Emerald Lake route on the same revision after reviewing the code and confirming a disposable profile.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). This repository excludes game libraries, personal mods and saves.
