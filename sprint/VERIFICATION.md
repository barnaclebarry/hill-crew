# Hill Crew 0.2.3 alpha verification

The test target is Windows x64, *over the hill* Steam build `27598189`, MelonLoader 0.7.3 and .NET 6. See [QUICKSTART](../QUICKSTART.md) for installation, controls and removal. The release ZIP's `BUILD.json` gives the exact revision, plugin digest, test counts and binding status of that archive.

## Two signed-in windows on one PC

On 2026-12-26 the [local field fixture](../live/Local/README.md) ran two independent game processes with one Steam account and a Fusion host bound to `127.0.0.1`. The production DLL SHA-256 was `0116F6F6637A8C7FC27A2AC11018E7E86DF709079E64DC608856FBFCE4F5EC9B`. These figures describe an observed run. Hosted CI reports its own live status separately.

| Check | Recorded result |
|---|---|
| Map | Both clients entered Emerald Lake with two visible seated players and two dynamic trucks on the server. |
| Boarding | Guest walked 1.40 m and boarded after Host approval. Guest throttle moved neither vehicle while riding. |
| Movement | Host and Guest both measured 5.61 m for the ride and 3.20 m for the independent Guest drive. Maximum truck disagreement at the two stopped checkpoints was 0.005 m. |
| Hook | Guest exited, picked up a free hook and canceled it. Both views confirmed each change before Guest returned to the original vehicle. |
| Selection | A separate focus run selected Guest, then Host. Only the selected window accepted the in-process Unity exit and return commands. The other driver stayed seated. |
| Time and cleanup | A pinned launch took 60 s to readiness and 82 s through shutdown. The route took 18 s. Saves, mods and Steam Cloud cache were unchanged. Eight display settings were restored. |

The focus check uses Unity keyboard events. External automation taps were unreliable. Test physical keyboard and controller feel during manual play. Public lobby joining, latency between PCs, real hook attachment, payout and pull under load remain unverified.

## Earlier 0.2.2 evidence and offline coverage

| Check | Result for this development target | What it establishes |
|---|---|---|
| Private snapshot | 138 files verified against the capture manifest. Three loader libraries match the pinned release byte for byte. | Repeatable local reference set independent of the current play installation. |
| Member lookup | 21 expected members present. | Required names exist. |
| [Typed API checks](../tools/Bindings/Probes.cs) | Seven groups compiled with zero warnings and errors. | Session, input, seats, walking, winch, anchors and UI calls match the checked signatures. No game code runs. |
| [Managed Harmony callbacks](../tests/Callbacks) | PASS | The pinned Harmony library applies a postfix to our fixture, edits a local outgoing sample, changes to one fallback on a simulated failure, and removes the patch. |
| [Runtime simulation](../tests/Runtime) | PASS | Keyboard and overlay, mixed control modes, water depth, tree and ground-anchor identity, menu, focus, vehicle loss, interrupted projections and unloading. |
| [Two plugin instances](../tests/Linked) | PASS | A simulated host and guest exchange serialized messages, swap driver assignments, handle denial and acceptance, walk, board, clip, operate, detach, disconnect and rejoin. Both clients advance and dispose the split player iterators. A five-second silent link restores passenger controls. |
| [Module suites](../tests) | PASS | Authority, command expiry, motor override, exits, visual motion, seat ownership, hook range and inventory state with synthetic data. |
| [Isolated Unity](../live/Evidence/recorded/Engine.json) | PASS, three Boot checks and 26 Engine checks | Unity 6000.0.75f1 under Wine, actual IL2CPP input structs, virtual keyboard, collision, avatar and moving seat, rendered line geometry and teardown. Both batch and virtual display modes passed. |
| [Signed-in scripted solo](../live/Evidence/recorded/Solo.json) | PASS, 11 milestones | Windows, Emerald Lake starter truck, Wheel Tuning 1.5.0 loaded. A real session, new outgoing input, visible rig and matching hand, exit, hook pickup, cancel, walk and return to driving. |
| [Two local Unity players](../live/Duo/README.md) | PASS, two independent Boot and Engine runs plus 60 Duo checkpoints per process | Two game executables, local test connection, both driver assignments, virtual controls, hook and seat decisions, synthetic winch and link recovery. Online joining and real vehicle replication remain field checks. |
| [Live stock cable and two PCs](PLAYTEST.md) | UNRUN | No clip candidate was available at the spawn. Actual attachment, pull, payout, release, load, passenger travel, remote consent and reconnection need further playtests. |

The [public HillNet API](https://github.com/Jeffrharr/JoofOTHFramework/blob/master/HillNet.cs) informs channel registration, discovery, messages and ticking. The linked tests simulate the framework. Observing an installed gameplay mod load during the solo smoke test establishes only that configuration and route.

## Recorded runs and regression

The two recordings identify the same SHA-256 for the production DLL. The raw logs, game installation, profile and test assemblies stay private. For any release compare `recorded.samePlugin` in its `BUILD.json` before applying these observations to that build. Each hosted invocation performs offline verification and labels fresh live tests `UNRUN`. See the [live test guide](../live/README.md) for repeatable commands and the boundaries of each test.

- With two local game processes, the headless route and the slower software-rendered route each ran 980 synchronized steps. The pair exchanged 537 Hill Crew packets including 234 poses. The test intentionally dropped another 101. Both traffic digests matched across the two processes. These counts describe the verified run and can change with protocol updates.
- Two early attempts with software rendering ended before completion. One guest exited with code 9 before initialization. The next trial timed out after 53 of 60 checks per player. Separate displays at 640 × 360 and an extended deadline passed in 324.4 seconds. A deliberate guest interruption in a separate trial reported player 2, exit 137, a failed pair and successful cleanup.
- The isolated batch invocation took 56 seconds including startup. Its engine milestones spanned 7.55 seconds. A windowed attempt exited before the probe started with code 9. A separate windowed trial passed in 81.9 seconds. The lab reports startup exits and missing checks separately.
- The successful signed-in trial took 12.5 seconds from Staging through return, including selection of the unlocked cabin. The probe recorded 57.7 seconds from load to return. The game-local keyboard exercised Enter, Ctrl+E, Ctrl+G, Ctrl+B and Ctrl+J. Scripted axes took the walker about 2.1 m from the door and back. This did not test a physical controller or wheel.
- [Runtime replay](../tests/Runtime/RecordedTrip.cs) uses the recorded action intervals on a flat fixture. It derives nine session and gameplay milestones through the same passive observers. Unity boot and the first frame stay outside managed coverage. The test rejects missing milestones, reordered actions, a clip when no anchor is available, or a failure to restore steering.
- A local comparison on the same pre-release revision and warm tool cache took 110.8 seconds with one worker and 32.2 seconds with eight. Both ran 978 managed assertions, 24 additional simulated trips, 40 installer checks and 11 fixture scripts. The Windows and source archives matched byte for byte. Timings depend on the machine.

## Findings applied to the build

- In the Unity lab, the character could move 0.8 m through a wall on the default layer. The walker now tests capsule clearance along each step in increments of at most 7.5 cm. Terrain and real vehicle variations remain field checks.
- On the starter truck the winch lives on a child component. Resolution now checks the nearest vehicle and any available owner references before use. The managed fixture exercises conflicting and missing owners.
- Ctrl+F opened the game's Feedback screen. Boarding now defaults to Ctrl+J. The old stock layout migrates in memory. Explicit custom shortcuts remain under player control. Both simulated driver roles also check that the former default never requests a seat with the new layout.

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
| Host driving, guest with tree hook | 360 | 120 | 400 ms |
| Guest driving, host with pre-placed anchor | 360 | 120 | 400 ms |

Each row combines two runs of 180 trips. The cutoff measures simulated time since the test cut the link. Real network latency, winch force and rope behavior need separate measurement. The standard build repeats three trips per assignment. Hosted packaging adds 12 per driver. The two stress scenarios count once each in the standard suite total. The per-frame checks in the long run are separate.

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

Repeat the [solo trial](../live/Native/README.md) for changes to the local input or vehicle paths. For new field coverage start at a reachable tree and then a pre-placed ground anchor. Use the [two-PC trial](../live/Paired/README.md) in both driver roles, including a lost stop, rejoin and travel away from the parked vehicle. Check cab alignment, the camera, terrain streaming and controller behavior separately.
