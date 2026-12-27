# Test open co-op

Use [the real one-PC pair](../live/Local/README.md) on a prepared Windows development machine. Keep the regular Steam install, personal saves and other mods separate. The [verification record](VERIFICATION.md) describes measured results. The procedures below specify what to check each time.

## Start with the fastest relevant test

| Change | Development check | Real game check |
| --- | --- | --- |
| Walking, seats or input | `./Build.ps1 -Suite Host` and `./live/People/Test.ps1` | `./live/Local/Start.ps1 -Exercise` |
| Anchor selection and reach | `./Build.ps1 -Suite Hooks` | `./live/Local/Start.ps1 -Rescue -Driver Host -Until Clip` |
| Winch controls and cable identity | `./Build.ps1 -Suite Winch`, `./Build.ps1 -Suite Linked` | `./live/Local/Start.ps1 -Rescue -Driver Guest -Until Pull` |
| Placement and stock inventory | `./live/Local/Proof/Test-Route.ps1` | `./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable` |
| Movement, contextual E and both views | `./tests/Foot/Test-Controls.ps1`, `./tests/Seats/Views/Test-ViewTrial.ps1` | `./live/Local/Start.ps1 -Controls -Driver Host -Trial Full` |
| Q, placement and own truck | `./tests/Hooks/PickerTrial.Tests.ps1` | `./live/Local/Start.ps1 -Controls -Driver Guest -Trial Picker -Own -Portable` |
| E pickup and tree clip under load | `./tests/Hooks/CarryUse.Tests.ps1` | `./live/Local/Start.ps1 -Rescue -Driver Guest -DirectUse -Until Drive` |
| 0.4.0 release | `./tools/Test-Candidate.ps1 -RunLab -Json` | `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -Json` |

The release command includes one cabin run, two walking and camera runs with a borrowed winch, two own-truck portable picker runs, two tree recoveries with a passenger drive and two loaded portable recoveries. Both players take each role. Keep the two-window desk free. Only use a trusted clean build with the backed-up disposable slot. The stock reference and foreground switching checks run separately.

## Check the camera and movement

Start with a hood view. Inspect the near tire and ground, look down the length of the truck, then return to forward. Toggle **B** twice. Stop and press **E** once. Hold it through the transition and verify you stay outside. On foot check eye height, free look, walking, sprinting with Left Shift and one jump per Space press. Toggle **B** to third person. Run forward and backward, then left and right for five seconds. The view should stay steady. Orbit with left drag, turn with right drag and adjust distance with the wheel. Check the camera shortens at a wall and recovers smoothly.

Board with **E** at the other truck's right door. The passenger looks down the opposite side while the driver looks forward. Try both seat assignments and inspect each local capture. Repeat on a slope and in motion when testing a new vehicle. A passing numerical check still needs a human assessment of visibility and comfort.

## Walk through the recovery

1. Start with two parked trucks. Exit one truck and walk to the other. Take the free bumper hook with **E**. Check both views. The loose line should exert no force.
2. Carry the hook to one clear, reachable stock tree. Turn out of reach and confirm the clip hint disappears. Step back and clip once with **E**. Check the cable owner, socket, fixed endpoint and length on both clients.
3. Leave the throttle at zero. Hold **R** to reel under load. Compare chassis travel toward the fixed endpoint against parked drift. Release, check neutral with the same cable, hold **T** to pay out, let go and press **X**. Both players should see the cable stay detached.
4. Go to the right door and press **E**. The passenger boards immediately. Only the driver should steer. Drive, stop and get out. Use **Ctrl+Home** to recover your original truck.
5. In a fresh session hold **Q**, tap **D** and release **Q** on foot. Choose the equipped portable anchor, cancel and check the remaining count. Confirm on valid ground, check one stock charge and locate the placed object in both views. Carry the rear hook to it and repeat the loaded recovery. Reuse of the point must cost nothing.
6. Swap players. Check a passenger entering while the owner is outside, an occupied seat, safe dismount, a blocked door and a lost control message. A silent operator must stop by the first motor tick at or after 400 ms since the last accepted command. Releasing and pressing again must work without touching the driver's keyboard.

Also try the range picker. Tap **Q** on foot, select a free socket with **E** and select a reachable point with **E**. Exercise both trucks and change targets with Tab. Confirm a removed or ambiguous point cannot attach. Try **X** before confirming, then check cancellation during a carry and detachment with the line active.

## Solo baseline

The historical 0.2.2 engine and supervised Steam recordings both passed on build 27598189. Compare DLL hashes before attributing a result to a release. To reproduce the signed-in route, follow the [native guide](../live/Native/README.md) with the Emerald Lake starter and `-RequireHook`. A 9-event trip can prove the walking loop. The repository baseline requires all 11 events. A carried hook is a preview until the stock system confirms attachment.

## Remaining two-PC matrix

Confirm two separate development setups, isolated saves and cloud state, no active personal gameplay and a safe test window. Another profile in the personal game is insufficient. If unavailable, leave tests UNRUN and continue offline. Use matching builds in a private session. Record the development baseline, model, socket and location. No third-party gameplay mod is required.

| Day | Test and pass condition | Result |
|---|---|---|
| 1 | Establish stock controls. With a stock cable already attached, run step 2's controls and step 3. Swap driver and operator while P1 remains host. | UNRUN |
| 1 | Follow T1 from parked T2 at 50 m, 250 m and 1 km. Check terrain, collision and truck visibility at each stop, then restore T2 controls. | UNRUN |
| 2 | Run the full fixture twice. Both players see the human, carry, clip and release. Reboard, ride away and exit on solid ground. A blocked exit keeps P2 seated. | UNRUN |
| 3 | Disconnect P2 mid-pull. Verify neutral, no stale command after rejoin and no stuck camera, brake or input. Test driver departure separately. | UNRUN |
| 3 | Verify an idle healthy ride and loss of just the mod command channel. At five seconds of silence expect the original controls to return. Reconnect and board again. | UNRUN |
| 3 | Use an anchor placed through the game. Both players must see the same endpoint. Replace it just before the clip and verify rejection of the old ID. Hill Crew must spend no inventory. | UNRUN |
| 3 | Check a garage or scene transition, then remove only Hill Crew. Verify normal controls and saves. | UNRUN |
| 3 | Optional compatibility repeat only if Wheel Tuning is independently available in the isolated setup. Record versions. | UNRUN |

## Evidence per attempt

Copy one row per attempt. Use PASS, FAIL, BLOCKED or UNRUN. Omit account IDs and room codes.

| Run / build | Fake or live | Driver / operator | Expected / observed, elapsed ms | Result | Log or clip / owner |
|---|---|---|---|---|---|
| 0.2.2 · 27598189 | Isolated Unity | No account | Batch engine checks over 7,549 ms | PASS | [26 milestones](../live/Evidence/recorded/Engine.json) |
| 0.2.2 · 27598189 | Scripted single player | Local driver | Exit, carry, cancel, walk, board in 12,500 ms from Staging | PASS | [11 milestones](../live/Evidence/recorded/Solo.json) |

**If blocked** — Keep driver-operated winching when remote control fails. Limit travel to the last verified distance if streaming fails. Mark the original tests failed or blocked.

**Rollback** — On uncontrolled motion, lost controls or a conflict with personal gameplay, stop development testing. Restore only the isolated development baseline and verify ordinary driving when safe. Never stop a personal game.
