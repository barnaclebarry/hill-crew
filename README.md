# RV Over the Hill Yet?

[![Windows build and regression](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/rv-over-the-hill-yet/actions/workflows/release.yml)

**Hill Crew** is an experimental Windows x64 co-op mod for *over the hill*. Step out in first person, walk a hook from one truck to another and work the winch from the ground. Each truck has room for a driver and one passenger. Friends can ride along and use each other's winches without a permission prompt.

## Install or update on both PCs

**Already have an installer from 0.4.0 or 0.5.0?** Download a fresh copy once. The installer from 0.5.1 onward recognizes the same GitHub project under its planned name, `hill-crew`.

1. Close the game. [Download Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) on each PC. No GitHub login is required.
2. Double-click the file to update the usual Steam copy. For a separate test copy, [set the target folder in PowerShell](QUICKSTART.md#install-or-update-on-windows-x64) first. The installer checks downloads, adds missing dependencies and keeps compatible loaders, settings and other mods, including Wheel Tuning.
3. Start the game, use a disposable save and invite your friend to a private session. Press **F9** in each truck. Look for **Host** and **Guest** and check both versions. For an exact match, compare the ten-character build IDs printed by the installers.

This guide covers **0.6.0** (wire protocol **9**). The installer always follows the [latest published build](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest). If it reports an earlier version, use the guide bundled with that build. See the [installer source](installer/Install-HillCrew.ps1) and [setup, controls and rollback](QUICKSTART.md).

## Try a recovery

- **Park and step out with E.** Walk with **WASD**, sprint with **Left Shift**, jump with **Space** and crouch with **C**. Hold **W** and tap **Space** at a low ledge to climb. **B** toggles first person and follow on foot, or hood and exterior in a seat.
- **Aim at a bumper circle.** Move closer until it turns gold with a dot. Press **E** to take the hook. The rope follows your glove. Walk to a marked tree, stump, placed anchor or free point on a second truck and press **E** once at the clip prompt. For distant points, hold **Q**, choose **Winch** with **W** and release **Q**.
- **Look for the remote and cable length.** If you see **E take** at the second truck, that prompt is for its own hook. Check the winch truck’s number and stand clear. Hold **R** to pull or **T** to pay out on the handheld remote. Release to stop. **X** cancels a selection, drops a loose hook or detaches the selected line.
- **Ride home.** Check the seat labels, aim at your friend's right door and press **E**. Use your own left door to drive again. When a door is blocked and a safe alternate exit appears, hold **E** for one second. Walking away won't recall you. **Ctrl+Home** returns you to your truck.

## Work together

- **Hold H for a push.** Put down the hook, walk up to the bodywork and face the direction you want the truck to move. Hold when you see **Push vehicle**. The push acts where your hands meet the truck.
- **Spend your own repair kit.** Face a damaged truck, hold **Q**, choose **Tools** and select a repair kit. Check the target before pressing **E** to use it. **X** cancels.
- **Light the trail with L.** Aim the beam on foot or from the passenger seat. In the cab, press **M** to follow the map while your friend drives or choose music with **Q** for everyone on board.

## Try both players on one PC

On a [prepared development PC](live/Local/README.md), open Steam and double-click **Over the Hill - Local Co-op**. Two real game windows load Emerald Lake with the trucks parked together. Click a window or use **Alt+Tab** to switch. Close either window to finish. This developer setup is separate from the player installer.

The one-PC pair exercises the game's vehicles and physics. A private Steam session on two separate PCs still needs a playtest. See the [verification record](sprint/VERIFICATION.md) and [playtest route](sprint/PLAYTEST.md).

## Build from a clean checkout

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 tools, loader references and a framework fixture. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

CI builds the plugin, runs regressions and stages six assets in `artifacts/publish/`. From a source ZIP, run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` then `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

After preparation, `./Build.ps1 -Suite Runtime` replays the solo route offline. [Play-HillCrew.cmd](Play-HillCrew.cmd) opens a [simulated practice yard](live/Play/README.md) with **Tab** to switch and **F5** to reset. For the real map use [Play-OverTheHill.cmd](Play-OverTheHill.cmd) after local setup.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). The repository excludes game libraries, personal mods and saves.
