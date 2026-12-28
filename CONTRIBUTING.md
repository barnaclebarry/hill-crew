# Development and releases

`master` is the integration branch. Keep it deployable. Use a short-lived branch for each change. The same process applies to fixes, new features and release tooling.

```powershell
git switch master
git pull --ff-only origin master
git switch -c feature/my-change
# Edit the project, add regression coverage and commit your work.
pwsh -NoProfile -File ./tools/Invoke-CI.ps1
git push -u origin HEAD
gh pr create --base master --fill
```

1. Add regression coverage for any change in behavior. Keep commits small and review the full diff.
2. Update the branch from `origin/master` before merging. Resolve conflicts on the branch, then push and wait for CI again.
3. The required **PR regression** check builds and tests the proposed merge on Windows. Resolve open conversations. Use GitHub's squash merge. Delete the topic branch after merge.
4. A successful branch build publishes a development prerelease. A successful integration build publishes the installer and package in Releases. Share the latest release link with players.
5. For a regression, revert the offending commit on a fresh `fix/` branch, add a failing test, and repeat the PR process. Avoid rewriting shared history.

Never commit credentials, local absolute paths, game binaries, generated projections, personal mods or saves. Keep automated setup and testing outside the regular game installation.

## Parallel work and CI

Read the [recovery plan](sprint/RESCUE.md) for the current six assignments and the [live regression procedure](docs/LIVE-REGRESSION.md) for reducing observed behavior to a fast case. Include the originating observation, exact fast test and remaining live verification in your handoff.

Use [one coordinator and up to five workers](docs/TEAM.md) when changes have independent owners. The coordinator consumes reviewed commits as they arrive. A worker runs the affected suite locally and supplies the result with the commit. Avoid six redundant full builds.

| Need | PowerShell command from the repository root |
|---|---|
| Prepare the private compiler cache once | `./tools/Prepare-Build.ps1 -Sdk -LoaderReferences` |
| One module | `./Build.ps1 -Suite Hooks` |
| Replay the observed solo route through production code | `./Build.ps1 -Suite Runtime` |
| Verify the recordings and reader | `./live/Evidence/Test.ps1` |
| Check every managed suite, the installer and release bundle | `./tools/Invoke-CI.ps1 -Slice Package` |
| Check test harnesses, evidence, safety and team workflow | `./tools/Invoke-CI.ps1 -Slice Fixtures` |
| Both jobs in a bounded local worker pool | `./tools/Invoke-CI.ps1` |
| Two managed processes playing both driver roles through the mod on Windows | `./live/Duo/Test.ps1` |
| [Two isolated Unity processes](live/Duo/README.md) and a private co-op fixture | `./live/Lab/Run.ps1 -Suite Duo` |
| Full CI and a fresh two-player Unity trial on a prepared developer PC | `./tools/Test-Candidate.ps1 -RunLab` |
| Add the signed-in [Emerald Lake cabin route](live/Local/README.md) on a reviewed checkout | `./tools/Test-Candidate.ps1 -RunLab -RunField -Json` |
| Release check with cabin, controls, loaded recoveries, towing, distance and uphill comparison | `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -Json` |
| Check window switching and a peer's stock winch while its window is inactive | [Foreground tests](live/Local/Proof/README.md) |
| Compare the game's stock Tools menu with on-foot placement or rejection | [Reference and paired tests](live/Local/Proof/README.md) |

Choose a module from Callbacks, Foot, Hooks, Host, Linked, Net, Runtime, Seats or Winch. The local default caps concurrency at eight workers. Set `$env:HILLCREW_JOBS` from 1 to 10 for the current shell. Each invocation writes per-process logs under `artifacts/parallel/`. Use different worktrees for simultaneous builds. Hosted Package and Fixtures start independently on Windows. Either failing or skipping blocks the required PR check and deployment. A push check has a different name so it cannot satisfy PR protection.

Every candidate runs offline regression. Use the [live test guide](live/README.md) to select the next level based on changed behavior. Keep game execution on a trusted development host. Hosted jobs never need a personal account, Steam installation or self-hosted runner.

## Release policy

- Every branch push runs the Windows build and publishes its successful output to [Releases](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases). Topic branches produce prereleases. A pull request checks the proposed merge separately with a read-only token. Synthetic merge commits are never released.
- The protected `master` requires an up-to-date **PR regression** result from GitHub Actions and resolved conversations. Solo maintainers can merge passing pull requests. Use squash merge for a linear history. Direct pushes, force pushes and deletion are blocked for administrators too.
- The publisher runs on a separate Linux runner with a temporary repository write token. It downloads the verified artifact, checks the commit and all file digests, then compares all six uploaded assets with GitHub's recorded SHA-256 digests before publishing the immutable release. It never runs the downloaded content. Only the current master revision can replace Latest.
- Tags use `dev-VERSION-RUN.ATTEMPT` for development and `vVERSION-build.RUN.ATTEMPT` for integration. Rerun the entire workflow for a new attempt. To recover a bad deployment, submit a revert through a new PR. Use the older ZIP manually while the fix runs.
- A package carries the same installer as the standalone asset. Increment `installerProtocol` for incompatible package changes and make existing launchers fail with a clear upgrade message. Keep the stable asset names and test the downloaded script using a synthetic `HILLCREW_GAME_DIR`.
- After a master release becomes Latest, a separate Windows job checks the six public digests against the build, downloads the same public installer as players, compares it with the reviewed launcher, and runs it twice against a temporary game folder. A failed check after publication needs investigation. The immutable release stays published. Ship a fix or revert through another PR.

Before merging a topic branch, take the same clean checkout and matching CI outputs, then run `./tools/Test-Prerelease.ps1 -Tag <development-tag>`. This verifies all six public downloads against the local build, checks the player ZIP and exercises the synthetic Windows installer. The ordinary one-click installer always tracks Latest, including when downloaded from a development release.

To reproduce the Latest check locally, check out the released commit, run `./tools/Invoke-CI.ps1` and then `./tools/Test-Published.ps1 -Tag <latest-tag>`. ZIP timestamps use the UTC commit time so a rebuild in another time zone can compare the same bytes.

## Optional game-specific verification

Public CI uses synthetic game bindings. From a separate, closed development copy, a maintainer on `master` can run `./sprint/DevRefs.ps1 -GameDir <path> -Capture`. The generated references stay under the local Git directory, shared by worktrees. See [verification](sprint/VERIFICATION.md) to check that snapshot later, even with the loader removed.

The [Windows framework builder](tools/New-FrameworkBundle.ps1) takes `-SnapshotRoot` for build 27598189. It verifies the pinned [upstream MIT sources](https://github.com/Jeffrharr/JoofOTHFramework/tree/eabe5bdf42b7f93972bce20293c052843a78c357) and compiles only the dependency. It removes the optional Proton shutdown watchdog for Windows. A dependency update needs its own versioned asset, license, notice, reviewed digest and installer tests. Never include the reference snapshot in a release.
