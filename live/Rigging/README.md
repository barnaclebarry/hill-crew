# Passive rigging checks

`HillCrew.Lab.Rigging` belongs in the separate lab assembly only. Bind after the session's crew modules start, call `Tick` after session updates using the same monotonic millisecond clock, and dispose at session end. One instance observes one bus. It never sends input, requests actions, calls stock ports or touches saves.

## Offline replay

From the repository root in PowerShell 7.2 or later, with the prepared .NET 6 SDK or a local .NET 6 SDK on PATH, run

```powershell
pwsh -NoProfile -File ./live/Rigging/Test.ps1
```

The script builds HillCrew.Core separately and links the checker source into a managed test executable. It uses the shared contract when present and a test-only copy of the interface when running this branch alone. Package sources are disabled. Logs and generated files stay under `artifacts/rigging/`. No game, loader, network connection, test account or existing build is needed.

The fixture runs the real crew bus, hook and winch modules against synthetic ports. It also runs a solo network loopback. Directed cases cover accepted, rejected, cancelled and stale operations, mismatched trucks, samples, operators and cables, cable replacement, pause, slip, stall, direction changes, both consent paths, grant expiry, an intentionally overdue motor, reset and duplicate suppression. A managed pass establishes observer behavior only.

## Evidence

Reports have the shape `(id, pass, detail)`. Each label emits once per session. Missing or contradictory prerequisites normally leave the check UNRUN. The checker reads only the local hook preview, the driver's validated input sample count, session events and Hill Crew's cached driver rig. Reflection is scoped to the private rig fields on `WinchModule`. Missing rig data cannot earn driver credit. No identifiers, coordinates, request reasons or raw game strings appear in reports.

| Label | Required evidence |
| --- | --- |
| `rig-pickup` | Local accepted pickup with the same truck, socket and hand in the carried preview. |
| `rig-cancel` | Manual cancel press after that preview, matching accepted cancel and cleared preview. |
| `rig-clip-tree` | Driver observes the carrier's matching socket, approved tree clip, issued stock selection while detached and a new attached readback within 2 seconds. |
| `rig-clip-portable` | Same sequence for an already placed portable anchor with a nonzero target ID. Placement and inventory are outside this check. |
| `rig-clip-consent` | An actual remote clip prompt and the local driver's accepted approval for its pending ID precede the same confirmed clip. A former rider may be allowed to clip without a prompt. |
| `rig-driver-consent` | A remote control prompt, matching driver approval, installed grant for that operator and cable, and acceptance of the original request. Solo grants do not qualify. |
| `rig-reel-in` | Active matching motor pulse, fresh driver sample and at least 2 cm less rope on that attached cable before expiry, without a slip or stall flag. |
| `rig-pay-out` | Same evidence with at least 2 cm more rope. |
| `rig-stop` | After confirmed movement, the operator's accepted stop, neutral motor, same grant and retained cable through the hold window. |
| `rig-key-release` | The stop above follows local release of the active direction. Use a local operator to observe the key edge. Remote key edges are unavailable to the driver. |
| `rig-revoke` | During confirmed movement the driver presses revoke, the matching revoke is accepted, the grant retires and the motor holds neutral. |
| `rig-timeout` | After confirmed movement, observed neutral at or within 125 ms after the driver's local pulse deadline, retired grant and retained cable through the hold window. Explicit override and accepted stop are excluded. FAIL if the same grant still powers the motor more than 125 ms past expiry after a further sample. |
| `rig-detach` | Approved detach for the exact active cable, issued native release and detached driver readback within 2 seconds. A replacement cable cannot confirm detachment. |

A hold requires a newer input sample and at least 250 ms of neutral with the same attached cable and length stable within 2 cm, observed within 1.5 seconds. The module publishes readback changes, so steady state uses its last valid reading. The input count witnesses a fresh driver sample but does not expose individual native button bits. Clip labels correlate the selected target with attachment. They cannot independently prove the stock anchor's final physical position. The timeout label measures what happened near expiry and cannot identify why renewals stopped.

## Isolated playtest

Use the existing lab session on a development setup. On the walking peer observe pickup, cancel, then another pickup and a tree clip. Repeat with an existing portable anchor. On the driver inspect the corresponding clip results. Use a helper who has not ridden in the truck for the clip prompt. Grant remote control, observe both directions with room to change rope length, and hold each stop long enough to settle. Revoke during movement. Observe a separate lapse in renewals with the driver still sampling, then a deliberate detach. Use a local grant for the key-release check. Compare the driver's readbacks with the other peer's visible cable and stock behavior. The checker only observes these actions.
