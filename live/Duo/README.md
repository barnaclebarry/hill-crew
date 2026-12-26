# Two local game instances

Run the cooperative regression on one Windows development PC. No player input, Steam login, lobby, network account or friend is needed. The test uses the real game executable twice with the same Hill Crew DLL and a separate Wine profile, Unity keyboard and X display for each player. Both processes exit with their disposable containers.

For interactive control, use the [two local practice windows](../Play/README.md). The software-rendered mode below stays on virtual displays and runs the scripted route.

## Run

Prepare the [private Windows lab](../README.md#isolated-real-unity-player) once with the supported Steam build and Docker Desktop in Linux container mode. Keep the image and verified snapshot for later runs. Release users do not need these tools.

| Goal | Command from PowerShell 7 at the repository root |
| --- | --- |
| Focused two-process test with managed substitutes | `./live/Duo/Test.ps1` |
| Fresh two-player Unity run | `./live/Lab/Run.ps1 -Suite Duo` |
| Full local CI plus the live pair, with one compact result | `./tools/Test-Candidate.ps1 -RunLab -Json` |
| Full local CI plus only the single Unity engine fixture | `./tools/Test-Candidate.ps1 -RunLab -SinglePlayer` |
| Optional software-rendered displays | `./live/Lab/Run.ps1 -Suite Duo -Mode window -TimeoutSeconds 480` |

The candidate commands require a clean, reviewed Git checkout. The lab verifies the cached installation before launch, builds the production and test assemblies separately and mounts the cache and fixture read-only. It does not stage files in your normal Steam installation. Each player is capped at six CPUs and 9 GiB of memory. The two containers share only the isolated host player's loopback network. They have separate writable filesystems, Wine prefixes and process namespaces. There are no published ports, host network access, shared saves or forwarded Steam credentials.

The lab runs Boot and Engine in both players before the cooperative route. It requires the plugin to be running with the optional HillNet bridge registered. It stops if a normal game session starts. The test uses separate production `GameSession` objects with a two-truck test roster. Their five modules and wire protocol run from the staged Hill Crew binary. The test plugs a private loopback adapter into `INetworkTransport` for this route. The adapter carries the mod's serialized control and movement packets and enforces an ordered, bounded exchange per simulation step.

## What the trip checks

The host is always player 1. The first trip puts the host behind the wheel with a tree target. Both processes release their session state and swap assignments for a second trip with a pre-placed portable anchor target. Only the designated player supplies an action. Each player must observe its own result.

| Stage | Required observation |
| --- | --- |
| Connect | Two distinct processes exchange fresh identities, negotiate the production protocol and see both drivers. |
| Board | The rider leaves a truck. The driver declines, then accepts a new request. The passenger loses steering while the driver keeps it. |
| Travel | The driver scripts a six-metre trip. The second process receives measured cab positions on a separate test channel. Both passenger avatars must follow the occupied Unity cab. |
| Carry | Pickup and cancel reach both sides during a deliberate movement packet outage. A second pickup and walk move the visible hook more than two metres. |
| Clip | The correct owner attaches a simulated cable to the expected socket and target. Both receive the cable readback. |
| Operate | The rider requests control. Driver consent enables pull. Projected IL2CPP input buttons drive the simulated spool. |
| Lose messages | Motor output must be neutral by 400 ms from the last pulse. Dropped revocation messages reconcile. A held button stays inhibited after renewed consent until released and pressed again. |
| Release | Neutral preserves the cable. Payout increases length. Only the owner detaches. |
| Recover | Returning home restores controls. After reboarding, over five seconds of command silence releases the passenger. A fresh handshake and approval allow a new ride. |
| Quit | Production cleanup releases the test brake, map, camera and hook before the test objects are discarded. The virtual keyboard is removed. |

The two clocks have independent origins. The test advances them in 50 ms increments and can run several simulation steps per Unity update. A timeout measured here is in **simulation time**. The loss cases drop actual outgoing mod messages while the fixture keeps its synchronization channel alive.

**Coverage boundary.** The controller, collision surface, rendered avatar and hook objects, virtual keyboard, projected game input types and two game processes are live. The truck roster and motion, brake and camera services, target and cable are fixtures. This does not exercise a signed-in Steam lobby, Photon Fusion replication, Joof message delivery, a real driving callback, or a physical cable under load. Keep [two-PC field tests](../Paired/README.md) and the [stock winch trial](../Rigging/README.md) separate.

## Evidence and diagnosis

A complete run has three Boot checks and 26 Engine checks per player, plus 60 Duo checkpoints per player. The [contract](Evidence.ps1) records the ordered simulation ticks observed on the two-player route. The hosted test runs the same [route](DuoTrip.cs) through the production DLL in two .NET processes and compares both checkpoint sequences to that contract. Its result is simulation only.

The live reader requires a fresh shared run, complementary player identities, matching plugin hashes, reciprocal command and pose counts, and matching SHA-256 digests of the actual transmitted frames in **both** directions. It excludes empty synchronization frames and intentionally lost packets. A copied, malformed or contradictory log fails. Early termination or missing observations cannot pass.

The launcher stores the private result under `artifacts/live/<run>/summary.json`. Host logs are in that directory and guest logs in `guest/`. For the first failure inspect the relevant `duo/events.jsonl`, then the private loader log. To recheck a completed pair without launching either player, set `$run` to the 32-character ID printed by the launcher and run the following.

```powershell
$folder = "./artifacts/live/$run"
./live/Evidence/Read.ps1 -Suite Duo -Run $run -Path "$folder/duo/events.jsonl" -PeerPath "$folder/guest/duo/events.jsonl"
```

Replaying the two streams checks their consistency only. A fresh lab run also verifies both engines, container states and the staged binary. Exit codes are 0 for PASS, 1 for FAIL and 2 for UNRUN. Use the default batch mode for regular testing. Software rendering is slower and needs more memory. A startup failure is a separate attempt and never counts as a pass.
