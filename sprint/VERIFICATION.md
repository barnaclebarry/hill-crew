# Hill Crew 0.2.1 alpha verification

The test target is Windows x64, *over the hill* Steam build `27598189`, MelonLoader 0.7.3 and .NET 6. See [QUICKSTART](../QUICKSTART.md) for installation, controls and removal. The release ZIP's `BUILD.json` gives the exact revision, plugin digest, test counts and binding status of that archive.

## Evidence

| Check | Result for this development target | What it establishes |
|---|---|---|
| Private snapshot | 138 files verified against the capture manifest. Three loader libraries match the pinned release byte for byte. | Repeatable local reference set independent of the current play installation. |
| Member lookup | 21 expected members present. | Required names exist. |
| [Typed API checks](../tools/Bindings/Probes.cs) | Seven groups compiled with zero warnings and errors. | Session, input, seats, walking, winch, anchors and UI calls match the checked signatures. No game code runs. |
| [Managed Harmony callbacks](../tests/Callbacks) | PASS | The pinned Harmony library applies a postfix to our fixture, edits a local outgoing sample, changes to one fallback on a simulated failure, and removes the patch. |
| [Runtime simulation](../tests/Runtime) | PASS | Keyboard and overlay, mixed control modes, water depth, tree and ground-anchor identity, menu, focus, vehicle loss, interrupted projections and unloading. |
| [Two plugin instances](../tests/Linked) | PASS | A simulated host and guest exchange serialized messages, swap driver assignments, handle denial and acceptance, walk, board, clip, operate, detach, disconnect and rejoin. Both clients advance and dispose the split player iterators. A five-second silent link restores passenger controls. |
| [Module suites](../tests) | PASS | Authority, command expiry, motor override, exits, visual motion, seat ownership, hook range and inventory state with synthetic data. |
| [Live play](PLAYTEST.md) | UNRUN | Actual IL2CPP patching, game physics, shader visibility, camera tracking, terrain streaming, controller and wheel behavior, two computers, and other mods require isolated testing. |

The [public HillNet API](https://github.com/Jeffrharr/JoofOTHFramework/blob/master/HillNet.cs) was reviewed for channel registration, discovery, messages and ticking. Tests simulate the framework and do not run a third-party gameplay mod.

## Findings applied to the build

- The local input callback is `VehicleInput.Fusion_INetworkRunnerCallbacks_OnInput`. Its second argument is a Fusion `NetworkInput` value. The mod uses typed `TryGet` and `Set`, preserves unrelated input, and avoids resimulation. A missing callback or incompatible projection moves to one fallback at a time. The `GetFrameInput` fallback is solo only.
- IL2CPP exposes `ActivePlayers` through wrappers. The generic iterator supplies `Current`. Its separate non-generic and disposable projections expose `MoveNext` and `Dispose`.
- The winch candidate method takes the socket, a camera-filter flag and a unit camera direction. An empty addition count still requires checking the current list. The vehicle owner repeats range, collider and identity checks against local objects before selecting a point.
- A registered portable anchor can be clipped after ordinary in-game placement. Replacements at the same position must receive a new ID. No walking action spends inventory or calls a placement RPC.
- The water registry reports surface altitude. The mod subtracts ground height and refuses invalid or deep water. The layer-based query remains available if the registry binding is absent.
- An interrupted game read ends the old session, drops control grants and restores local controls before retrying. A passing simulation cannot establish how the native camera or a missing vehicle responds.
- A blackout could previously lose the only cancellation message and leave a stale operator on one peer. Packet format 4 compares existing grants every 250 ms and retires exact mismatches. Checks cannot issue commands or keep a motor running. A reapproved operator must release a held key before a new press can move the cable.
- In 0.2.0, stress seed `241226` exposed a visual mismatch at simulated time 3,093,025 ms. The driver could receive a pickup decision while still drawing empty hands until a new movement packet arrived. The 0.2.1 animation uses the accepted hook decision and cable readback. The linked suite drops all movement packets across pickup and cancellation for both driver roles. It checks the hands before movement resumes.

## Extended multiplayer test

The [stress test](../tests/Linked/Stress.cs) uses two copies of the managed fixture at a 25 ms timestep. Commands arrive in order after one to four ticks. The simulator duplicates about 5% of commands, loses about 20% of poses, alternates which player updates first and discards all messages during every third pull. It leaves the operator's key down after contact returns. The driver must keep steering, the passenger must never generate the driver's winch signal, and fresh control requires a new approval.

| Case | Trips | Full outages | Longest observed cutoff |
|---|---:|---:|---:|
| Host driving, guest with tree hook | 180 | 60 | 400 ms |
| Guest driving, host with pre-placed anchor | 180 | 60 | 400 ms |

These are local simulated times since the test cut the link. They do not measure real network latency, winch force or a physical rope. The standard build repeats three trips per assignment. The two stress scenarios count once each in the standard suite total. The per-frame checks in the long run are separate.

After a full build, run the longer version in the checkout with the private SDK.

```powershell
$dotnet = Join-Path (./tools/ToolPath.ps1) 'dotnet/dotnet.exe'
& $dotnet ./tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 180 748221
& $dotnet ./tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 180 241226
```

## Reproduce locally

Use the commands in the [build guide](../README.md) for the self-contained offline suites. With an existing verified snapshot, the following commands run entirely in the Git checkout. They do not read the current Steam build or use the live game directory.

```powershell
$cache = Join-Path (git rev-parse --path-format=absolute --git-common-dir) 'crew-refs'
$key = (Get-ChildItem $cache -Directory -Filter '27598189-*' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).Name
./tools/Test-Bindings.ps1 -SnapshotKey $key
./tools/Stage.ps1 -SnapshotKey $key
```

The private snapshot stays in the development checkout. On another machine use the SDK and pinned loader references to build from source. Without a snapshot, `./tools/Stage.ps1` records the binding check as UNRUN. The package verifier rejects extra entries and checks all five payload digests against `SHA256SUMS.txt`. The Git archive supplies the source for the same commit.

## Next live checks

Start with the [isolated playtest](PLAYTEST.md). Check ordinary steering first. In a safe spot, confirm F9 shows new local samples. Test a dry exit, walk a short loop and return through the left door. Try a tree and then a pre-placed ground anchor. Check both driver roles in a private co-op session, including a lost stop, rejoin and travel away from the parked vehicle. Keep the usual play installation separate.
