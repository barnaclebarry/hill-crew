# Replay probe evidence

Run locally with PowerShell 7.2 or later on a completed [probe](../Probe/README.md) file. Supply the expected fresh 32-character lowercase hexadecimal run token from the launch record. Never infer the expected token from the log.

```powershell
pwsh -NoProfile -File ./live/Evidence/Read.ps1 -Path ./driver/events.jsonl -Run $trial -Suite Boot
pwsh -NoProfile -File ./live/Evidence/Read.ps1 -Path ./driver/events.jsonl -PeerPath ./guest/events.jsonl -Run $trial -Suite Paired -Json
```

| Exit | Result | Meaning |
| --- | --- | --- |
| 0 | PASS | Every required check passed and both logs, if requested, validated. |
| 1 | FAIL | Invalid input, wrong run, malformed stream, reported failure or contradictory evidence. |
| 2 | UNRUN | Missing file, empty log, missing peer or required observation still absent. |

Only exit 0 satisfies the selected suite. Every row is checked, including after the requested milestones. Any reported failure wins, even outside the selected suite. An ID may recur only once as a downgrade from pass to failure. Unknown IDs, duplicate fields, trailing partial lines, invalid UTF-8, decreasing clocks, reversed bootstrap order, invalid detail, and files over 128 KiB fail validation. Lines must end in LF and fit 2,048 characters.

## Suites

Solo, Rigging and the paired suites require Observe on each participating machine. The [People](../People/README.md) and [Rigging](../Rigging/README.md) checks define the underlying observations.

| Suite | Required evidence |
| --- | --- |
| Boot | `probe-loaded`, `unity-frame`, `plugin-loaded` |
| Observe | Boot plus `session-ready` and `input-callback` |
| Solo | `people-exit`, `people-avatar-hand`, `people-walk`, `people-return` |
| Rigging | `rig-pickup`, `rig-cancel`, `rig-clip-tree`, `rig-reel-in`, `rig-pay-out`, `rig-stop`, `rig-key-release`, `rig-detach` |
| PairedSeats | Driver observes direct boarding. Guest exit, avatar hand, walk, board, passenger suppression and follow, dismount and recovery. |
| PairedRigging | Direct tree clip, remote operation, reel in, pay out, stop and detach. Guest pickup and cancel. |
| Paired | Both paired suites in the same trial. |
| Engine | Separate engine file with all 34 current milestones described below, per player. |
| Duo | Two separate [Duo streams](../Duo/README.md#evidence-and-diagnosis) from the same local run. Check reciprocal instance IDs, plugin, 60 ordered checks each, tick offsets, traffic counts and two matching transmission digests. |

For a pair, assign both peers **one shared fresh run token** in separate private launch directories. The five-field schema has no other trial key. Supply the driver with `-Path` and the guest with `-PeerPath`. Logs must differ, carry the expected token throughout and report matching plugin versions. Each peer must earn its own checks. Clocks are process-local. Use a new token for a second trial with roles reversed.

## Separate engine trial

```powershell
pwsh -NoProfile -File ./live/Evidence/Read.ps1 -Path ./engine/events.jsonl -Run $trial -Suite Engine -Json
```

Engine uses the same five fields in its own file. Require `engine-loaded` then `engine-ready`, all 31 checks below in any order, then `engine-complete`. That makes **34 milestones in each player**. The Duo route's 60 checkpoints per player and the three Boot checks belong to their own streams.

- `engine-key-press`, `engine-key-release`, `engine-key-cleanup`
- `engine-winch-struct`, `engine-winch-axes`, `engine-winch-reel`, `engine-winch-pay`, `engine-winch-stop`, `engine-winch-release`, `engine-winch-timeout`, `engine-winch-loss`
- `engine-people-ground`, `engine-people-avatar`, `engine-people-walk`, `engine-people-wall`, `engine-people-sprint`, `engine-people-jump`, `engine-people-eye`, `engine-people-seat`, `engine-people-cleanup`
- `engine-view-eye`, `engine-view-wall`, `engine-view-recovery`, `engine-view-hood`, `engine-view-cleanup`
- `engine-rig-pickup`, `engine-rig-carry`, `engine-rig-retarget`, `engine-rig-blocked`, `engine-rig-hide`, `engine-rig-cleanup`

The [camera rehearsal](../Duo/README.md#camera-rehearsal) checks independent sightlines with private cameras, a synthetic truck and real Unity collision queries. The flat and moving passes both contribute to `engine-view-hood`. A current log missing any required observation is UNRUN unless it contains an error. Fixed details may contain punctuation and must fit 160 characters. Both `engine-error` and `probe-error` are fatal. Each family rejects the other's milestones.

The signed-in [Controls exercise](../Local/Proof/README.md#controls-on-emerald-lake) has separate run files and a cleanup verdict. Keep the PNG captures, motion samples, traces, logs and private verdicts on the test machine. The export commands below accept Engine and Solo probe streams only. Neither a headless run nor a one-PC loopback run establishes a two-PC Paired result.

## Reading results

`-Json` emits one summary containing `Status`, a fixed problem code when applicable and a `Trials` array. Each entry lists role, counts, check outcomes and elapsed milliseconds per observed ID in `AtMs`. A downgrade records the final time. For a bad row, `Events` counts through the offending line. Details, filenames, tokens and parser exception text are omitted. Use the overall verdict even if a failed file has a valid prefix.

The reader cannot authenticate a machine, detect reuse of the same expected token, or detect omitted whole lines after a complete milestone. Keep launch records and inspect the isolated session separately. Replay alone cannot establish that an actual game session occurred.

## Shareable recorded anchors

Only export a completed private trial after the strict reader returns PASS for that specific suite. Keep the full logs and launch record private. Use the expected run token and the SHA-256 of the exact production `HillCrew.dll` deployed for **that** trial. The two trials are independent. From the repository root, use the corresponding command with values from its private record.

```powershell
pwsh -NoProfile -File ./live/Evidence/Export.ps1 -Path $engineEvents -Run $engineRun -Suite Engine -PluginSha256 $engineHash -OutFile ./live/Evidence/recorded/Engine.json
pwsh -NoProfile -File ./live/Evidence/Export.ps1 -Path $soloEvents -Run $soloRun -Suite Solo -PluginSha256 $soloHash -OutFile ./live/Evidence/recorded/Solo.json
```

Each input path points to the raw `events.jsonl` for one trial. The exporter creates the destination directory and refuses to overwrite an existing file. For updates, export to a fresh staging filename, review it and replace the corresponding tracked anchor deliberately. Commit only the reviewed JSON files. Either suite can be recorded independently.

New Engine exports require the exact 34 IDs. Solo requires the five Observe IDs followed by four walking and return IDs. An additional matching pickup and cancellation pair is allowed. Missing checks, mixed scenarios, partial pickup coverage, malformed data, downgrades, unexpected IDs and invalid hashes fail export. All failures produce a fixed message and exit 1.

The canonical single-line UTF-8 file stores the RECORDED label, schema, suite, target build, plugin version and its source, uppercase plugin SHA-256, check count, elapsed milliseconds, a fixed set of ID-to-time offsets from the first event and an integrity checksum. There is no run token, path, raw detail, wall time or private log digest. Solo takes the numeric version from the validated plugin milestone. Engine has no version milestone, so export it from the project revision used for the trial. Its version is labelled `project`. The target build is the lab's pinned 27598189. The supplied DLL hash and project target are metadata from the operator and build, independent of the observations.

```powershell
pwsh -NoProfile -File ./live/Evidence/Replay.ps1 -Path ./live/Evidence/recorded/Engine.json -Suite Engine
pwsh -NoProfile -File ./live/Evidence/Replay.ps1 -Path ./live/Evidence/recorded/Solo.json -Suite Solo
pwsh -NoProfile -File ./live/Evidence/Test.ps1
```

Successful replay reports **RECORDED**. It checks canonical encoding and integrity, reconstructs temporary synthetic rows with fresh local placeholders, runs the same strict reader and compares every ID and relative time. Recorded JSON is rejected as a raw trial by `Read.ps1`. Replay provides regression coverage only. It cannot establish a fresh live PASS, authenticate an original capture, prove manual versus scripted input, or verify the behavior of a changed binary. Identify scripted solo trials as such in release notes.

## Repository recording requirements

`Test.ps1` requires both `recorded/Engine.json` and `recorded/Solo.json`. Each file must pass canonical replay. Current coverage requires 34 Engine milestones and 11 Solo milestones, including `rig-pickup` and `rig-cancel`. The plugin version and production DLL SHA-256 must match across both files. Update the pair together when changing the recorded binary.

The preserved **0.2.2** pair has 26 Engine and 11 Solo milestones. [Anchor.ps1](Anchor.ps1) recognizes that exact historical version and DLL hash during replay. The live reader must report UNRUN with exactly the three new people checks (sprint, jump and eye) and all five view checks missing. Only then can the archived Engine record replay as RECORDED. This exception never applies to fresh trials or exports.

Standalone export and replay still accept independent nine- or eleven-event Solo recordings. The repository gate rejects a downgrade to nine, a missing recording, a different plugin version or hash, corrupted contents and unexpected filenames. Synthetic tests exercise these cases before the tracked pair is replayed. The results describe offline regression checks only.
