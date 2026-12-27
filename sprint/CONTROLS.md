# Hill Crew 0.4.0 controls and cameras

The starting point was [0.3.0 on master](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/03d4b9b568a347b89387cde720bdcff187b67151). The target is Steam build `27598189` on Windows x64. Version 0.4.0 uses network protocol 6. Install the same release on both machines. See the [player guide](../QUICKSTART.md), [test procedure](PLAYTEST.md) and [verification record](VERIFICATION.md) for the exact build tested.

## The first five minutes

1. Start in hood view. Turn out toward the driver side and look at the ground beside the tire. Turn forward again. Press B for the exterior and again for the hood.
2. Park with a clear door and tap E. Every exit starts at eye height. Use WASD to walk, Left Shift to sprint and Space to jump. In third person, reverse and strafe without dragging the camera around. Left-drag orbits, right-drag turns your character, and the wheel controls distance.
3. Walk up to a friend's truck and point at the right door. Tap E to ride. Inspect the passenger side while the driver looks forward. Stop, hop out and point at a free hook. Tap E to carry the hook to a tree or a placed anchor, then E again to clip it.
4. Alternatively, tap Q and select a winch and an attachment point with E or left click. Hold Q, tap D and release Q for Tools. Choose an equipped portable anchor. Press E in its placement preview. Hold R to reel in or T to pay out. Release to stop. X cancels, drops the loose hook or disconnects the selected cable.
5. Use your own left door to return to the wheel. Ctrl+Home remains available for recovery. F9 shows the version and bindings. Either player can use the passenger seat and winches directly.

## What belongs to the game

The stock observation on the starter truck found V assigned to vehicle reset and F assigned to feedback. B switches views in either mode. R and T operate the winch on foot. The driver's normal equipment wheel, driving and brake bindings remain available. An old settings file can stay in place. The runtime supplies missing defaults and reports direct-control conflicts. Keep intentional custom bindings when upgrading.

| Action | Game behavior | Hill Crew behavior |
|---|---|---|
| E | Door clearance, vehicle state and live hardware determine availability. Stock Tools owns its menu and placement preview. | Select and display a single action, check its identity again at the press, then consume one edge. A held key cannot board just after exiting. |
| Q | Native truck sockets, registered points, winch range and inventory determine what can be used. The game owns the seated wheel. | On foot a local chooser lets a player select either truck. It passes the actual socket and point to the truck owner. A carried hook still has a short hand reach. |
| Placement and cable | Stock placement, validity, charges, attachment, load, vehicle physics, payout and removal remain authoritative. | E confirms the actual preview. On an attached line send held commands and stop on release. Require endpoint and cable readback. Reject old requests, expired inputs and ambiguous points. |
| Walking | Unity handles capsule contact with geometry. | Provide a human, camera-relative axes, sprint, one jump per press, landing, remote poses and hook carry. Hide obstructing upper geometry only for the local eye view. |
| Camera | The starter truck supplies its native hood anchor and view selection. The stock anchor has 60° horizontal travel and 15° downward travel. | Add independent inspection from the occupied side. Turn toward the body edge to see along the truck or down at the tire. Keep look yaw separate from travel, shorten a third-person camera against obstructions and ease it back when clear. |

Protocol 6 distinguishes an explicit choice made at native winch range from a physical hand clip. Tests require rejection of a stale request if a nearby tree replaces the selected tree, even if a compressed position alone would appear close enough. Releasing the operator input and returning the normal camera, controls and brake on cleanup are part of the behavior.

## Four people can work concurrently

The [wave file](controls-wave.json) records the original assignments, including tentative key choices before the stock survey. The bindings above and in [the configuration](../config/HillCrew.json) reflect what shipped in this branch. Follow [the team procedure](../docs/TEAM.md) for future waves.

| Owner | Independent work and fastest checks |
|---|---|
| Movement | Human motion, jumping, visibility, captured movement replay and upgrade tests. Run `./Build.ps1 -Suite Foot` and `./tests/Foot/Test-Controls.ps1`. |
| Camera | Occupied views, wall contact, yaw, focus and frame comparisons. Run `./Build.ps1 -Suite Seats` and `./tests/Seats/Views/Test-ViewTrial.ps1`. |
| Hooks | Physical E, Q selection, placement lifecycle, endpoint identity and loaded stroke. Run the Hooks, Winch and Linked suites and `./tests/Hooks/PickerTrial.Tests.ps1`. |
| Coordinator | Input ownership, protocol, HUD, paired routes, build and release. Run the Host and Net suites. Freeze every candidate in a clean checkout. Start CI and isolated Unity while other lanes finish. |

Check each handoff on its own branch, consume only the reviewed commits and start the relevant checks immediately. The signed-in pair shares one disposable Steam profile. Reserve it only after the offline checks and stock bindings are ready. Keep the other worktrees available for reducing failures while the games run.

## Acceptance and release

- During play on this PC run `./tools/Test-Candidate.ps1 -RunLab -Json`. This uses a private virtual display and two isolated Unity players. It verifies Unity input, transforms, collision and loopback mechanics on the test course. The stock level and its loaded recoveries require the next step.
- On the free desktop, use a backed-up disposable slot and run `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -Json`. The cabin starts alongside CI and the lab. Four Controls runs and four loaded recoveries use the same reviewed DLL. Check `./tools/Parallel/Read-Field.ps1 -Controls -Json` for progress. Use [short trials](../live/Local/Proof/README.md#controls-on-emerald-lake) to investigate the first divergence.
- Review rendered frames of both sides, ground and forward return, the eye view and third person. Check the five-second direction change for at most 2° of unintended yaw. Compare both players' motion, a single held jump, ground contact, the intended E target, one stock charge, loaded cable movement above parked drift, payout, neutral and sustained release. Run the focus switch and one focused walker pull for each player. Check restoration after every session.
- Preserve a minimal case and a failing variant in the affected suite. Record the commit, DLL digest, game build, elapsed time and untested conditions in [verification](VERIFICATION.md). CI replays previously reviewed evidence separately from fresh game runs.
- Review the branch and prerelease, require both PR jobs, squash into protected master and verify the six immutable assets against a clean build. Test the anonymous [one-click installer](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) twice on a synthetic game folder. The player installer follows Latest. The two-window developer launcher stays separate.
- Two-PC sign-in, invitations and network conditions still require a second licensed environment. Use the [online test matrix](PLAYTEST.md#remaining-two-pc-matrix) when available. To roll back, restore the same older plugin on both machines and the corresponding backed-up settings.
