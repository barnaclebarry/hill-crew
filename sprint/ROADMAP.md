# Hill Crew release plan

Start with [verification](VERIFICATION.md) for measured results. This page describes the goals, work assignments and tests. A row is a test plan. Only a matching DLL in [tested builds](tested-builds.json) earns the game-version label.

## Parallel development

Each linked JSON file reserves three independent sets of files for movement and physics, controls and gameplay, and character and effects. The fourth person coordinates shared messages, protocol changes, test registration, field trials and release. Narrow these templates to the current changes and review paths against the selected base. A template can reserve a file introduced in a later version.

| Target and assignments | Gameplay work | Paired check before claiming support |
|---|---|---|
| [0.5.1 · Stay in play](waves/stay-in-play.json) | Keep the player outside across distance and lost footing. Restore Q and cursor behavior, blocked exits and seat status. Check crouching, full shadows, body visibility, hook geometry, rolled sockets and reused trees. | Switch roles, cross a ledge and crouch under cover. Return voluntarily. Check first-person views, loaded cable and unoccupied points after a roll and release. |
| [0.6.0 · Work together](waves/work-together.json) | On-foot wheel, passenger map and cabin music. Own kit on a friend's truck, combined pushing, flashlight, door sound and terrain footsteps. | Pay and repair in each direction. Drive with the inset open, change the radio, track both pushes and confirm that the hand, beam, boot and door events reach each client. |
| [0.7.0 · Ride and progress](waves/ride-and-progress.json) | Stand and jump on moving trucks, wade, swim and follow the driver's challenge. Move the project to Hill Crew and add original illustrated guides. | Measure movement relative to the roof and a return from deep water. Cross a genuine challenge gate. Verify persistent rewards only on independent eligible profiles. |
| [0.8.0 · Ride together](waves/ride-together.json) | Measured rear seats, passenger handbrake, handholds and pickup beds. | Compare four simultaneous seats with two separate cabins. Check grip and release. Use an equipped pickup for bed clearance, sitting and standing. |
| [0.9.0 · Weight and impacts](waves/weight-and-impacts.json) | Counterbalance the truck, fall on hard impacts and accumulate or wash off material. | Recompute suspension force and roll direction on the owner. Match one fall, recovery and exposure changes on both clients. |
| [0.10.0 · Field equipment](waves/field-equipment.json) | Carry and place existing planks, raise a wheel with a jack, scout with binoculars and deploy flares. | Track a single board through the entire move. Raise and lower the actual vehicle. Match scouting marks, signal flight, light and expiry across peers. |
| [0.11.0 · Recovery lines](waves/recovery-lines.json) | Transfer a thrown hook, select lines and operate a recovery train. | Try two powered sources on one receiver and a separate three-truck train. Verify independent pressure and release, recatch, cancellation, disconnection and stale generation rejection. Count native motors separately from sockets. |

## Start or resume

From the repository root in PowerShell 7, inspect the plan before committing resources.

```powershell
$plan = './sprint/waves/work-together.json'
./tools/Team/Wave.ps1 Preview -Wave cabin2 -Plan $plan
```

Preview validates paths and reports owners without writing worktrees. For an agreed change, fetch the latest protected master, work from a fresh branch and follow [the team guide](../docs/TEAM.md) to start or resume the three workers. Use a fresh wave name for each separate assignment. The coordinator checks the first finished lane immediately. A free worker reviews a measured failure or an independent edge case on a separate branch while the other lanes continue.

## Release checklist

1. Start with a real stock action when one exists. Choose the smallest applicable [live trip](../live/README.md). Reduce each observed failure to a local case with one change at a time. Keep the native outcome, the mod policy and untested assumptions separate.
2. Freeze the exact integration commit in a clean worktree. Run offline CI and the isolated Unity pair together with the first signed-in route. Keep the rest of the signed-in sessions sequential on this PC. A test worker never controls a second copy of the shared Steam profile.
3. Use the [field procedure](../docs/LIVE-REGRESSION.md) for the 18 baseline trips and the extra checks above. Record both roles, plugin hash and game version. Confirm zero exit codes, unchanged game configuration and saves, and restored screen settings. Repeat failed and unverified cases. A successful generic connection never proves a feature.
4. Keep local logs, user paths, saves and images of the game private. Publish the smallest useful measurements, replay commands and limitations in [verification](VERIFICATION.md). Add the matching version through `tools/Record-TestedBuild.ps1`. Keep extra observations tied to the DLL under test.
5. Use the [protected PR and release process](../CONTRIBUTING.md). Compare the final package against the tested DLL after the squash. Download the release using the anonymous installer path and verify a clean install and repeat update. Both players should see the same build ID and protocol.
