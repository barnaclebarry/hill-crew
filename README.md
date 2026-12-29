# Hill Crew

![Two helpers at a lakeside recovery, one carrying an orange hook from a truck and the other crouched near the line](docs/images/rescue.png)

Walk a winch line between trucks, pick your own anchor and ride shotgun in *over the hill* with this experimental co-op mod for Windows x64.

**[Download Install-HillCrew.cmd](https://github.com/barnaclebarry/hill-crew/releases/latest/download/Install-HillCrew.cmd)** · [Setup and rollback](QUICKSTART.md) · [Latest release](https://github.com/barnaclebarry/hill-crew/releases/latest)

*Original [offline illustrations](art/Character/FieldGuide/README.md) use the mod’s character and equipment meshes with staged poses, trucks and scenery.*

## Install on every PC

1. Close the game. Back up your saves and plan to use a disposable profile.
2. Each player downloads a fresh installer and double-clicks it. Choose `over the hill.exe` if asked. The [script](installer/Install-HillCrew.ps1) verifies downloads and keeps compatible settings and mods, including Wheel Tuning. No GitHub login is required. [Using a separate game copy?](QUICKSTART.md#install-or-update-on-windows-x64)
3. Match the ten-character build IDs printed by the installers. Launch through Steam and invite your friend to a private session. Press **F9** in each truck. Look for **Host**, **Guest** and rising input counts.

**0.9.0 alpha** has [partial live coverage](sprint/VERIFICATION.md). Both players need wire protocol **12**. The installer follows the latest published release. If versions differ, use the guide bundled with your build.

## Your first rescue in a minute

1. **Park both trucks** a few metres apart with a clear path between the bumpers. Press **E** to step out in first person.
2. **Face a free bumper circle** on either truck. Move closer until it turns gold with a dot. Press **E** at the pickup prompt.
3. **Walk the hook to the other truck.** Press **E** once at the clip prompt. Look for the remote, winch truck’s **P** number and cable length. You may also see **E take** for the second truck’s own hook.
4. **Stand clear of the truck and line.** Hold **R** for a short pull. Release to stop. Press **X** to detach.

| Carry the hook | Run the winch |
|---|---|
| ![Gloved hand holding the pull strap above the spring gate and the orange cable](docs/images/hook.png) | ![Thumb pressing OUT on the remote beside the IN button and above the red release](docs/images/winch.png) |
| Press **E** at a marked tree, stump, placed anchor or free point on another truck. Stay within cable length. | **R** reels in. **T** pays out. Release both before reversing. A slack line can show **0%** tension. |

## On the trail

| Light the way | Ride outside |
|---|---|
| ![A helper on foot illuminating the grille of a parked truck at night](docs/images/light.png) | ![A crouched rider balanced on the roof of a truck](docs/images/roof.png) |
| Press **L** on foot or as a passenger. Turn to aim the beam. | Find a reachable, stable roof. **C** toggles crouch. Your cabin seat stays free. |

| Default keys | Action |
|---|---|
| **WASD**, **Left Shift**, **Space** | Walk, sprint and jump. Press **W + Space** at a low ledge. In deep water, move to swim or pause to tread. |
| **C** | Crouch, then press again to stand with enough headroom. Stand before sprinting or jumping. |
| **Z**, **J** | Hold **Z** at a grip prompt. For a roof edge, stand next to the stopped truck on dry ground and look up. Release to drop. In a pickup bed, press **J** at the prompt to sit or stand. |
| **G** | Hold to engage the handbrake as a passenger. Release to remove your input. |
| **E** | Aim at a free passenger door to ride or your own front left door to drive. Hold for one second if a blocked exit offers an alternate. |
| **B** | Toggle first person and follow, or hood and exterior in a seat. In follow view, left-drag to orbit and scroll to zoom. |
| **Q** | Hold to open the wheel. Choose **Winch** for distant points or **Tools** for an equipped anchor. Release **Q** to confirm. |
| **X** | Cancel selection, drop a loose hook or detach. |
| **H**, **M** | Hold **H** at a push prompt with hands free. Press **M** to toggle the map when available. |
| **Ctrl+Home** | Return to your truck. Distance alone won’t recall you. |

**Bringing more friends?** Look at the seat indicator before you pick a truck. Hill Crew only offers a second row when it can locate both rear seats. The starter truck showed two seats across all four game windows. Rear seats and pickup beds are experimental. [See what we tested](sprint/VERIFICATION.md).

## Compatibility and troubleshooting

Everyone in your group needs the same build. The target is Steam build `27598189`, Windows x64, keyboard and mouse. The installer adds MelonLoader 0.7.3 and JoofOTHFramework 1.2.0 Windows build 2 if missing. Wheel Tuning is optional.

- **No circles?** Close the truck’s winch menu and face a free socket within arm’s reach.
- **Waiting for a compatible host?** Check installer IDs and framework notices. Both Windows builds report 1.2.0. [Check for build 2 and reconnect](QUICKSTART.md#if-something-goes-wrong).
- **Winch unresponsive?** Release both keys after a menu or focus change and try again in range. [Check key bindings](QUICKSTART.md#settings-and-manual-install).

## Work together

- **Hold H for a push.** Put down the hook, walk up to the bodywork and face the direction you want the truck to move. Hold when you see **Push vehicle**. The push acts where your hands meet the truck.
- **Spend your own repair kit.** Face a damaged truck, hold **Q**, choose **Tools** and select a repair kit. Check the target before pressing **E** to use it. **X** cancels.
- **Light the trail with L.** Aim the beam on foot or from the passenger seat. In the cab, press **M** to follow the map while your friend drives or choose music with **Q** for everyone on board.
- **Lean uphill.** On a side slope, park and look up at a reachable roof edge. Hold **Z** to hop up and hang. Your weight shifts the suspension. Hanging with multiple riders is experimental.
- **Expect a rough landing.** A hard stop can throw you off the roof. [Watch your footing](QUICKSTART.md#keeping-your-balance) while you get back up. Weather and wash-off are experimental.
- **Navigate a challenge together.** Board before the start and watch the checkpoints from the passenger seat. Check **F9** for the session counter. We saw checkpoint progress through 3/11. A finish and saved passenger rewards remain unverified.

## Try both players on one PC

On a [prepared development PC](live/Local/README.md), open Steam and double-click **Over the Hill - Local Co-op**. Two real game windows load Emerald Lake with the trucks parked together. Click a window or use **Alt+Tab** to switch. Close either window to finish. This developer setup is separate from the player installer.

The one-PC pair exercises the game's vehicles and physics. A private Steam session on two separate PCs still needs a playtest. See the [verification record](sprint/VERIFICATION.md) and [playtest route](sprint/PLAYTEST.md).

## Build from a clean checkout

[![Windows build and regression](https://github.com/barnaclebarry/hill-crew/actions/workflows/release.yml/badge.svg?branch=master)](https://github.com/barnaclebarry/hill-crew/actions/workflows/release.yml)

Use Git and x64 PowerShell 7.2 or later on Windows. The first run downloads checksum-pinned .NET 6 tools, loader references and a framework fixture. It requires no Steam installation.

```powershell
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
```

CI builds the plugin, runs regressions and stages six assets in `artifacts/publish/`. From a source ZIP, run `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` then `./Build.ps1 -Mode All`. Use a Git checkout for packaging.

After preparation, `./Build.ps1 -Suite Runtime` replays the solo route offline. [Play-HillCrew.cmd](Play-HillCrew.cmd) opens a [simulated practice yard](live/Play/README.md) with **Tab** to switch and **F5** to reset. For the real map use [Play-OverTheHill.cmd](Play-OverTheHill.cmd) after local setup.

See [parallel development](docs/TEAM.md), [live test setup](live/README.md) and [protected releases](CONTRIBUTING.md). The repository excludes game libraries, personal mods and saves.
