# Hill Crew live probe

This lab-only MelonLoader mod observes the production plugin on an isolated test machine. It builds into its own DLL. The production plugin, release package and installer have no dependency on it.

## Offline build and tests

Run in PowerShell 7.2 or later from the repository root with the prepared .NET 6 SDK and MelonLoader 0.7.3 cache selected by `tools/ToolPath.ps1`.

```powershell
pwsh -NoProfile -File ./Build.ps1 -Mode Plugin
pwsh -NoProfile -File ./tools/Build-LiveProbe.ps1
pwsh -NoProfile -File ./live/Probe/Test.ps1
```

The build references `tools/Plugin/bin/Release/net6.0/HillCrew.dll` and writes `artifacts/live/probe/HillCrew.LiveProbe.dll`. Use `-PluginPath` to select another production DLL and `-OutDir` for a separate staging directory. Only top-level C# sources in `live/Contract`, `live/Checks` and `live/Probe` are included. Neither referenced assembly is copied. Build once for each production version.

The independent test command builds its own production and probe binaries under `artifacts/live/probe-tests/`. It uses the shared contract when present. In a standalone development worktree without that file it generates the agreed interface there as a test fixture. It checks assembly metadata, payload isolation and unchanged plugin bytes, then runs directed tests against the compiled probe, a managed GameSession and synthetic CrewBus events. See `build.log`, `test.log` and the `cases-*` directories under that test output. Cases cover disarmed and stale runs, strict tokens, schema, deduplication, failure precedence, revocation, version mismatch, counter baselines, session replacement, reset, callback exceptions and blocked commands. The test does not run a loader or game. Its files are synthetic and must never be treated as live results.

## Arming and lifetime

For an environment launch the isolated launcher supplies all three inputs before Melon initialization.

- `HILLCREW_LAB_RUN` contains exactly 32 lowercase hexadecimal characters.
- `HILLCREW_LAB_DIR` points to an existing absolute, private local directory reserved for this run.
- `armed.txt` in that directory contains the same 32 ASCII bytes, without BOM, spaces or a newline.

Partial, empty or invalid environment settings leave the probe inert. Only when **both** variables are absent can the native fallback below activate. A pre-existing `events.jsonl` disables either mode, preventing stale evidence from being mixed into a new launch. The probe revalidates arming before each write and once per second of active updates. Removing or changing a required marker stops observation. Shutdown, unload and a write failure also close the run. Start a new process with a fresh private directory to run again.

### Supervised native fallback

For an isolated Steam launch without inherited lab variables, the supervisor must provision both files under `%LOCALAPPDATA%/HillCrew/Lab/native/` before launch.

| Relative file | Exact content |
| --- | --- |
| `active.txt` | The run ID, exactly 32 lowercase ASCII hex digits |
| `<id>/armed.txt` | The same ID, byte for byte |

No BOM, newline or spaces are accepted. All directories must already exist, with no linked components. Both markers must be regular files with no hard links and have UTC write times less than two hours old and no later than now. The earliest original marker expiry bounds the run. Refreshing either file cannot extend that deadline. The probe checks both markers throughout observation. It writes only `<id>/events.jsonl`, refuses linked output and never creates or edits either marker. The two-hour limit applies only to this fallback.

The offline suite uses synthetic directories under `artifacts/live/probe-tests/` and an injected clock. It verifies environment precedence, missing and malformed markers, exact matching, stale and future times, revocation, the original expiry deadline and refusal to append stale output. Windows cases also exercise an ancestor junction and a hard-linked marker within the fixture. The tests do not read or write the actual native lab directory.

## Evidence

The only output is compact UTF-8 JSON Lines. Each line has exactly these fields.

```json
{"run":"0123456789abcdef0123456789abcdef","ms":415,"check":"input-callback","pass":true,"detail":"new-samples=2"}
```

`ms` is monotonic elapsed time in milliseconds since probe initialization. Check IDs use lowercase ASCII kebab case up to 48 characters. Each report must use fixed, safe detail text up to 160 characters. Include small numeric evidence as needed. Never pass user identifiers, coordinates, paths, room codes, exception messages or arbitrary game text.

| Milestone | Required observation |
| --- | --- |
| `probe-loaded` | Melon initialization entered with valid arming and a new evidence file |
| `unity-frame` | First MelonLoader Unity OnUpdate callback on this registered probe instance |
| `plugin-loaded` | Registered, running CrewMod instance with both the assembly version and loader metadata matching the production reference used at build time |
| `session-ready` | Current GameSession exposes a complete CrewHost and its bus |
| `input-callback` | GameSession.Samples increased since the previous observation of this same host and MotorBound is true |
| `probe-error` | Internal fault, malformed report or exhausted milestone capacity, with a fixed failure code |

A version mismatch records a failed `plugin-loaded`. A missing observation produces no success or failure and stays **UNRUN**. A pass can be followed once by a failure for the same ID. Failure is final for the run, including after a session reset. Consumers must retain failed results. At most 128 distinct IDs can be recorded, with a slot reserved for errors. No periodic heartbeat is written.

## Checker contract

The probe finds concrete `ILiveCheck` implementations in its own assembly, constructs one of each per active session and calls Bind and Tick on the game thread. Give each check a parameterless constructor. Use `bus.On<T>` to subscribe, read existing observations and report milestones through the supplied callback. The supplied bus refuses Emit and Report. The GameSession and objects returned by FindTruck are shared references. Treat them as read-only. Review every checker for passive behavior before inclusion. The wrapper cannot sandbox arbitrary managed code.

Host loss, replacement, Reset and shutdown dispose subscriptions and checks. A throwing checker is disconnected so game dispatch can continue. Only the production CrewMod's private `running` and `session` fields are read via scoped reflection. Live verification still requires registered MelonLoader callbacks, an actual active vehicle session and fresh outgoing input on the isolated machine.
