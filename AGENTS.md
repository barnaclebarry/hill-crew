# Repository workflow

Start each change from updated `origin/master` on its own branch or worktree. Do not push to `master` directly. Use a pull request, wait for the required regression check, and merge with GitHub squash merge after authorization.

Run the local CI entry point and add a regression test for changed behavior. Keep the normal Steam installation, other mods, personal saves, credentials and generated game references out of the checkout. Test installers in synthetic directories. Never use a personal token inside a workflow.

The public repository is independent of earlier private development checkouts. Only push the intended topic branch. Do not publish private history or unrelated branches.
