# Playtest Hill Crew 0.5.0

Use the [player controls](../QUICKSTART.md) with matching builds and wire protocol **7**. Record measured results in [verification](VERIFICATION.md). This is a procedure. A local game pair can show real vehicle movement and replicated controls. A two-PC Steam join needs its own result.

## Quick route for two players

Park side by side on Emerald Lake with clear doors and a winchable tree nearby. Check **F9** for matching versions, **Host** and **Guest** and advancing input counts. Repeat with the other driver.

1. **Check both cameras.** Start on the hood. Look down the near side and at the ground. Toggle **B** twice. Stop and hold **E** through a single exit. Expect first person on foot. Walk, sprint, jump, then try **B**, left-drag orbit, right-drag turning and wheel zoom. Reverse and strafe. The camera should stay steady and pull in near a wall.
2. **Walk the hook.** Approach the other parked truck. Check broken white circles at a distance, solid white in reach and a larger gold ring with a dot on the aimed point. Press **E**. Check the glove, hook and moving rope in both views. Expect no pull. Press **X** once and check the glove and line both clear. Pick up again.
3. **Attach and pull.** Check for new circles on eligible trees, stumps, anchors and another truck. Try an obstructed path, then approach a clear point and name the socket and target before pressing **E** at the clip prompt. Check both cable ends visually. Compare the driver number and length on both screens. Keep throttle at zero. Step clear of the cable and branches until you can see the remote. Hold **T**, release, hold **R**, release, then press **X**. Compare finger presses with the remote, actual line length, tension, movement toward the target above parked drift, neutral and final detachment on both screens.
4. **Tow another truck.** Start fresh with both trucks stopped. Connect a free socket on one truck to a free point on the other. Try once by hand and once with **Q**. Cycle with **Tab** and confirm each end with **E**. Repeat the pull. Watch the cable endpoint follow the moving truck. Before detaching, check the same driver number on both screens and release both keys. Wait for **is winching** to clear. Have the other player take over with **R** or **T** on foot, or `[` or `]` in the driver seat of the truck with the winch. Confirm **X** inside the chooser only cancels selection. A moved or unavailable target must never silently select its neighbor.
5. **Use the game's Tools.** Equip a charged portable anchor on the walking player's own truck. On foot hold **Q**, tap **D** and release **Q**. Try cancel and invalid ground, then place once with **E** on clear ground. Confirm one charge spent, the same anchor visible to both players and no extra cost to reuse it. Clip the rear hook to that anchor. A key held through placement must not run the winch.
6. **Climb and return.** Try a continuous bank and a low ledge with **W + Space**. Compare an empty hand with a carried hook. Test **S** to back down, a blocked landing and a steep face. Walking beyond 60 m should leave the walker on foot. The remote must stop out of range. Move back in range, release the keys and press again. Check **Ctrl+Home** and release movement keys before driving.
7. **Ride together.** Aim at the other truck's right door and press **E**. Only the driver steers. Check independent passenger sightlines, occupied-seat refusal, blocked exit and a safe exit after stopping. Use the left door to drive your own truck. Inspect the hands, feet, seat, garment and gear in motion. Record any clipping or camera discomfort even if the automated checks pass.

To check the portable anchor by hand, run `./live/Local/Start.ps1 -Rescue -Driver Host -Until Anchor -DirectUse` on a prepared test PC. Repeat with `-Driver Guest`. The walker places one anchor through Tools, cancels a Q preview and uses E at the other truck and the anchor. Verify one charge, the same registered anchor after X and a loaded pull. This opt-in route is separate from the release matrix.

## Repeat a failing check

Use x64 PowerShell 7.2 or later at the repository root. Run the relevant offline test first. For real game checks, follow the [one-PC setup](../live/Local/README.md). Use a trusted clean revision, a backed-up disposable slot 5 and an available desktop. Run **one signed-in pair at a time**. Append the flags below to `./live/Local/Start.ps1`. Swap **Host** and **Guest** to reverse roles.

| Check | Fast test without the game | Local game flags |
|---|---|---|
| Walking and seats | `./Build.ps1 -Suite Host` | `-Exercise` |
| Views and movement | `./tests/Foot/Test-Controls.ps1` | `-Controls -Driver Host -Trial Full` |
| Character and glove contacts | `./tests/Foot/CharacterChecks.ps1`, `./tests/Runtime/Test-Hands.ps1` | `-Controls -Driver Guest -Trial Full` |
| Walk-up circles, clip, load and ride | `./tests/Hooks/CarryUse.Tests.ps1` | `-Rescue -Driver Host -DirectUse -Until Drive` |
| Q on your truck and portable placement | `./tests/Hooks/PickerTrial.Tests.ps1` | `-Controls -Driver Guest -Trial Picker -Own -Portable` |
| Portable anchor under load | `./live/Local/Proof/Test-Route.ps1` | `-Rescue -Driver Guest -Until Anchor` |
| Tow by hand or Q | `./Build.ps1 -Suite Hooks`, `./Build.ps1 -Suite Linked` | `-Tow -Driver Host -Hand` for E or `-Tow -Driver Host` for Q |
| Walk out and back | `./tests/Foot/Test-Traversal.ps1` | `-Traverse -Driver Guest -DistanceM 65` |
| Bank comparison and second climb with a hook | `./Build.ps1 -Suite Foot` | `-Traverse -Driver Host -DistanceM 65 -Climb -HookClimb` |
| Motor boundary | `./tests/Hooks/Test-MotorRange.ps1`, `./Build.ps1 -Suite Winch` | `-Traverse -Driver Guest -DistanceM 65 -MotorRange` |

On a prepared development PC, start with `./tools/Test-Candidate.ps1 -RunLab -Json` for CI and the isolated Unity lab. For the supervised release check, run the following once the desktop and disposable profile are free.

```powershell
./tools/Test-Candidate.ps1 -RunLab -RunControls -RunRescue -RunRecovery -RunTogether -DistanceM 65 -Json
```

Both players take turns driving and walking. The release gate includes a shared cabin, both paid repair directions, footsteps, lights, a shove, music, map and ignition checks. It also covers portable selection, tree and anchor recovery, hand and Q towing and a 65 m round trip. The suite measures the 60 m motor cutoff on one of those walks. It also compares the walker and the truck on one bank and requires a second ascent carrying the hook. Run longer walks at 250 m and 1 km, focus switching (`-FocusCheck`) and seated tow reference (`-Tow -Driver Host -Baseline`) separately. A stock observation is a comparison point. Record whether the mod met each criterion.

Use the [solo route](../live/Native/README.md) with `-RequireHook` for all 11 milestones. The historical [engine](../live/Evidence/recorded/Engine.json) and [solo](../live/Evidence/recorded/Solo.json) recordings describe 0.2.2 on game build 27598189. Match binary hashes before attributing a recording to a new release.

## Separate-PC Steam checks

Use matching builds, isolated saves and a private session. Record each result independently. Keep **UNRUN** until tested on two separate PCs.

| Check | Result |
|---|---|
| Join, verify both roles and run the quick route twice with the driver swapped. Repeat with a stock cable already attached. | UNRUN |
| Track a walking player and moving truck at 50 m, 250 m and 1 km. Compare terrain, collision, visibility and return to driving. | UNRUN |
| Disconnect the operator mid-pull. Expect neutral by the first motor tick at or after 400 ms since the last accepted command. Rejoin without stale input. Repeat for driver disconnect. | UNRUN |
| Compare a healthy idle passenger with loss of mod messages for five seconds. Check original controls return, reconnect and board again. | UNRUN |
| Replace a placed anchor just before confirmation. Reject the old target without spending another charge. | UNRUN |
| Change scene or garage. Remove just Hill Crew and check ordinary driving, braking, camera, winch and saves. Repeat with Wheel Tuning if available. | UNRUN |

Log the build ID, game build, vehicle model, route, roles, socket, expected and observed behavior, elapsed time and evidence location. Use **PASS**, **FAIL**, **BLOCKED** or **UNRUN**. Omit room codes and account IDs. If controls stick or a truck moves unexpectedly, stop the test and restore the isolated baseline. Keep personal gameplay separate.
