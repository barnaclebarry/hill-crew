# Hill Crew recovery plan

**Open co-op.** Friends board an available seat and use the hook, anchors and winch immediately. No approval, permission, or separate claim button. Preserve stock gameplay rules, occupant consistency, session identity and stale input protection. Historical approval checks describe pre-change builds only.

**First playable goal** — In the real Emerald Lake map, get out, walk the hook to a tree, attach it, winch the truck free, stop, pay out, detach, board the same truck and drive away. Reverse the driver and operator. The full goal adds placing a new stock ground anchor on foot and repeating the recovery with it. The initial vehicle capacity is one driver and one passenger.

[Worker assignments](rescue-wave.json) · [Team workflow](../docs/TEAM.md) · [Turning observations into fast tests](../docs/LIVE-REGRESSION.md) · [One-PC setup](../live/Local/README.md) · [Cable checks](../live/Rigging/README.md)

## Resume from 0.3.0

[Results by role](VERIFICATION.md) · [Shortest test for each change](PLAYTEST.md)

The baseline shipped in [PR 8](https://github.com/barnaclebarry/rv-over-the-hill-yet/pull/8). The recovery wave branched from the resulting `a5b3411`. Use the latest protected master for new work, a **fresh wave name** and only the assignments that still apply. Direct interaction uses protocol 5. An old client must update before pairing.

* **Place.** `Ctrl+P` uses the player's equipped item through the stock radial menu's `PerformToolsMenuAction`. The player aims, confirms or cancels in the native preview. Reconcile the item and the registered anchor in both games. On the single-charge starter loadout, cancellation kept one available, placement left zero available and one equipped.
* **Attach.** Carry a hook to an eligible stock point. Read nearby trees from the game even where they lack a collider. Match the stock point and pass the truck socket in body-local space to `AttachToAnchorPoint`. Confirm both ends of the real cable. A portable anchor can have a separate child collider and a different registered body.
* **Operate.** Project only the requested winch buttons onto the driver's ordinary outgoing input. Keep the stock motor and rope solver. Use one `ReleaseWinch` edge to detach. Require one second of continuous clear observations in **both** games. A guest's first predicted frame can roll back.

<details>
<summary>Historical baseline before the wave</summary>

Check the current commit, verified runs and release before resuming. Skip any completed baseline merge. Never allocate this wave on a revision missing `live/Local`.

| Evidence on 26 December 2026 | Implication |
|---|---|
| 26 December 2026, master at `2e908c6`, [public player build 0.2.2](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/v0.2.2-build.23.1). No open PR at the time of review. | Fetch again on go. Publish the working two-window baseline before branching the next implementation wave. |
| Local `feature/local-field` at `1f340a8` has the 0.2.3 fixes. The previous DLL `0116F6F6637A…` passed the signed-in cabin and focus checks. The new DLL `CA4742D79C8D…` passed the headless two-process lab and the rendered engine lab after a shader fix. | Recheck the exact new DLL. The last combined report was red on the previous version. Keep its failure and the later partial passes distinct. |
| Two genuine local games already walk, replicate the free hook, board by permission, ride and drive on one PC. The earlier cabin route measured 5.61 m together and 3.20 m independently. | Keep the existing cabin route as the fast regression check. Spend the next game sessions on actual attachment, loaded physics and stock inventory. |
| The code has `IPortablePort`, placement consent and inventory reconciliation. No native implementation is registered. Native clip and winch paths exist, with incomplete live proof. | Complete the missing stock transaction. Exercise the existing cable and authority paths before rewriting them. |

</details>

## Use the game's single-player behavior as the reference

**Hill Crew adds the human interaction and handoff between players. Over the Hill owns the underlying gameplay action.** Prefer the ordinary item, menu or control action. When a person on foot needs a different interface, adapt the aim or input and preserve the game's validation and confirmation. A lower-level method is acceptable only with evidence that it preserves the original checks and side effects. If no verified route exists, leave that interaction unavailable, preserve the ordinary game controls and report the unresolved step.

| Behavior | Native path to verify | Hill Crew's role |
|---|---|---|
| Place a portable anchor | On build `27598189`, the generated game bindings expose `StatePortableWinchAnchorPositioning` derived from `StateTerrainObjectPlacement`. Inspect the ordinary item action, preview, `CalculatePlacementValidity`, `PlaceObjectIfValidPoint` and `PerformObjectPlacement`. The names establish availability only. | Route a walker’s requested position to the proper player, and use the game's placement flow. Leave ground eligibility, item costs, object creation and replacement to the game. Do not call the raw placement RPC to skip the normal flow. |
| Select a point | The current adapter reads `CarWinchPoints`, refreshes `WorldAnchorPoints`, checks `IsAnchorInRange` and requests the stock car and world point selections. Trace the normal manual sequence and compare the effective target. | Carry and display the free hook. Identify the intended point and reject stale or ambiguous requests. Audit the existing range calculation, sight check, fixed-object classification, 1.5 m hand reach and 0.2 m matching tolerance. Separate walking usability and message matching from stock eligibility. |
| Winch and detach | The mod merges the current direction into the driver's outgoing game buttons. Observe real attachment, rope length, tension, stall, slip and movement. Verify the normal release and detach behavior. | Route direct operation and discard stale input. Never write a force, rope length, tension, transform or inventory value to manufacture an outcome. A free-hook preview has no physical authority. |

**Evidence before integration.** The coordinator captures a compact reference from ordinary solo play with passive instrumentation and Hill Crew gameplay overrides inactive, in the approved disposable environment. Repeat through the mod with the same build, equipment and comparable starting conditions. Record the stock action, owner, call order, result and side effects for success, denied placement, cancellation and repeat use. Compare physical outcomes within measured variation. Include a real loaded pull. A binding, synthetic replay or successful method return alone cannot pass the test. The game should perform each confirmed action once, with both clients observing the result.

**Calibrate inventory costs with the actual game.** Recheck available uses, equipped count, registered body, cancellation and refusal on every new build. One spent charge does not establish replacement behavior. Synthetic inventory and cable behavior belongs in test fixtures alone.

## Original schedule and handoff points

**Six assignments, one integration owner.** The coordinator owns the signed-in desktop and publication. Fill the available worker slots. With three implementers start Course, Hooks and Ground. Give the first free slot to Motor, then Network and Crew. On a larger team bring these lanes forward. A waiting assignment can keep its worktree while the worker tackles a different ready case.

| Trigger | Coordinator | Other capacity |
|---|---|---|
| Go | Confirm the ordinary game is closed and the PC is available. Verify the baseline using the combined command below. Check foreground control separately on the same DLL. | Course designs the stock solo comparison and studies cabin evidence and target selection. Hooks traces target-to-stock selection. Ground identifies the stock transaction and equipment. Prepare cases in private scratch space while the baseline is under review. |
| Baseline passes locally | Open the baseline PR, check both hosted runs and review the prerelease. Merge through protected master and check the published package. If the just-tested source changes, repeat affected gates. | Continue test cases and API research. Do not start from the older public tree. |
| Updated master is available | Pin the merge. Allocate six branches once. Validate the published baseline alongside coding. | Work independently on stock reference cases, adapter code and failure cases. A worker waiting for a live result hands off the exact reproduction and takes another assignment. |
| First field survey and testable cable path | Run an early real-game trial on a clean candidate. Capture the first failure, both end states and the candidate hash. | Reproduce failures offline while the desktop handles the next independent trial. Test motor operation against an existing attached cable independently of walking or placement. |
| First tree rescue passes | Put a verified candidate on the local shortcut for early play. Record any remaining limits. | Finish ground placement, reversed roles, disconnect recovery and longer passenger travel. |
| Full candidate passes | Review all six pins, validate, publish by PR, verify anonymous download and double install, and repin the launcher. | Workers address only reproduced failures. Run the online checklist with a second player when available. |

**Planning targets, measured from the start of implementation** — First native target and equipment answer within 30 minutes, a tree recovery candidate in the first 2–4 hours, and the full local loop within a day if the game's placement API and equipment are available. These are targets. Report the first blocker as soon as it is known. Give the working tree route to the owner while portable work continues.

## Work ownership

| Assignment | First useful checkpoint | Finish line and focused tests |
|---|---|---|
| **Course** | Passive survey in the real cabin run for a reachable stock point, available socket, range, equipment and stock cable state. | An opt-in rescue route with short checkpoints and matching evidence from both processes. Use the existing rigging observer. Preserve manual play and the old cabin route. Run route and rigging fixtures. |
| **Hooks** | One driver-side stock tree selection followed by an actual matching attachment. | Tree and already placed anchor, visible carry, release, cancellation, duplicate and stale target rejection. Own all of `NativeWinchPort.cs`, including native readback and detach. Run Hooks and Winch. |
| **Ground** | Trace the normal item action and placement interface, including cancellation and replacement. | Let the game validate terrain and handle stock costs. Allow direct placement, reconcile the stock result and guard against ambiguous retries. Run Hooks and a binding probe. |
| **Motor** | With a pre-attached stock cable, prove driver input and remote input without a driver prompt can change length in both directions. | Release, explicit stop, handoff, stall, lost command and changed cable. Maintain steering and unrelated bits. Run Winch and Callbacks. |
| **Network** | Both role assignments with stale or duplicated requests and control on a changed cable. | Disconnect, rejoin, stale identity rejection, five-second silent link recovery, fresh input and a compact two-PC checklist. Run Net, Linked and Paired fixtures. |
| **Crew** | Both players can board and exit in either role. A blocked or moving exit is refused safely. | Visible human, hand, camera, parked home truck, seat and controls stay consistent at distance. Run Foot, Seats and People. Check at 50 m and 250 m, then 1 km as a soak after the short trip passes. |

**The coordinator owns shared files.** Keep `src/Shared/CrewV1.cs`, the existing message format and the public request types stable. If the verified native flow fits the existing adapter, Ground supplies `NativePortablePort.TryCreate(ICrew crew)` returning a nullable `IPortablePort`. Register that service before `host.Start()` when supported and when a test service is absent. If the interface assumes the wrong transaction, revise it before connecting it. Own the shared controls, HUD, session and world integration, source and launcher manifests, final installer, diagnostics, version and release notes. Hooks alone changes native target and cable readback. Motor alone changes outgoing input. Course alone edits route actions and evidence. A shared contract change gets one small coordinator-owned commit with a compatibility test.

## Keep the desktop off the critical path

1. **One branch per assignment, one test owner per change.** Workers run the smallest relevant suite in their own checkout. Post a reviewed SHA, command, result, log digest and one remaining risk through `Ready`. Use unique log names so the next check cannot invalidate a prior handoff. No private game files, credentials, or account data go into a branch.
2. **Integrate continuously.** Run `Verify -Lane` and inspect the diff as soon as a checkpoint is ready. Cherry-pick only the unconsumed commits in order. Store the last consumed SHA per lane. A later checkpoint needs another verification. Test adjacent modules immediately. Keep one integration topic branch open from the new master. Avoid six competing merges that move the common base.
3. **Two clean checkouts.** Freeze each candidate in a detached test worktree. The integration branch stays free for the next reviewed changes. Queue only the newest unscheduled candidate per affected route. Finish any active game session normally. Record the exact commit and DLL. Never transfer a pass to a changed binary.
4. **Spend one launch on several observations.** Select an actual eligible tree or travel to it in-game. Run the reference stock operation and the walking operation separately. Reuse the same session only after both views confirm the parked, empty-handed, detached state with no active command. Restart normally on uncertain reset. A missing item or valid target is a visible blocker, never a passing assertion. Keep the compact results and inspect raw logs only for a failure.
5. **Use the right environment.** Managed tests and isolated Unity jobs can continue while the PC is in use. Only the coordinator runs the signed-in pair, one session at a time, with backed-up disposable slot 5 and the original Steam libraries. Keep Wheel Tuning and the ordinary game installation independent of development. If the PC is occupied, do not interrupt play. External automated key taps were unreliable. Use fixed in-game controls in explicit exercise mode and check foreground selection separately.
6. **Capture a permanent regression.** Follow the [live regression procedure](../docs/LIVE-REGRESSION.md). Reproduce the first divergence in a small fixture, demonstrate the failure, fix it, then repeat the same live scenario on the release DLL.

## Acceptance in the actual game

| Test | Required observation |
|---|---|
| Existing cabin path | Two real game processes, same Emerald Lake area and two dynamic server trucks. Guest walks, boards without prompting, cannot drive as passenger, travels with Host, exits, carries and cancels the hook, returns and drives. Check both focus assignments. |
| Stock reference and tree recovery | Establish a known working cable with stock controls, then repeat by walking the hook to a real game tree. Confirm the intended socket, endpoint and new attached cable from the driver, with the other game observing the same connection. Refuse an invalid or ambiguous target. |
| Loaded pull | Compare against a stationary or free-roll control. Observe actual tension, shortening and truck movement toward the fixed anchor without throttle assistance. Verify both views agree after settling. A button bit, an animation, a shorter slack rope or an approved request alone cannot prove loaded recovery. |
| Manual operation | Reel in and pay out at least 2 cm on the same cable under appropriate conditions. Observe neutral and retained attachment on release, stop and handoff. No preliminary input or driver confirmation. A lost refresh must go neutral on the first simulation tick at or after 400 ms. Test the exact timing offline and use the live observer's sampling allowance separately. Deliberate detach clears the same cable. Swap roles. |
| Ground point | Aim on valid terrain while on foot. Confirm one execution of the normal placement action, matching stock inventory and object behavior, both players observing the result, and a successful clip and pull. Refusal and invalid ground must match the stock reference. Retries must never cause a second transaction. A pre-placed anchor is separate evidence. If stock is unavailable, identify the legitimate in-game prerequisite and keep this item open. |
| Shared vehicle and recovery | Check both roles, direct boarding and refusal when full, safe exits, passenger camera, walk and return, truck separation and loss of the mod channel. Restore camera, controls, handbrake and home vehicle. |
| Release and real online trial | Stable package and local tests share the DLL. Public installer passes two clean installations on a synthetic target, preserves unrelated mods and serves no test DLL in the player package. Verify actual Steam invitation, simultaneous steering and remote pull, latency, departure and rejoin with two independently signed-in PCs. Local play is available before this last trial. |

## Coordinator commands

Run from a clean, reviewed checkout with a free desktop and backed-up disposable profile. Use the quick cabin gate for a cabin change. Use the complete recovery gate for a release. It already includes the cabin gate. Run the focus checks separately.

```powershell
./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json
./live/Local/Start.ps1 -FocusCheck
./live/Local/Start.ps1 -Rescue -Driver Host -Until Pull -FocusedWalker
```

The first command overlaps offline CI, the isolated Duo suite and the signed-in cabin route. It then runs tree-to-ride and portable-anchor recoveries for both driver assignments, one session at a time. Each run must match the candidate DLL and leave saves and mods unchanged. For the quicker cabin gate, substitute `-RunField` for `-RunRescue`. Select Guest then Host for the focus check. Keep Guest selected throughout the focused walking rescue. Never treat a recorded sample as a fresh run.

From a clean coordinator checkout at the fetched master tip, allocate the next wave with a unique name. These commands illustrate a new wave. Use the generated prompts to start or resume worker chats.

```powershell
$base = git rev-parse --verify refs/remotes/origin/master
$plan = (Resolve-Path ./sprint/rescue-wave.json).Path
./tools/Team/Wave.ps1 Start -Wave rescue2 -Base $base -Plan $plan
./tools/Team/Wave.ps1 Status -Wave rescue2 -Diff
```

During implementation, use `./tools/Team/Wave.ps1 Verify -Wave rescue2 -Lane hooks` for an individual checkpoint, substituting the correct lane. Before the release PR run `./tools/Team/Wave.ps1 Verify -Wave rescue2` for all six. Review the actual integrated tree, run the release candidate and require GitHub's protected PR regression plus the build checks. Verify the uploaded prerelease, squash through the PR, then match the master release assets and the installed shortcut to the tested DLL. Download the updated [installer](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) once the matching master build is published. Keep a separate record of what still needs two PCs.
