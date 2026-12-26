# Repository workflow

Start each change from updated `origin/master` on its own branch or worktree. Do not push to `master` directly. Use a pull request, wait for the required regression check, and merge with GitHub squash merge after authorization.

## Preserve native behavior and regression evidence

For mechanics the game already provides, start with the normal single-player action. Reuse the highest verified stock entry point and leave validation, inventory, object lifetime and physics with the game. Add interaction and observation around it. Hill Crew is open co-op. Friends can directly board available passenger seats and use hooks, winches and anchors without accepting prompts or requesting permission. Keep identity, seating, safe movement, target lifetime and stale input checks. Trace uncertain behavior before assuming its result. Keep unsupported actions unavailable until the native path is established.

Use the [live regression procedure](docs/LIVE-REGRESSION.md) to turn an observed failure into a small deterministic case, vary it and repeat the applicable live check. Record which expectations came from the game, which are Hill Crew rules, and what still needs live proof. Keep sanitized regression cases, the command and remaining gaps in Git.

## When the owner says go

For an agreed multi-part change, the coordinator runs the [team workflow](docs/TEAM.md) without asking the owner to create chats or relay messages. Start up to five independent Astra 6.3 workers alongside the coordinator when requested and available. Use the chat tools to start or resume each worker with its generated prompt. Use a separate branch and worktree per worker. A worker receiving a lane prompt does only that assignment and never spawns a second team.

At kickoff and each material handoff, tell the owner how many people or agents are active, the current capacity, who owns each open task and which checks are running together. Distinguish active chats from prepared worktrees and completed handoffs. Give available workers independent regression, failure reduction or release review work while the coordinator drives the signed-in game. If only the desktop remains, say which sequence is serial and why.

For the recovery milestone, read the [plan](sprint/RESCUE.md), [six assignments](sprint/rescue-wave.json) and [latest verification record](sprint/VERIFICATION.md). Check current branches, handoffs, releases and evidence before resuming. A worktree reserves files. Assign only as many workers as the current session supports and fill slots as they open. For later milestones use the current agreed scope and a fresh plan.

1. Fetch the base. Agree on the shared interfaces first. Give shared code, integration, live trials and publication a single owner. Use `tools/Team/Wave.ps1 Start` for two or more independent assignments. Keep new worker commits off the integration worktree.
2. Every worker owns relevant regression cases and verifies each small checkpoint with a focused suite. Record the reviewed commit, command, result and local log with `Ready`. Return the SHA, summary and remaining risk. Read only the failed logs when needed.
3. As soon as one checkpoint is ready, use `Verify -Lane`, inspect its diff and consume the pinned changes once. Do this while other workers continue. A replacement checkpoint needs a new verification. Check the full wave for overlap and stale checkouts before the PR.
4. Freeze each combined candidate in a clean checkout. Use `./tools/Invoke-CI.ps1` for the offline gate. For a reviewed revision that needs the prepared Unity lab, use `./tools/Test-Candidate.ps1 -RunLab` to run both in parallel and compare plugin hashes. Select any further [live checks](live/README.md) based on the change. A recording never earns a new live pass. For co-op changes, run `./live/Duo/Test.ps1` during development. The candidate command includes both real Unity processes and both driving assignments by default. Distinguish the local loopback verdict from online Paired and loaded-cable field checks.
5. Only the coordinator handles signed-in Steam or a public push under the owner's authorization. Never run unreviewed PR code on a signed-in machine. Use a disposable profile, back up first, quit normally, restore staged files and verify changes. If the owner is playing, continue with managed tests and the cached lab.
6. For actual game replication or framework changes, use the [one-PC field route](live/Local/README.md) when authorized and the PC is free. Add `-RunField -Json` to the reviewed `-RunLab` candidate command to run the signed-in route concurrently with the offline and isolated suites. For release changes to boarding, placement, hooks or winches, use `./tools/Test-Candidate.ps1 -RunLab -RunRescue -Json` to include that route and the four real recoveries with the same package. Run `-FocusCheck` and a `-FocusedWalker` pull separately after changes to window control. Use `-Stock` and `-Stock -ToolsOnly` to refresh the ordinary single-player reference after a game update or a changed native path. Keep signed-in trials out of hosted CI, record the exact plugin hash and report online and unmeasured cases explicitly.

Keep the normal Steam installation, other mods, personal saves, credentials and generated game references out of the checkout. Test installers in synthetic directories. Never use a personal token inside a workflow.

The public repository is independent of earlier private development checkouts. Only push the intended topic branch. Do not publish private history or unrelated branches.
