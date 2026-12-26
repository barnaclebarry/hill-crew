# Development and releases

`master` is the integration branch. Keep it deployable. Use a short-lived branch for each change. The same process applies to fixes, new features and release tooling.

```powershell
git switch master
git pull --ff-only origin master
git switch -c feature/my-change
# Edit and run the local checks.
git push -u origin HEAD
gh pr create --base master --fill
```

1. Add regression coverage for any change in behavior. Keep commits small and review the full diff.
2. Update the branch from `origin/master` before merging. Resolve conflicts on the branch, then push and wait for CI again.
3. The required **PR regression** check builds and tests the proposed merge on Windows. Resolve open conversations. Use GitHub's squash merge. Delete the topic branch after merge.
4. A successful branch build publishes a development prerelease. A successful integration build publishes the installer and package in Releases. Share the latest release link with players.
5. For a regression, revert the offending commit on a fresh `fix/` branch, add a failing test, and repeat the PR process. Avoid rewriting shared history.

Never commit credentials, local absolute paths, game binaries, generated projections, personal mods or saves. Keep setup and testing outside the regular game installation.
