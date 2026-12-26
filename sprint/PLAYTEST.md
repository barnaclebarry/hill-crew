# Three-day co-op playtest

## Current status

**Two real clients passed the local Emerald Lake route.** Use [Over the Hill - Local Co-op](../live/Local/README.md) to repeat it. The guest walked, boarded with approval, rode away from their own truck, got out, picked up and canceled a hook, returned and drove. Each window also passed the foreground control check. See the [measured results](VERIFICATION.md).

The [practice yard](../live/Play/README.md) and the isolated Duo fixture still use simulated trucks and cable forces. The [older solo recording](../live/Evidence/recorded/Solo.json) covers one previous build.

Next, park near a reachable stock tree, attach a real cable and measure pull, stop, payout and detach. For remote operation start with an attached cable so an attachment problem cannot mask a control problem. Check both driver roles. Use two PCs to test simultaneous driving and remote operation, Steam invitations, longer travel, loss and rejoin. Record the first failure before expanding the trial.

**Offline first.** See the [verification report](VERIFICATION.md) for the evidence, [live guide](../live/README.md) for commands and [two-PC trial](../live/Paired/README.md) for the paired procedure.

**Protect personal play.** Build and stage outside Steam. Use a dedicated test copy for live checks. Keep personal saves and other mods separate. Maintainers can cache optional generated references locally with `sprint/DevRefs.ps1`.

## Shared fixture

Use host P1 driving T1 and guest P2 parked in T2 at camp. T1 has passenger seat 1, front socket S1 and a stock tree A1 in range. These are synthetic labels.

1. P2 asks to board T1. P1 denies once, then approves. The host grants seat 1 once. Replay the request. T2 stays parked and only P1 steers T1.
2. P2 exits at rest, takes S1 and clips to A1. P1 approves P2 as operator. Reject motor commands before approval. Reel in while P1 steers, stop, pay out and release. Both peers must see the same cable state.
3. Test a lost stop. Accept the last pull refresh at receiver time 1,000 ms. With no more refreshes, neutral must apply on the first simulation tick at or after 1,400 ms. A normal stop or driver override takes effect on the next tick. Expiry stops the motor and leaves the cable attached. Reject delayed input for the expired grant.

## Solo baseline

The isolated engine and approved supervised Steam test both passed on build 27598189. To reproduce the signed-in route, follow the [native guide](../live/Native/README.md) with the Emerald Lake starter and `-RequireHook`. A 9-event trip can prove the walking loop. The repository baseline requires all 11 events. A carried hook is a preview until the stock system confirms attachment.

## Remaining two-PC matrix

Confirm two separate development setups, isolated saves and cloud state, no active personal gameplay and a safe test window. Another profile in the personal game is insufficient. If unavailable, leave tests UNRUN and continue offline. Use matching builds in a private session. Record the development baseline, model, socket and location. No third-party gameplay mod is required.

| Day | Test and pass condition | Result |
|---|---|---|
| 1 | Establish stock controls. With a stock cable already attached, run step 2's controls and step 3. Swap driver and operator while P1 remains host. | UNRUN |
| 1 | Follow T1 from parked T2 at 50 m, 250 m and 1 km. Check terrain, collision and truck visibility at each stop, then restore T2 controls. | UNRUN |
| 2 | Run the full fixture twice. Both players see the human, carry, clip and release. Reboard, ride away and exit on solid ground. A blocked exit keeps P2 seated. | UNRUN |
| 3 | Disconnect P2 mid-pull. Verify neutral, no stale grant after rejoin and no stuck camera, brake or input. Test driver departure separately. | UNRUN |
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
