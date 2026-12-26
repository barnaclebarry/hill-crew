# Local recovery checks

Run the offline checks with PowerShell 7.2 or later from the repository root.

```powershell
./live/Local/Proof/Test.ps1
./live/Local/Proof/Test-Route.ps1
./live/Rigging/Test.ps1
```

The fixtures use relative coordinates and synthetic identities. They cover both driver roles, passive stock observations, travel, seat ownership and cable controls. The stock fixture reflects the call order and physical readback on build 27598189 at the Emerald Lake cabin. These tests do not launch the game. A fixture pass only verifies the checks themselves.

## Signed-in Windows exercise

Use the prepared private local game copies and disposable cabin profile. The launcher checks the build, isolates the run and restores its test settings on cleanup. Keep the keyboard free while an exercise is active. Ordinary manual play does not send exercise keys.

| Command from repository root | Evidence |
| --- | --- |
| `./live/Local/Start.ps1 -Survey` | Parked co-op vehicles, native socket points, reachable trees, terrain and usable inventory |
| `./live/Local/Start.ps1 -Stock` | Solo stock game with Hill Crew disabled. Ordinary winch menu, tree, reel, payout, detach and tools UI |
| `./live/Local/Start.ps1 -Stock -ToolsOnly` | Solo tools UI before moving the vehicle, followed by the rear socket and the placed anchor under load |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Clip` | Guest exits and takes the parked Host truck's hook to a surveyed tree. Both games must read the same stock attachment |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Pull` | Adds a stationary control, loaded reel, release, payout and sustained physical detach |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Drive` | Adds direct passenger boarding, travel with the driver, exit and return to the operator's own truck |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable` | Walking tool shortcut, cancel, place and repeat with no available items left |
| `./live/Local/Start.ps1 -Rescue -Driver Host -Until Anchor` | Adds a loaded pull from the rear socket on the other vehicle to that same registered object |
| `./live/Local/Start.ps1 -Exercise` | Cabin route including direct boarding and driving with both vehicle owners |

Set `-Driver Guest` to reverse roles. For the foreground check add `-FocusedWalker` to the Pull command and select the walker's window during launch. Keep it focused through the test. The driver must report the actual background input map and remain able to relay cable controls.

## Reading the evidence

Each run folder under `%LOCALAPPDATA%/HillCrew/Field/27598189/runs` is private. Use the folder name of a completed solo run as `$solo`. An optional `$walk` names a completed Portable or Anchor run. The following command rechecks the solo trace, compares the walking tools sequence with the same checks and prints a summary without positions, identities or raw game logs.

```powershell
./live/Local/Proof/Read-Stock.ps1 -Run $solo -WalkingRun $walk
```

`RECORDED` means the stored observations passed the offline comparisons. The command never changes a verdict or starts a game. The first mismatch stops the comparison. A failed paired exercise also records the failing stage and pair in `divergence.json`.

The cabin profile starts with one usable and one equipped portable anchor. Cancel must preserve both counts and create no object. Confirm must use the same item once, create one registered object at the candidate and leave the equipped count at one. A disabled repeat with zero available is the exhausted inventory case. It leaves replacement untested.

The tree endpoint is a fixed world point. For portable pulls the stock system stores a local point on a registered rigidbody. The checks require that body to remain kinematic and still, and its world projection to match the selected target. The server must move the dynamic truck toward the endpoint under tension, with zero throttle and no slip. The tests distinguish an isolated stall during a pull from sustained failure to move or return to neutral. Loopback evidence cannot establish online behavior.

## Optional invalid ground exercise

```powershell
./live/Local/Start.ps1 -Stock -InvalidGround
./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable -InvalidGround
```

These are separate refusal runs. The observer follows the same Unity pointer and submit bindings in both games. Keep the keyboard and mouse free. The stock checks must reject the same in-view hit on at least three recent frames before the exercise can press Submit. A refusal requires one stock confirmation, the placement preview still open and no charges or objects before and after Cancel. Both runs cancel and report `UNRUN` if no invalid hit can be confirmed. No game validator is invoked by the observer.

Use `Read-Stock.ps1` with the two refusal run names to compare recorded outcomes. For an obstructed point, the stock UI keeps the cursor hit and clears the placement candidate. The comparison requires the native clearance check to fail at that hit before Submit and again during the attempted action. It checks the item, operator, cost, object registry and return to gameplay separately on each run.
