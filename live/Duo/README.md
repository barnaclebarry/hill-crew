# Two local game instances

Run the cooperative regression on one Windows development PC. No player input, Steam login, lobby, network account or friend is needed. The test uses the real game executable twice with the same Hill Crew DLL and a separate Wine profile, Unity keyboard and X display for each player. Both processes exit with their disposable containers.

For interactive control, use the [two local practice windows](../Play/README.md). The software-rendered mode below stays on virtual displays and runs the scripted route.

## Run

Prepare the [private Windows lab](../README.md#isolated-real-unity-player) once with the supported Steam build and Docker Desktop in Linux container mode. Keep the image and verified snapshot for later runs. Release users do not need these tools.

| Goal | Command from PowerShell 7 at the repository root |
| --- | --- |
| Focused two-process test with managed substitutes | `./live/Duo/Test.ps1` |
| Fresh two-player Unity run | `./live/Lab/Run.ps1 -Suite Duo` |
| Extra obstructed exits in the isolated Unity lab | `./live/Lab/Run.ps1 -Suite Duo -BlockedExit -Json` |
| Full local CI plus the live pair, with one compact result | `./tools/Test-Candidate.ps1 -RunLab -Json` |
| Full local CI plus only the single Unity engine fixture | `./tools/Test-Candidate.ps1 -RunLab -SinglePlayer` |
| Optional software-rendered displays | `./live/Lab/Run.ps1 -Suite Duo -Mode window -TimeoutSeconds 480` |

The candidate commands require a clean, reviewed Git checkout. The lab verifies the cached installation before launch, builds the production and test assemblies separately and mounts the cache and fixture read-only. It does not stage files in your normal Steam installation. Each player is capped at six CPUs and 9 GiB of memory. The two containers share only the isolated host player's loopback network. They have separate writable filesystems, Wine prefixes and process namespaces. There are no published ports, host network access, shared saves or forwarded Steam credentials.

The lab runs Boot and Engine in both players before the cooperative route. It requires the plugin to be running with the optional HillNet bridge registered. It stops if a normal game session starts. The test uses separate production `GameSession` objects with a two-truck test roster. Their five modules and wire protocol run from the staged Hill Crew binary. The test plugs a private loopback adapter into `INetworkTransport` for this route. The adapter carries the mod's serialized control and movement packets and enforces an ordered, bounded exchange per simulation step.

## Optional blocked exits

`-BlockedExit` adds temporary test curbs to the private Duo course after the last boarding in each driver assignment. With one side blocked, the production exit solver must find the opposite door. With both sides and the two ends blocked, it must reject every regular exit and find a safe outer landing. A short E press must cancel before a fresh one-second hold on the player's private Unity keyboard. Holding past the threshold must produce exactly one approved exit, one transition to walking and a grounded controller at the landing. Both players must agree on the seat, sequence and ground point. The test checks that all four curbs are inactive or destroyed after each assignment.

This exercises Unity collision against **test geometry on seats 0 and 1**. It does not establish rear-seat or stock terrain coverage. The clock advances in 50 ms simulation steps. The ordinary Duo route stays at 980 steps. The optional route takes 1,214. Use `-BlockedExit` again when reading the two logs with `live/Evidence/Read.ps1 -Suite Duo`. Missing or conflicting evidence returns a nonzero exit code.

## Camera rehearsal

Each player's Engine pass runs [ViewEngine](../Engine/ViewEngine.cs) on seven private objects. The fixture reads the transforms of two disabled Unity cameras without taking over the main camera or reading the desktop mouse. The checks cover eye position, follow distance against a solid wall, smooth recovery, separate left and right hood views, floor hits beside each door and restoration of the original lens settings.

The same course becomes a 13-degree incline with 8 degrees of bank. A synthetic truck follows a constant 7-degree steering arc at 1.8 m/s. Across 77 steps the two cameras look sideways and down, sometimes in different directions. The passenger view must clear a fixed wall both when leaning out and when sliding back toward the door. The driver's view must stay aligned with the moving truck. The test rechecks both views beyond the wall and destroys its objects before the 180-frame limit.

This rehearses moving geometry and collision queries in Unity. The [signed-in Controls route](../Local/Proof/README.md#controls-on-emerald-lake) checks actual hood selection, rendered views and driver independence on a parked Emerald Lake truck. Claims about a moving occupied truck on real slopes or near obstacles need a separate field observation.

## What the trip checks

The host is always player 1. The first trip puts the host behind the wheel with a tree target. Both processes release their session state and swap assignments for a second trip with a pre-placed portable anchor target. Only the designated player supplies an action. Each player must observe its own result.

| Stage | Required observation |
| --- | --- |
| Connect | Two distinct processes exchange fresh identities, negotiate the production protocol and see both drivers. |
| Board | The rider leaves a truck. The rider boards a parked truck directly. The passenger loses steering while the driver keeps it. |
| Travel | The driver scripts a six-metre trip. The second process receives measured cab positions on a separate test channel. Both passenger avatars must follow the occupied Unity cab. |
| Carry | Pickup and cancel reach both sides during a deliberate movement packet outage. A second pickup and walk move the visible hook more than two metres. |
| Clip | The correct owner attaches a simulated cable to the expected socket and target. Both receive the cable readback. |
| Operate | The rider holds the pull key. Projected IL2CPP input buttons drive the simulated spool. |
| Lose messages | Motor output must be neutral by 400 ms from the last pulse. A dropped stop is reconciled. A held button stays inhibited until released and pressed again. |
| Release | Neutral preserves the cable. Payout increases length. Only the owner detaches. |
| Recover | Returning home restores controls. After reboarding, over five seconds of command silence releases the passenger. After reconnecting, the rider can board again. |
| Quit | Production cleanup releases the test brake, map, camera and hook before the test objects are discarded. The virtual keyboard is removed. |

The two clocks have independent origins. The test advances them in 50 ms increments and can run several simulation steps per Unity update. A timeout measured here is in **simulation time**. The loss cases drop actual outgoing mod messages while the fixture keeps its synchronization channel alive.

**Coverage boundary.** The controller, collision surface, rendered avatar and hook objects, virtual keyboard, projected game input types and two game processes are live. The truck roster and motion, brake and camera services, target and cable are fixtures. This does not exercise a signed-in Steam lobby, Photon Fusion replication, Joof message delivery, a real driving callback, or a physical cable under load. Keep [two-PC field tests](../Paired/README.md) and the [stock winch trial](../Rigging/README.md) separate.

## Evidence and diagnosis

A complete run requires **3 Boot, 34 Engine and 60 Duo checkpoints per player**. The 26 Engine checks in the [historical 0.2.2 recording](../Evidence/README.md#repository-recording-requirements) omit eight current movement and view checks. The [contract](Evidence.ps1) records the ordered simulation ticks observed on the two-player route. The hosted test runs the same [route](DuoTrip.cs) through the production DLL in two .NET processes and compares both checkpoint sequences to that contract. Its result is simulation only.

The live reader requires a fresh shared run, complementary player identities, matching plugin hashes, reciprocal command and pose counts, and matching SHA-256 digests of the actual transmitted frames in **both** directions. It excludes empty synchronization frames and intentionally lost packets. A copied, malformed or contradictory log fails. Early termination or missing observations cannot pass.

The launcher stores the private result under `artifacts/live/<run>/summary.json`. Host logs are in that directory and guest logs in `guest/`. For the first failure inspect the relevant `duo/events.jsonl`, then the private loader log. To recheck a completed pair without launching either player, set `$run` to the 32-character ID printed by the launcher and run the following.

```powershell
$folder = "./artifacts/live/$run"
./live/Evidence/Read.ps1 -Suite Duo -Run $run -Path "$folder/duo/events.jsonl" -PeerPath "$folder/guest/duo/events.jsonl"
```

Replaying the two streams checks their consistency only. A fresh lab run also verifies both engines, container states and the staged binary. Exit codes are 0 for PASS, 1 for FAIL and 2 for UNRUN. Use the default batch mode for regular testing. Software rendering is slower and needs more memory. A startup failure is a separate attempt and never counts as a pass.
