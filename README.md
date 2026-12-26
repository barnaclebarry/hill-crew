# RV Over the Hill Yet?

[![Windows build and regression](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml)

**Hill Crew** is an experimental Windows x64 co-op mod for *over the hill*. Step out, ride as a passenger, carry the winch hook to a tree or an existing ground anchor, and operate the cable with the driver's approval. Walking players cannot plant new anchors yet.

## Install or update on both PCs

1. Close the game. For initial testing, use a separate test install and disposable saves.
2. [Download Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) and double-click it on each PC. Keep the file and run it again for future updates. The script uses public GitHub Releases and requires no account.
3. Start the game through Steam. Press **F9** from a truck. Try **Ctrl+E** to get out and **Ctrl+J** by the passenger door to request a seat. The driver confirms with **Ctrl+Y**.

The installer adds the pinned loader and multiplayer framework when missing, checks download digests, preserves compatible installations and settings, and backs up a replaced Hill Crew DLL. It leaves Wheel Tuning and other mods in place. See the [installer source](installer/Install-HillCrew.ps1), [controls and recovery](QUICKSTART.md) or [latest package](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest).

**Test status for 0.2.2.** On Steam build `27598189`, the starter truck at Emerald Lake passed a solo exit, hook pickup and cancel, two-metre walk and driver return with Wheel Tuning 1.5.0 loaded. The isolated Unity suite also exercised collisions, the moving passenger pose and winch input. Two isolated copies of the game passed the [Duo route](live/Duo/README.md) over local loopback with both driving assignments and a simulated cable. Online co-op, a stock cable under load and physical anchor attachment still need field tests. See the [verification report](sprint/VERIFICATION.md) and [playtest steps](sprint/PLAYTEST.md).

## Build from a clean checkout

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 build tools, loader references and a framework fixture to the local Git directory. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

The command builds the plugin, runs the regression suites and writes the six release assets to `artifacts/publish/`. A source ZIP can also run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` followed by `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

For a quick local check run `./Build.ps1 -Suite Runtime` after preparation. This drives the plugin through the observed solo trip with simulated game inputs. The same observers check the result in Unity and offline.

**Try both players on one PC.** On a prepared development machine, double-click [Play-HillCrew.cmd](Play-HillCrew.cmd) for two linked [practice windows](live/Play/README.md). Press Tab to switch and F5 to reset. The views show a local test yard with simulated trucks and cable lengths. The two game processes run the real mod without a Steam lobby.

On a prepared development PC, `./tools/Test-Candidate.ps1 -RunLab` runs CI and the two-player Unity test together. The test needs no Steam login or second tester.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). This repository excludes game libraries, personal mods and saves.
