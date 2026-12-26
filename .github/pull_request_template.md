## What changed

Describe the change and why it helps players or maintainers.

## Verification

- [ ] Added regression coverage for any changed behavior.
- [ ] Ran `pwsh -NoProfile -File ./tools/Invoke-CI.ps1` from a clean commit.
- [ ] Checked the diff and release contents for unintended game files, personal information and credentials.

List any manual or multiplayer checks separately from simulations. Include rollback instructions for changes to settings, protocol or dependencies.

## Gameplay and parallel work, when applicable

- Identify the stock action observed or the Hill Crew rule being added. Describe the first difference and the expected outcome.
- Link the smallest repeatable case, its command and any failing seed. Mark recorded and synthetic checks separately.
- For a fresh game run, give the build, tested commit, plugin SHA-256, scenario, elapsed time and result. Identify unrun checks separately, including loaded cable or two-PC play.
- For parallel changes, list reviewed worker commits and any shared changes. Update `sprint/VERIFICATION.md` with reusable results. Leave local paths, raw logs and personal data out.

See `docs/LIVE-REGRESSION.md` and `docs/TEAM.md` for the procedure.
