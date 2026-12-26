# Hill Crew test yard

For the actual Emerald Lake map and two real game windows, open **Over the Hill - Local Co-op**. See the [one-PC setup guide](../Local/README.md). The separate simulator shortcut is called **Hill Crew - Practice Yard**.

**These are custom views of a simulation.** They show a separate test course while two game processes run the mod in the background. Neither player loads an Over the Hill map or joins a Steam lobby. See [where the actual co-op playtest stands](../../sprint/PLAYTEST.md).

On a prepared Windows development PC, double-click **Play-HillCrew.cmd** at the repository root. For a desktop icon, run `./live/Play/New-Shortcut.ps1` once in PowerShell 7. Keep the checkout in place. The shortcut starts the current code in this folder. Review any new code before running it.

The two windows open side by side, usually within a few seconds. Give both games about a minute to load after that. You can also start Docker Desktop first. The launcher starts it if needed. Reopening the shortcut brings back the pair. **Closing either window ends both players.** No invitation or Steam login is needed.

## Try a ride

1. Start in the amber **Player 2** window. Press **E** to get out and **J** to ask Player 1 for a seat.
2. Press **Tab** to switch to the teal **Player 1** window. Press **Y** to accept. Both players should appear in the first truck.
3. Hold **W** to drive. Steer with **A** or **D** while moving. Release to stop. Switch back to the passenger with **Tab**, then press **E** to get out.

## Try a winch

1. Press **F5** to reset the yard. Select **Player 2** with **F2**, press **E**, then **G** to take Truck 1’s hook.
2. Walk forward with **W** until the tree is in reach. Press **C**. If prompted, switch to **Player 1** and press **Y** to approve the attachment.
3. As **Player 2**, press **R** to request control. Switch to **Player 1** and approve with **Y**.
4. Switch back and hold **[** to reel in or **]** to pay out. Watch the cable length. Release the key or switch away to stop. Press **X** to detach. The two orange ground anchors also accept a hook.

| Keys or mouse | What happens |
|---|---|
| Click a window or press Tab | Switch control. Both game processes stay connected. |
| F1 / F2 | Select Player 1 or Player 2 directly. |
| WASD or arrows | Drive or walk. Shift jogs on foot. |
| E / J / Home | Get out, board, or return to your own truck. |
| Y / N | Accept or decline a request. |
| G / B / C | Pick up, cancel, or clip a hook. |
| R / V / X | Request, relinquish or revoke, or detach. |
| [ / ] / backslash | Reel in, pay out, or stop. |
| Drag / mouse wheel / F8 | Orbit, zoom, or recenter the camera. |
| F5 | Reset both players, trucks, hooks, grants, and cameras in place. |
| F9 / Esc | Toggle or close help. F9 also shows live plugin messages. |

The buttons below each view are clickable. Single-letter actions in this yard supply their normal Ctrl shortcuts to the mod. The usual **Ctrl+E**, **Ctrl+J** and other mod chords work here too. In a normal Steam session, follow the [actual bindings](../../QUICKSTART.md#controls).

## What runs

Two separate headless game executables load the production Hill Crew DLL in the [isolated lab](../README.md#isolated-real-unity-player). The Windows app draws a custom 3D practice yard from each player's own live observations. It sends only that window's controls back to its process. The plugin handles the walking controllers, animated poses, seat decisions, winch permissions, filtered input and co-op messages. A private loopback connection substitutes for online delivery. The movable trucks and cable lengths are simulated. Trees and anchors are fixed targets. Cable tension does not pull a real vehicle.

The practice yard does not enter a Steam map, load a signed-in save, use other gameplay mods, or test online matchmaking. Keep the [online field test](../Paired/README.md) and [loaded stock cable test](../Rigging/README.md) separate. Normal player packages do not install these developer tools.

## Setup and checks

Prepare the [local snapshot and image](../README.md#isolated-real-unity-player) first. Use Windows x64, PowerShell 7.2 or later, the project’s private SDK and Docker Desktop in Linux container mode. The cached game and lab image stay local. Both game containers have read-only host mounts, no published ports and no external network. A host window talks to its player through Docker standard streams. Losing focus clears held controls. A missing input heartbeat clears them after 320 ms at the next game update.

| Command from the root | Scope |
|---|---|
| `./live/Play/Start.ps1` | Start interactive practice. |
| `./live/Play/Start.ps1 -VerifyUI` | Open both windows, exercise switching and controls, and capture the app's own views. Keep the desktop available for this test. |
| `./live/Play/Start.ps1 -Smoke` | Exercise both desktop connections, seat approvals, travel, hook handling, reel, payout, detach and restart. |
| `./live/Duo/Test.ps1` | Compile the viewer and run two-process managed checks in CI. |
| `./tools/Test-Candidate.ps1 -RunLab` | Run the full scripted [Duo regression](../Duo/README.md) and CI. |

Both desktop checks close the pair when finished. Close interactive practice before running either one. The launcher logs are in `artifacts/play/startup.log` and `artifacts/play/viewer.log`. The latter includes the private run ID for `artifacts/live/<id>/`. Manual practice cannot earn a scripted regression pass. If a game stops, close the pair and reopen the shortcut. If the lab image is unavailable, check Docker Desktop and the snapshot preparation guide.
