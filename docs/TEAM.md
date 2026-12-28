# Run a local team wave

Use PowerShell 7.2 or later and Git. Each worker gets a topic branch, a sibling worktree and a private prompt. The coordinator starts the chats and handles authorized publication and integration. The Git tool supports two to six worker directories. For a six-chat budget, use one coordinator and up to five workers.

When the owner requests automatic parallel work and says **go**, the coordinator reads the plan, allocates the worktrees below and starts the chats through the available chat tools. Select Astra 6.3 when available and requested. Bind each chat to its allocated directory and deliver the matching prompt. Reuse its context for follow-up work on the same assignment. The PowerShell script handles checkout isolation and handoffs. The coordinator handles chat creation.

The [release plan](../sprint/ROADMAP.md) includes a three-worker template for each milestone from 0.5.1 through 0.11.0. With four active participants, reserve one coordinator slot and keep the other three on independent work. Use `./tools/Team/Wave.ps1 Preview -Wave cabin2 -Plan ./sprint/waves/work-together.json` to check a template without changing the checkout.

## Make concurrency visible

At the start, report the actual session capacity including the coordinator. List which assignments are running and which are queued. Update that count on handoffs, especially when the team switches to testing. Use the live agent list for active work. `./tools/Team/Wave.ps1 Status -Wave rescue1 -Diff` reports Git handoffs. A prepared worktree or a Ready record does not count as a working agent.

While the signed-in game runs, put a failing trace in the hands of its test owner, run the isolated lab on the same frozen DLL and let the next change proceed in another worktree. Share only the failed checkpoint, command, build, role and a local trace identifier. Verify completed changes as they arrive. If a slot is free, pick the next independent task from the current plan. Keep a single owner for any change to the launcher, protocol or publication process.

## Resume a wave without the previous chat

For the recovery milestone use the [current plan](../sprint/RESCUE.md) and [six assignments](../sprint/rescue-wave.json). These travel with the source. Read the [live regression procedure](LIVE-REGRESSION.md) before turning field observations into fixtures. For a future feature, keep the procedure and create a new plan with its own scopes and acceptance cases.

1. Check the current Git branch, upstream tip, open PRs and [verified results](../sprint/VERIFICATION.md). A dated result belongs to that build. A fresh clone has the plan and tests but no local handoff records.
2. On the same PC, inspect `git worktree list` and the common Git directory returned by `git rev-parse --path-format=absolute --git-common-dir`. For a matching existing wave use `./tools/Team/Wave.ps1 Status -Wave rescue1 -Diff` before resuming. Check `Verify -Lane` against the pinned SHA. Recover the last integrated change from the integration branch and private handoff notes. Use `git cherry-pick -x` for new reviewed checkpoints to preserve origin in the integration branch before squashing.
3. Give free slots the highest-priority ready work. Leave a waiting branch clean while another task proceeds. Return the failed case, seed, reviewed revision and first divergence to the worker. Reuse worker context where available. The coordinator owns the live desktop and shared code.
4. Freeze one candidate per required scenario and combine pending changes into the next one. A detached test worktree can finish while the integration branch advances. Keep the candidate SHA with the results. Never replace a running signed-in session or claim results on a later binary.
5. At PR time include the verified worker SHAs, scope, new fast cases, tested DLL hash, fresh checks and unresolved items in the review. Put durable, non-personal outcomes in the verification record. Keep worktree paths, raw logs and run IDs local. After a squash, the PR and tracked record carry the evidence.

The existing `Fixtures` job calls `./tools/Team/Test.ps1`. It allocates the checked-in rescue plan in a disposable Git repository to validate exclusive ownership, reserved coordinator paths and all six generated prompts. A green fixture run covers the handoff machinery. The coordinator still needs to review real commits, authorize a candidate for live use and score its results.

## Keep integration moving

If a signed-in check is waiting for the desktop, keep its exact candidate in a detached worktree. Start the next local wave from a clean, reviewed coordinator commit that descends from the last fetched master. Use `./tools/Team/Wave.ps1 Start -Wave next -Plan path/to/next.json -Base (git rev-parse origin/master) -Foundation (git rev-parse HEAD)`. The optional foundation separates each lane's changes from inherited work. The tool still rejects a changed master, unrelated history, a moving local head and a dirty checkout. Without that option the starting commit must match master exactly.

Keep dependent work local. After the preceding PR lands, fetch master, create a new branch from it and apply only the reviewed next-release commits. Recheck the combined diff and run CI on the rebased candidate. If the DLL digest changed, repeat the live checks. Publish in release order. A local foundation never grants merge or release approval.

| Owner | Start immediately | Handoff |
|---|---|---|
| Coordinator | Pin the base, shared contracts, validation targets and release branch | Integrate reviewed checkpoints, supervise the single Steam trial and follow the PR through publication |
| Build | Isolate processes and release outputs | Scheduling, installer and packaging checks |
| Observer | Pin check IDs, failure rules and evidence schema | Strict reader, probe and privacy tests |
| People | Implement walking and seat checks | Focused movement, ownership and recovery cases |
| Rigging | Implement hook and motor checks | Focused socket, authorization and cutoff cases |
| Test operator tooling | Prepare reusable setup and teardown | Synthetic rollback, trip and two-PC fixtures |

Adapt these example roles to the change. Assign every shared path to one person. Worker tests can start against unchanged contracts while the coordinator prepares a clean combined checkout. Do not wait for all chats to finish before checking the first candidate.

For each ready lane, run `Verify -Lane`, review the actual diff, then cherry-pick the approved range in the integration worktree. Store the last consumed SHA per lane privately. On a follow-up, verify ancestry with `git merge-base --is-ancestor` and consume only the new commits. Reconcile any divergent branch before continuing. For integration checks that must overlap new edits, create a detached test worktree at the exact integrated SHA. Never move its HEAD while a test runs.

Run focused checks at each handoff. Workers changing co-op behavior can run `./live/Duo/Test.ps1` in their own worktree. Use `./tools/Test-Candidate.ps1 -RunLab` on a stable reviewed candidate to run full CI and the [two-player Unity lab](../live/Duo/README.md) concurrently. One coordinator owns the live pair. Its isolated processes need no signed-in account or second person. Report online transport and stock cable behavior separately. Continue independent review while it runs. Keep the user-facing summary to commit, verdict, duration, missing checks and any failing log location. Use the [live guide](../live/README.md) for the single-owner Steam step. Repeat a live test when its tested behavior, plugin binary or relevant environment changes. Finish with full-wave verification, a source review and the two hosted jobs on the proposed merge.

## When the recovery path changes

1. Start the [passive stock checks](../live/Local/README.md) on the reserved PC while the other lanes run small, independent tests. Reduce each surprising observation to a reproducible case with one counterexample. A different input owner, stale item, or old wire version should be tested before the next launch.
2. During integration use one clean, detached build for the current live trial. Keep the integration branch open to the next handoff. A separate detached build can run `./tools/Test-Candidate.ps1 -RunLab -Json` while the game is occupied. Never rebuild a library inside a running game.
3. On a reviewed, frozen release candidate use `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -RunTogether -Json`. CI and the headless two-player lab run alongside the first live cabin trip. The remaining 17 sessions share the signed-in profile in sequence. Both players take turns with E, Q, the remote, passenger seat and each tow direction. The 65 m Host walk also exercises the remote cutoff. The paired uphill comparison runs first after the cabin, CI and lab pass. The E and Q tows, walks, controls and rescues follow. Read progress with `./tools/Parallel/Read-Field.ps1 -Controls -Recovery -Together -Json`. Keep the other three slots available for reviewing the first divergence, reducing it to an offline case and checking the proposed package. A failed restoration or changed revision stops subsequent launches. Run only the affected checkpoint while debugging.

   When a local interruption leaves the same reviewed checkout in place, add `-ResumeFrom <candidate-id>` to the same command. Use the 32-character folder name reported under `artifacts/candidates`. CI, Duo and the cabin always run again. The other routes can reuse completed reports from that folder only when the previous pass has an intact receipt and the revision, game snapshot, image, plugin, route groups and distance still match. Every reused report goes back through its route validator. The summary lists them in `revalidated`. The interrupted route runs again. To change code or options, start a fresh candidate without this switch.
4. For UI changes recheck `-FocusCheck` and `-Rescue -Driver Host -Until Pull -FocusedWalker`. Repeat with `-Driver Guest`. These runs preserve the real Windows focus guard. Summarize the release with the plugin digest and measured outcomes from both roles. A two-PC test remains separate.

## Allocate from an updated base

Start at a **clean checkout matching the updated `origin/master`**. Refresh that tracking ref through the normal repository workflow first. The script compares local refs and cannot know whether the server has moved.

Run this example from the repository root. Replace the tasks and paths with the current assignments. Use a fresh wave name for each new base or plan.

```powershell
$base = git rev-parse --verify refs/remotes/origin/master
$tasks = @(
    @{ lane='hooks'; paths=@('src/Hooks','tests/Hooks'); task='Test and fix hook cancellation during a reset.' }
    @{ lane='foot'; paths=@('src/Foot','tests/Foot'); task='Test and fix hand pose restoration after a reset.' }
)
New-Item -ItemType Directory -Force artifacts | Out-Null
ConvertTo-Json -InputObject $tasks -Depth 5 | Set-Content ./artifacts/plan.json
$jobs = ./tools/Team/Wave.ps1 Start -Wave reset -Base $base -Plan ./artifacts/plan.json
$jobs | Format-List
$jobs | ForEach-Object { Get-Content -Raw -LiteralPath $_.Prompt }
```

Use lowercase names starting with a letter, up to 31 letters, digits or hyphens. List literal repository paths with forward slashes. A directory owns all its descendants. Overlapping ownership is rejected case-insensitively. Give shared files a single owner. The example creates `../hc-reset-hooks` on `team/reset/hooks` and a corresponding foot checkout. Open each chat at its listed directory and supply that lane's prompt.

The plan, prompts, lock and handoff records live under the common Git directory in `team-waves/<wave>/`. They stay out of commits. Keep logs and local input files in ignored `artifacts/`. Avoid credentials and private gameplay data in all of these files.

## Publish a worker checkpoint

Work inside the assigned checkout. Commit small increments, review the complete diff against the pin, and run relevant tests against that exact commit. For example, in the hooks lane after committing changes, run the following.

```powershell
$sha = git rev-parse HEAD
git diff origin/master $sha --
New-Item -ItemType Directory -Force artifacts | Out-Null
pwsh -NoProfile -File ./Build.ps1 -Mode Test *> ./artifacts/host.log
$verdict = if ($LASTEXITCODE -eq 0) { 'Pass' } else { 'Fail' }
./tools/Team/Wave.ps1 Ready -Wave reset -Lane hooks -Reviewed $sha `
    -Verdict $verdict -Test 'pwsh -NoProfile -File ./Build.ps1 -Mode Test' -Log artifacts/host.log
```

Record the actual command and result, including a failing run. The marker stores the base, reviewed full SHA, verdict, time, command and log path plus its SHA-256 digest. The worker attests to the review and test result. The script checks the pin and evidence integrity. A new commit or a changed log requires another review and handoff. Keep the recorded log in place through integration.

## Check and consume the pins

```powershell
./tools/Team/Wave.ps1 Status -Wave reset -Diff | Format-Table -Wrap
$early = ./tools/Team/Wave.ps1 Verify -Wave reset -Lane hooks
git diff --stat $early.Base $early.Sha --
```

Status lists touched paths, including earlier commits and current edits. `Outside` identifies ownership violations and `Overlap` identifies files touched in multiple lanes. Use full-wave Status to see collisions. Single-lane Verify checks that lane independently while other chats keep working. The coordinator can review its diff and arrange an authorized topic-branch push for early CI under [the repository workflow](../CONTRIBUTING.md).

For combined testing, run from a clean checkout in the same repository. Consume only the full hashes from a successful verification.

```powershell
$pins = @(./tools/Team/Wave.ps1 Verify -Wave reset)
$pins | Select-Object Lane,Base,Sha,Verdict,Log | ConvertTo-Json
```

Full verification returns all pins together or throws. It rejects dirty or missing worktrees, a changed tracking base, wrong branches, loss of ancestry, changes outside ownership, stale HEADs, altered evidence, and missing or failed records. Reverify immediately before use. Integration partners can inspect the exact commits by SHA and combine them in their own authorized test checkout. Nothing here creates a merge, pushes a branch or starts a hosted chat.

## Recovery and regression

Repeat the same Start command to inspect and reuse clean allocations or resume an interrupted allocation. Changed plans and conflicting paths or branches stop the operation. Inspect `git worktree list --porcelain` before resolving any conflict. The coordinator never resets, prunes or removes worker checkouts. If the tracking base advances, review outstanding work and allocate a fresh wave on the updated base.

Run `pwsh -NoProfile -File ./tools/Team/Test.ps1` for the synthetic regression suite. It creates a temporary Git repository and local tracking ref under `artifacts/`, exercises allocation and handoff, then removes its own fixture.
