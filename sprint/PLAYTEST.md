# Test open co-op

Use [the real one-PC pair](../live/Local/README.md) on a prepared Windows development machine. Keep the regular Steam install, personal saves and other mods separate. The [verification record](VERIFICATION.md) describes measured results. The procedures below specify what to check each time.

## Start with the fastest relevant test

| Change | Development check | Real game check |
| --- | --- | --- |
| Walking, seats or input | `./Build.ps1 -Suite Host` and `./live/People/Test.ps1` | `./live/Local/Start.ps1 -Exercise` |
| Anchor selection and reach | `./Build.ps1 -Suite Hooks` | `./live/Local/Start.ps1 -Rescue -Driver Host -Until Clip` |
| Winch controls and cable identity | `./Build.ps1 -Suite Winch`, `./Build.ps1 -Suite Linked` | `./live/Local/Start.ps1 -Rescue -Driver Guest -Until Pull` |
| Placement and stock inventory | `./live/Local/Proof/Test-Route.ps1` | `./live/Local/Start.ps1 -Rescue -Driver Host -Until Portable` |
| All recovery actions before a release | `./tools/Test-Candidate.ps1 -RunLab -Json` | `./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json` |

The final command includes the cabin run, then tree recovery with a passenger drive and a separate portable recovery with each player driving. Keep the two-window desk free. Only use a trusted clean build with the backed-up disposable slot. The stock reference and foreground switching checks run separately.

## Walk through the recovery

1. Start with two parked trucks. Exit one truck and walk to the other. Take the free bumper hook with **Ctrl+G**. Check both views. The loose line should exert no force.
2. Carry the hook to one clear, reachable stock tree. Turn out of reach and confirm the clip hint disappears. Step back and clip once with **Ctrl+C**. Check the cable owner, socket, fixed endpoint and length on both clients.
3. Leave the throttle at zero. Hold **[** to reel under load. Compare chassis travel toward the fixed endpoint against parked drift. Release, check neutral with the same cable, hold **]** to pay out, let go and press **Ctrl+X**. Both players should see the cable stay detached.
4. Go to the right door and press **Ctrl+J**. The passenger boards immediately. Only the driver should steer. Drive, stop and get out. Use **Ctrl+Home** to recover your original truck.
5. In a fresh session use **Ctrl+P** on foot. Choose the equipped portable anchor, cancel and check the remaining count. Confirm on valid ground, check one stock charge and locate the placed object in both views. Carry the rear hook to it and repeat the loaded recovery. Reuse of the point must cost nothing.
6. Swap players. Check a passenger entering while the owner is outside, an occupied seat, safe dismount, a blocked door and a lost control message. A silent operator must stop by the first motor tick at or after 400 ms since the last accepted command. Releasing and pressing again must work without touching the driver's keyboard.

## Solo baseline

The isolated engine and approved supervised Steam test both passed on build 27598189. To reproduce the signed-in route, follow the [native guide](../live/Native/README.md) with the Emerald Lake starter and `-RequireHook`. A 9-event trip can prove the walking loop. The repository baseline requires all 11 events. A carried hook is a preview until the stock system confirms attachment.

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
