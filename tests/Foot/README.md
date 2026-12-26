# Walking and seated humans

Run `pwsh -NoProfile -File ./tests/Foot/Run.ps1` from the worktree. The .NET 6 tests use synthetic terrain and a queued ICrew. UnityFixture.cs provides test-only in-memory types for Host.Live. No installed game, loader, save, or mod is used.

## Offline evidence

The suite covers both doors, the rear fallback, missing and uneven support, slope and water limits, capsule clearance, host approval, returning to the home vehicle, menus, gravity, wall slides, walking and jogging, hook pickup and cancellation, attached-cable confirmation and the exact right-glove target. It samples the stance foot for 100 frames at each of four speeds. Remote poses interpolate over 100 ms and stop animating after 350 ms of silence. Missing walking peers are hidden after 3 seconds until fresh data arrives. Seated actors use the current seat transform as soon as it arrives.

The host confirms who carries a hook. Loss or reordering of motion packets must leave that decision intact. The remote animation tests deliver stale poses after pickup, rejection, cancellation and cable readback. The linked tests drop all pose packets at pickup and cancellation with each driver assignment.

The simulated Unity checks exercise keyboard, gamepad, heading, ground rays, water volumes, collision queries, CharacterController movement, primitive construction, material reuse, failure rollback and teardown. Only a local approved walker owns a controller. All 35 visual pieces have disabled and removed colliders. A lost supporting surface for half a second of simulation or a failed controller requests ReturnHome once. A rejected request preserves manual ReturnHome.

## Host integration

- `WalkerModule()` uses UnityFootPort in the plugin. Call `Suspend()` on menus, text entry and focus loss and `Resume()` on return to play. These suppress movement input and new exit requests. The seat module controls driving maps, camera and brakes.
- Defaults are camera-relative WASD and left Shift, or the left stick and stick click. Register `IWalkingInput.ReadAxes()` to supply alternate bindings. `IFootPort` replaces the whole adapter for tests or a specialised backend. The creator disposes any injected port.
- The seat module supplies seat positions at pelvis height. Hand.World follows the right glove. Walking camera targets are 1.55 m above the feet. New SeatPose values update both model and hand immediately. The network module owns network rate limits and permission changes.
- Ground probes exclude triggers, moving rigidbodies, layer 2 and the named Water layer. `WaterBodyRegistry.TryGetWaterSurface` supplies the surface elevation, with a separate ray and volume overlap as a fallback when the binding is absent. A registered `IWaterProbe` takes priority. Invalid depth blocks the exit.
- Default door centres are 1.65 m to either side and 0.18 m forward from the vehicle root, with a 2.8 m rear fallback. The full capsule is 1.82 m tall and 0.30 m in radius. Limits are 0.35 m/s for exiting, 42 degrees for slopes, 0.32 m for a step and 0.42 m of water. These are provisional tuning choices.

## Pending isolated live checks

The isolated Unity fixture verified ground, an avatar, walking, a blocking wall, a moving seat and cleanup. The signed-in solo trip verified a dry exit, hand pose, short walk and driver return. Use [the playtest matrix](../../sprint/PLAYTEST.md) for the remaining combinations below.

1. Verify Unity projection names, keyboard/controller actions, actual heading and loss of focus. Confirm that walking never also drives the parked truck. Check menu and chat navigation.
2. Try each door and rear exit on differently sized vehicles. Test a slope, cliff edge, wheel, closed space, river, bridge, moving platform and unloaded terrain. Confirm ground and water representation before relying on depth rejection. Check for truck-root offsets and missing layer bindings.
3. Have both players inspect the model, player colors, shader, face, seated height and arm reach. Confirm no visible gap between the glove and cable. Check the passenger follows a turning and rolling truck at 50, 250 and 1,000 m from home. Verify camera clearance and cab clipping.
4. Exit, carry, attach, release, board, recover, rejoin and repeat with reversed roles. Check one active local CharacterController only while walking, no active primitive colliders, and no leftover objects or materials on reset or unload. Measure frame time for two animated humans. Confirm late joins and network loss retire obsolete actors.
