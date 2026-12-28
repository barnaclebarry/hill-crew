# Physical hooks and field anchors

## Offline replay

From the checkout root, use PowerShell 7 and the shared .NET 6 SDK. The hook script also accepts an installed SDK on PATH.

```powershell
pwsh -NoProfile -File ./sprint/Check-Contract.ps1
pwsh -NoProfile -File ./tests/Hooks/Run.ps1
pwsh -NoProfile -File ./Build.ps1 -Mode Test
./Build.ps1 -Suite Hooks
./Build.ps1 -Suite Winch
./tests/Hooks/PickerTrial.Tests.ps1
./tools/Test-Bindings.ps1 -SnapshotKey $key
```

The hook suite covers both driver roles. See `BUILD.json` in each release for exact test counts. All game objects, inventory and peers in these runs are synthetic.

- `Program.cs` exercises one truck socket S1, a tree A1, a right hand and observers. It checks denied and replayed actions, reach, invalid and ambiguous candidates, despawn, range cancellation, stale frames, replacement and cleanup.
- `RuntimeTests.cs` uses the real late-bound adapter against projected test types. A null first slot leaves the next point at socket 2. It checks wrapped flags, obstruction, candidate refresh failure, dynamic-body rejection, real renderer calls against the doubles and cleanup.
- `PickerTests.cs` checks aimed choices and selection at cable range, including both owners, canceled choices, stale targets and identity changes. `PlacementKeyTests.cs` checks the Use action against projected input doubles.
- `PickerTrial.Tests.ps1` drives the scripted selection and placement procedure against synthetic traces for all eight combinations of local role, truck owner and tree or portable anchor. It runs the stock action, endpoint, cable motion and release checks without launching the game.
- `PortableTests.cs` checks the walker's local Tools action with and without a friend's hook. A held key, duplicate packet or lost readback must never repeat the action. The tests vary cancellation, inventory and anchor observations independently.
- `NativePortableTests.cs` runs the late-bound adapter against doubles of the radial menu, placement state, vehicle inventory and network registry. It checks a registered but disabled radial menu, mismatched local input and winch, cancellation and cleanup after an interrupted action. The [binding probe](../../tools/Bindings/Probes.cs) checks projected signatures against a verified private snapshot. Use its [snapshot key](../../sprint/VERIFICATION.md#reproduce-locally) for `$key` above. Neither test runs a stock transaction.
- `tests/Host/ConvoyTests.cs` exercises all five modules on each of two simulated peers. A distant clip fails, one driver clip succeeds, both temporary lines retire on confirmation and both players complete the trip. The host fixture supplies the ports.

## Integration

The host can register `IHookPort` on the crew bus before startup to override the default. Otherwise `HookModule` detects the stock winch, Unity vectors and physics using `Host.Live`. It remains inert if these projections are missing. The walking module supplies a world-space hand for each walking player. The network module relays host decisions. Only the winch module writes the stock cable on the truck's input owner.

- `HookModule.Pickup` gives the nearest free socket hint within 1.5 m of the hand. Socket numbers start at 1 and preserve holes in the model's array. `CollectUses` supplies the host with all eligible aimed E actions and `Highlight` marks the displayed choice. An aimed door clears the ring.
- `TakeHook` requests a carry. Upon acceptance, the preview is an orange slack line to the glove. It uses world-space line renderers without colliders, joints or forces. `HookModule.Preview` exposes the current target, rejection reason and remaining metres. A green ring and line mark a valid clip.
- A physical E clip requires an accepted carry and an eligible point within 1.5 m of the hand. The host ranks reachable choices using the view. `Use` rechecks the displayed choice. Each peer computes its hints from its own stock list and hand sample. Latency may produce brief differences.
- On foot the Q winch chooser selects an actual socket from either available truck, then shows the native points in that socket's range. `SelectTarget` consumes the selection and issues one manual `Clip` with `Ref = 1` only after a fresh query. A carry restricts the picker to that socket. A missing, obstructed or ambiguous point blocks the clip. A tree retains its exact displayed position. A registered portable hook can jitter by up to 2 mm at the same object ID. The mounted Q menu remains under game control.
- `Clip` rechecks the current socket, hand, stock range and line of sight. The network module receives the socket and a world position. The winch module resolves a stock candidate locally. A positive decision authorizes the attempt. The preview stays until a matching truck's attached readback or cancellation. The shared readback carries the truck and cable ID only. Verify endpoint agreement separately in the game.
- `CancelHook` releases only the free hook. The local preview also clears on changed mode, missing hand, range loss, vehicle replacement, reset and disposal. The winch module handles confirmed cables.
- While walking, Q Tools asks the local player's registered radial menu to open. It calls `PerformToolsMenuAction()` once the game reports the menu open and enabled, then `CloseRadialMenu(false)` if still open. Choose Portable winch, then aim and use E or the game's submit control. A fresh Use press in the preview invokes `PlaceObjectIfValidPoint` with the active button context. Native submit, cancel and click take priority. The item belongs to the walking player regardless of which truck supplies the hook.
- `PortableUiActive` lets the host suspend walking controls during stock input. `PortablePreview` reports the observed screen and cursor hit. The game decides validity and performs the action. The adapter uses the selected item's ID to count local equipped and available slots and observes the player's registered anchor. A count change, UI close or cursor hit alone cannot establish successful placement. Neither the item cost nor replacement behavior is assumed.

## Isolated live verification still open

Run these steps in the separate test setup described in `sprint/PLAYTEST.md`. Nothing here requires the personal game, mods or saves.

1. Confirm `VehicleWinchSystem` can be found on the tracked `VehicleBase`. Verify the model's socket ordering, stock maximum length, attached flag and free-hook availability before and after picking it up.
2. Compare stock menu candidate refresh with `UpdatePotentialAnchorPoints(socketTransform, false, cameraForward)`. This expects a direction, confirmed in build `27598189`. Check whether the menu must be active. Verify `WorldAnchorPoints.Position`, `Collider`, `IsRigidbody`, `IsAnchorInRange(candidate, socket.position)` and Unity linecasts on actual trees. The tree scan excludes movable bodies. Check registered portable anchors and a second truck’s mounted sockets through their own paths.
3. Check the unlit line material, ring visibility and glove alignment on both peers. Walk to a valid tree, obstruct it and retry. Drive past the range limit. Neither truck should move due to a loose hook. Confirm one attachment at the intended endpoint, one stock rope on each screen and no leftover preview on travel.
4. In a disposable solo session, open Tools normally. Verify the item mapped to `OpenPortableWinchAnchorUI` is equipped and available. In a stock build 27598189 Emerald Lake trial the registered menu was disabled until opened. Cancel left one portable winch available, one equipped and no registered anchor. Confirming a valid preview reduced availability to zero, kept one equipped and registered one anchor at the preview point. Returning to Tools offered no further use. These observations leave replacement and other inventories open.
5. Trace the stock item click, `StatePortableWinchAnchorPositioning` preview, `CalculatePlacementValidity` and `PlaceObjectIfValidPoint`. Compare invalid terrain, cancel, confirm and repeat. Record the actual item counts and owner, registered object ID and position before and after each trial. Verify the collider parent against `PlayerRefToPortableWinchAnchorNetworkObject`.
6. Repeat from a walker's Q Tools with both roles. Verify the same native screens and outcomes, no duplicate execution, and that both players see the same resulting anchor. Walk a friend's hook to it, clip and pull. If a replacement changes identity, an old request must fail even at the same position.
7. On the cabin Controls route, begin on foot beside two parked starter trucks with the other player seated. Use `Invoke-PickerRoute -Dir $Dir -Walker Guest -Driver Host` in the supervised field runner. Switch both roles and repeat with the walker as the truck owner. The procedure checks Q cancel, reopen, Tab selection and E confirm beyond hand reach, one owner attachment, R and T motion, neutral and sustained detach. Add `-Portable` in a fresh run with one equipped anchor for the stock cancel, placement and exhausted-item checks. Inspect the paired snapshots and stock traces in the run folder. A solo or scripted result cannot establish an online pass.
