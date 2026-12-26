# Winch control and verification

## Offline replay

From a checkout with the shared .NET 6 SDK, run the following in PowerShell.

```powershell
$sdk = Join-Path (git rev-parse --path-format=absolute --git-common-dir) 'crew-tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME = Join-Path $PWD 'artifacts/cli'
$env:NUGET_PACKAGES = Join-Path $PWD 'artifacts/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& $sdk run --project tests/Winch/WinchTests.csproj -c Release -p:UseSharedCompilation=false
```

A local `dotnet` with the .NET 6 SDK also works. The project has no external package dependencies. The combined `./Build.ps1 -Mode All` includes this replay and also requires the pinned loader references.

The winch suite runs with simulated driver and operator roles. See the release record for the current counts.

| Test | Observed result |
| --- | --- |
| NetworkReplay, P1 host driving, P2 operating | Last command at driver time 1000 ms. The dropped stop left pull active at 1399 ms and neutral at 1400 ms. The cable stayed attached. |
| NetworkReplay, P2 guest driving, P1 operating | Last command at driver time 71000 ms. Pull remained active at 71399 ms and went neutral at 71400 ms. The cable stayed attached. |
| Both paired runs | A fresh press on the same cable sustained payout for 625 ms via 125 ms refreshes. Explicit stop retained the line. The operator saw stall and load, then the driver issued one release and both observed detachment. |
| NetworkReplay with late truck discovery, both drivers | The initial cable report arrived before the helper could see the truck. A fresh report at 1000 ms made the stationary cable selectable on foot. Motion required a new press. Length changes retained the 125 ms interval and detach was immediate. This ordering still needs verification in an online session. |
| MotorTests and ModuleTests | Opposed controls, a held button across detach, driver override, focus, timeout, disconnect handling, invalid truck generations, a missing port read, late commands, rejected clips, reset and disposal. |
| NativeTests | Managed stand-ins for stock attachment, rope length, load, stall and slip. A boxed input sample retained independent steering, throttle and unrelated button bits. Solo re-entry restored driver input with the cable attached. |

## Integration

1. The coordinator registers the fresh outgoing input callback. Call `WinchModule.MergeNative(Truck truck, object networkInputData, long nowMs)` on the local driver only. For a value type, box the sample once and copy the modified box back before submitting it. Skip resimulation. Do not feed a previous merged sample back as the next original.
2. `WinchModule.Bind` looks up an optional `IWinchPort` through `IServiceProvider`. The default uses `Host.Live` and `crew.FindTruck` to resolve `Il2Cpp.VehicleWinchSystem`. Custom input adapters can project the three button bits through `MergeInput(truck, liveCable, original, nowMs)` using a current owner read. Use the same local monotonic clock as `Frame.NowMs`.
3. Send semantic press and release events. Reel or pay out on the occupied truck or, while walking, the last rigged truck or nearest attached cable. The first press starts a stroke. The winch refreshes a held direction every 125 ms. Releases, opposing controls and stock driver winch input stop the stroke. Changing directions requires a fresh press. Detach is a separate action.
4. Call `Suspend()` on menu or focus loss and `Resume()` after recovery. A reset clears session state. Set `WinchModule.Diagnostics = true` during a short isolated test for per-sample button projection and owner readback logs. The module reports an unconfirmed selection or release after two seconds. It never retries an operation automatically.

## Live verification still open

The [offline API check](../../sprint/VERIFICATION.md) now covers build `27598189`. The remaining checks need an [isolated playtest](../../sprint/PLAYTEST.md).

- Verify the game reaches the outgoing callback for both keyboard/controller and wheel. Compare a stock run with a friend operating the winch. Log driver tick, original buttons, merged buttons, rope length, load, stall and slip. Verify the input owner and state authority agree.
- The two Select methods notify a stock UI screen that is absent on foot. Revalidate the driver's socket, operator's hand, range, line of sight, and fresh stock anchor. Submit the game’s `AttachToAnchorPoint` exactly once using `VehicleWinchSystem.ToLocal`. Require the correct local and world endpoints within 0.2 m.
- Verify endpoint projection for the local socket and fixed anchor. An observable endpoint change, detachment or read failure invalidates the cable identity. A detach and reattach to identical endpoints entirely between samples can be indistinguishable. Moving vehicle targets are outside this first loop.
- Confirm `DetachOwnWinch` under load stays released on both machines. Test driver override, dropped stop, interrupted menus, re-entry and disconnection. Confirm the stock attach/pull action never grabs another target on release.
- Test an existing stock portable anchor. Both peers must observe the same network ID before attachment. Verify that a replacement or invalid anchor cannot satisfy an earlier clip. For new anchors, check the walking Tools path and inventory separately.
