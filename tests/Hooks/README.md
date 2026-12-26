# Physical hooks and field anchors

## Offline replay

From the checkout root, use PowerShell 7 and the shared .NET 6 SDK. The hook script also accepts an installed SDK on PATH.

```powershell
pwsh -NoProfile -File ./sprint/Check-Contract.ps1
pwsh -NoProfile -File ./tests/Hooks/Run.ps1
pwsh -NoProfile -File ./Build.ps1 -Mode Test
```

The hook suite covers both driver roles. See `BUILD.json` in each release for exact test counts. All game objects, inventory and peers in these runs are synthetic.

- `Program.cs` exercises one truck socket S1, a tree A1, a right hand and observers. It checks denied and replayed actions, reach, invalid and ambiguous candidates, despawn, range cancellation, stale frames, replacement and cleanup.
- `RuntimeTests.cs` uses the real late-bound adapter against projected test types. A null first slot leaves the next point at socket 2. It checks wrapped flags, obstruction, candidate refresh failure, dynamic-body rejection, real renderer calls against the doubles and cleanup.
- `PortableTests.cs` uses the shared bus with simulated driver and carrier roles. It checks refusal, inventory owner and count, explicit permission, cancellation, delayed confirmation, replacement and a failed optional adapter. No test spends an actual item.
- `tests/Host/ConvoyTests.cs` exercises all five modules on each of two simulated peers. A distant clip fails, one driver clip succeeds, both temporary lines retire on confirmation and both players complete the trip. The host fixture supplies the ports.

## Integration

The host can register `IHookPort` on the crew bus before startup to override the default. Otherwise `HookModule` detects the stock winch, Unity vectors and physics using `Host.Live`. It remains inert if these projections are missing. The walking module supplies a world-space hand for each walking player. The network module relays host decisions. Only the winch module writes the stock cable on the truck's input owner.

- `HookModule.Pickup` gives the local socket hint. A yellow ring marks the nearest free socket within 1.5 m of the hand. Socket numbers start at 1 and preserve holes in the model's array.
- `TakeHook` requests a carry. Upon acceptance, the preview is an orange slack line to the glove. It uses world-space line renderers without colliders, joints or forces. `HookModule.Preview` exposes the current target, rejection reason and remaining metres. A green ring and line mark a valid clip.
- With two nearby targets, the nearest reachable point wins. A tie or two same-identity candidates within 0.2 m of the chosen position blocks the clip. Selection uses hand proximity, without a separate crosshair. Each peer computes its hint from its own stock list and hand sample. Latency may produce brief differences.
- `Clip` rechecks the current socket, hand, stock range and line of sight. The network module receives the socket and a world position. The winch module resolves a stock candidate locally. A positive decision authorizes the attempt. The preview stays until a matching truck's attached readback or cancellation. The shared readback carries the truck and cable ID only. Verify endpoint agreement separately in the game.
- `CancelHook` releases only the free hook. The local preview also clears on changed mode, missing hand, range loss, vehicle replacement, reset and disposal. Confirmed cables belong to D.
- `Plant` requires an optional `IPortablePort`. A guest's request needs a pending prompt, a matching local driver approval and the original accepted network decision. The driver checks the same inventory and spot again. An owner carrying their own hook consents by pressing Plant. The adapter calls the normal placement transaction exactly once per authorized attempt. A new anchor ID at the requested position and exactly one item spent must both be observed before further spending. An uncertain result locks placement until reconciliation or session reset. No direct item deduction or network spawn occurs in this module.

## Isolated live verification still open

Run these steps in the separate test setup described in `sprint/PLAYTEST.md`. Nothing here requires the personal game, mods or saves.

1. Confirm `VehicleWinchSystem` can be found on the tracked `VehicleBase`. Verify the model's socket ordering, stock maximum length, attached flag and free-hook availability before and after picking it up.
2. Compare stock menu candidate refresh with `UpdatePotentialAnchorPoints(socketTransform, false, cameraForward)`. This expects a direction, confirmed in build `27598189`. Check whether the menu must be active. Verify `WorldAnchorPoints.Position`, `Collider`, `IsRigidbody`, `IsAnchorInRange(candidate, socket.position)` and Unity linecasts on actual trees. Dynamic bodies are excluded.
3. Check the unlit line material, ring visibility and glove alignment on both peers. Walk to a valid tree, obstruct it and retry. Drive past the range limit. Neither truck should move due to a loose hook. Confirm one attachment at the intended endpoint, one stock rope on each screen and no leftover preview on travel.
4. Place a portable anchor in the stock UI. Check the collider parent against `PlayerRefToPortableWinchAnchorNetworkObject`. Replace it while the carrier is approaching. A stale ID must fail, even at the same position. Keep new placement through the mod disabled until the normal inventory transaction has been verified separately.
