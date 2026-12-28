# Playtest Hill Crew

Start with a disposable profile on each PC. Use the [controls for your release](../QUICKSTART.md) and compare the build ID and protocol printed by each installer. Both players need the same build. Check the [verification record](VERIFICATION.md) for measured results. A one-PC pair can test real vehicle movement and replicated controls. A two-PC Steam join needs a separate result.

## Quick route for two players

Park side by side on Emerald Lake with clear doors and a winchable tree nearby. Check **F9** for matching versions, **Host** and **Guest** and advancing input counts. Repeat with the other driver.

1. **Check both cameras.** Start on the hood. Look down the near side and at the ground. Toggle **B** twice. Stop and hold **E** through a single exit. Expect first person on foot. Walk, sprint, jump, then try **B**, left-drag orbit, right-drag turning and wheel zoom. Reverse and strafe. The camera should stay steady and pull in near a wall.
2. **Walk the hook.** Approach the other parked truck. Check broken white circles at a distance, solid white in reach and a larger gold ring with a dot on the aimed point. Press **E**. Check the glove, hook and moving rope in both views. Expect no pull. Press **X** once and check the glove and line both clear. Pick up again.
3. **Attach and pull.** Check for new circles on eligible trees, stumps, anchors and another truck. Try an obstructed path, then approach a clear point and name the socket and target before pressing **E** at the clip prompt. Check both cable ends visually. Compare the driver number and length on both screens. Keep throttle at zero. Step clear of the cable and branches until you can see the remote. Hold **T**, release, hold **R**, release, then press **X**. Compare finger presses with the remote, actual line length, tension, movement toward the target above parked drift, neutral and final detachment on both screens.
4. **Tow another truck.** Start fresh with both trucks stopped. Connect a free socket on one truck to a free point on the other. Try once by hand and once with **Q**. Cycle with **Tab** and confirm each end with **E**. Repeat the pull. Watch the cable endpoint follow the moving truck. Before detaching, check the same driver number on both screens and release both keys. Wait for **is winching** to clear. Have the other player take over with **R** or **T** on foot, or `[` or `]` in the driver seat of the truck with the winch. Confirm **X** inside the chooser only cancels selection. A moved or unavailable target must never silently select its neighbor.
5. **Use the game's Tools.** Equip a charged portable anchor on the walking player's own truck. On foot hold **Q**, aim at **Tools** and release **Q**. Choose the portable anchor. Try cancel and invalid ground, then place once with **E** on clear ground. Confirm one charge spent, the same anchor visible to both players and no extra cost to reuse it. Clip the rear hook to that anchor. A key held through placement must not run the winch.
6. **Climb and return.** Try a continuous bank and a low ledge with **W + Space**. Compare an empty hand with a carried hook. Test **S** to back down, a blocked landing and a steep face. Walking beyond 60 m should leave the walker on foot. The remote must stop out of range. Move back in range, release the keys and press again. Check **Ctrl+Home** and release movement keys before driving.
7. **Ride together.** Aim at the other truck's right door and press **E**. Only the driver steers. Check independent passenger sightlines, occupied-seat refusal, blocked exit and a safe exit after stopping. Use the left door to drive your own truck. Check that the seated body stays hidden. After stepping out, inspect the hands, feet, clothing and equipment in motion. Record any clipping or camera discomfort even if the automated checks pass.

To check the portable anchor by hand, run `./live/Local/Start.ps1 -Rescue -Driver Host -Until Anchor -DirectUse` on a prepared test PC. Repeat with `-Driver Guest`. The walker places one anchor through Tools, cancels a Q preview and uses E at the other truck and the anchor. Verify one charge, the same registered anchor after X and a loaded pull. This opt-in route is separate from the release matrix.

## Try the co-op fixes with a friend

Take turns as the driver for these checks. For any blocked step, note the vehicle and which player saw the prompt. Use the build ID from the installer when reporting an issue.

| Where to try it | What each person should see |
|---|---|
| Beside your truck | Hold **Q** to see the icons. Release over the centre, then walk immediately. The mouse should stay captured. Open Photo from the wheel. The view should start at your eyes, even when the truck is behind you. Close it without taking a photo. |
| At a narrow exit | Check the occupied seat indicator. When one side is blocked, hold **E** through the alternate exit preview. After stepping out, face a gap, toggle **C**, walk through in a crouch and check your partner sees the crouch. A low ceiling should keep you down. |
| On a slope | Jump at an edge and let yourself fall. Stay on foot. Look down in first person, then check your full shadow and your partner's view. Toggle **L** on foot and again as a passenger. Both players should see the beam. Listen for the switch, doors and different footfalls. |
| In the same cabin | Let the passenger set the radio with **Q**, open the map with **M** and change its zoom. Compare the chosen station and map position. Check that the driver's controls and view stay available. Only the cabin occupants should share the radio. |
| Beside a damaged truck | Bring a repair kit and face the other truck. Choose **Q → Tools → Repair kit**. Cancel once with **X**, then repeat and press **E** on the intended truck. Verify one kit from the helper and a matching repair. When hands are free, line up and hold **H** at the push prompt. |
| At a recovery | Reuse a tree after your partner detaches. Visit a tipped truck, compare the exposed rings in both views and check the chosen socket stays attached as it rolls upright. Compare **E** with the Q selector. |
| On a suitable roof | Jump or climb onto the parked truck. Have the driver start slowly. Walk, crouch and look around while the driver steers and brakes. Jump off. The rider should carry momentum once and return to walking. |
| At a lake | Approach from a low bank. Swim, stop to tread for 30 seconds and switch between first person and follow with **B**. Ask your partner to watch from shore. Record an opposite-shore crossing separately from returning to the entry bank. |
| At a challenge | Board before the start. Call out the marker numbers to each other and stay seated until the finish. Compare the notification with **F9** after it fades. Record the session tally and any saved reward separately. |
| With a group | While parked, count the displayed seats. Where a rear row is available, fill all four. Turn toward each door, look down and let one player leave. Verify the other occupants keep their seats and sightlines. Reboard before moving. Record two trucks carrying two people each as a separate result. |
| At a pickup | Use a bed with a solid floor. Try walking, crouching and **J** to sit or stand. Hold **Z** on a marked grip with free hands. Check release and reboarding as the truck moves slowly and stops. |
| On a clear, level track | Coast at walking speed with the driver's brake released. A passenger holds **G**. Compare the lever and speed on both PCs. Release **G** before driving again, then test that the driver's brake still works. |
| On a side slope | Repeat the same short route without a rider, with the rider in the centre and again with the rider uphill. Compare suspension travel and body roll from the driver's seat. The uphill player can use **Z** at a grip. |
| At a bump | Make one gentle pass and one harder stop. Watch the exposed rider tumble and recover. Confirm the seated passenger stays in the cabin. Check both clients agree on the landing and the rider regains control. |
| On a muddy track | Watch tyre spray reach another player. Compare mud on boots, hands and clothes, then walk into water and check which parts wash clean. Try a snowy route separately and watch for melting. |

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
