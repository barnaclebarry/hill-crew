# Supervised solo replay

`HillCrew.SoloTest.dll` is a lab-only MelonLoader assembly. Keep it out of releases and installers. Follow the [native trial guide](../Native/README.md) to build, back up, stage, verify and restore. Label the evidence **scripted solo**. The passive probe observes the run independently.

## What the supervisor controls

A human or explicitly authorized agent selects a disposable profile, Solo, map and vehicle through the game UI. For a fresh trial at Staging, `Trip.ps1 -Depart` requests one Enter press through Unity's Input System. If a spawn map appears, the supervisor must select an uncovered cabin. For an already parked truck, omit `-Depart`. Neither route launches Steam or sends OS-level keystrokes.

Keep the game focused, with no keys held and the truck parked on clear ground. The staged slot must match both the selected profile and loaded save header. The fixture requires one local player, one truck, local input authority, a fresh input callback and the expected input map. No network transport may be present. Staging uses the lobby UI. The replay starts only in an unpaused driving session.

## Route and evidence

The replay uses explicit action chords so a nearby door and a hook socket cannot compete for the same press. It leaves camera control with the supervisor. Each walking step converts the route's world heading into right and forward axes using the current first-person or follow view. An unavailable or invalid heading stops the step with `abort-axes`.

- **Ctrl+E** requests a checked exit. After the walker settles, the recipe can approach a nearby free socket if the path is clear.
- **Ctrl+G** takes the hook and **Ctrl+B** cancels it when pickup is available. The recipe returns to the door after a socket approach. `-RequireHook` makes both observations mandatory for the supervisor's verdict.
- The fixture supplies walking axes one step at a time, walks about 2.1 m outward and returns. Production ground and clearance checks stay active. **Ctrl+J** requests the original driver seat.
- A blocked route, stall or failed board can request **Ctrl+Home** once while guards remain valid. The result `recovered` fails normal boarding acceptance. Require `complete` and passing probe evidence.

The [recorded Emerald Lake starter trial](../Evidence/recorded/Solo.json) observed 11 milestones, including free-hook pickup and cancellation. The supervised trip took 12.5 seconds from Staging. The probe's 57.724 seconds include startup. No nearby anchor was available. The recipe issues no stock clip, anchor placement, drive or winch motor command. Manual controls and multiplayer require separate trials.

## Interlocks and diagnosis

The supervisor issues single-use requests after the appropriate `lobby` or `ready` signal. Pre-arming disables the replay. Each request expires after 45 seconds and has a 20-second limit after claim. The route aborts at 19 seconds. Losing fresh input for over 1.5 seconds, losing focus, pausing, changing profile or session, adding a peer or moving the truck can stop the run. The vehicle speed limit is 0.1 m/s. The fixture releases its keys and restores the previous walking provider on cancellation.

Inspect `solo-state.txt` for the waiting guard, `depart-result.txt` for `released`, `solo-progress.txt` for the last phase and `solo-result.txt` for the terminal code. An `abort-*` code or missing result requires investigation. Do not resubmit a request or reuse the run.

## Synthetic checks

Run from the repository root without launching the game. The tests use temporary files, a substitute operator and managed runtime doubles. The Solo tests require normal boarding and both hook observations with the camera still and while turning in both views. They also check that revocation and an invalid heading end the replay and restore the original input provider.

```powershell
pwsh -NoProfile -File ./live/Native/Test.ps1
pwsh -NoProfile -File ./live/Native/Test-Trip.ps1
pwsh -NoProfile -File ./live/Solo/Test.ps1
```
