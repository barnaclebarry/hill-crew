# Hill Crew 0.5.0 proposal • On-foot recovery

**Original scope for 0.5.0.** For results and outstanding coverage see [verification](VERIFICATION.md). For current commands see the [live guide](../live/Local/Proof/README.md#recovery-routes). This plan was based on [0.4.0](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/v0.4.0-build.40.1), revision `c256abe31b`, Steam build `27598189`. Keep the one-click update, co-op without permission prompts, first-person exit, B camera toggle, shared rides and native winch physics.

## The trip that has to work

1. Walk up to either truck. All usable winch sockets come into view as circles like the car's winch mode. Aim between a door and a hook. Only the highlighted action takes E. Seeing the sockets costs no button press.
2. Pick up a front hook with E. The glove grips the actual hook. The cable follows the hand from its original socket, hangs under its own weight and settles when you stop. Your friend sees the same action.
3. Walk uphill past the truck's limit. The same circles mark eligible points on another truck, a winchable tree, stump, portable anchor or other stock target. An out-of-hand-reach target can guide you closer. Only a reachable one offers **E clip**. Q can still choose the same points at the game's winch range.
4. Clip the intended point with E. Once the game confirms the connection, the cable leaves your hand and the remote comes up. Step clear. Press R and see the thumb push **IN**. Release and see the button spring back. T presses **OUT**. X detaches. Both ends stay on their real mounts as either vehicle moves or turns.
5. Repeat with the other player operating the winch. Cancel a carry, walk away without a cable, let your friend drive away and come back. You stay on foot. Ctrl+Home remains a deliberate recovery action.

## Why start with these proofs

| 0.4.0 or installed-game observation | Decision for 0.5.0 |
|---|---|
| [Socket and anchor queries](../src/Hooks/NativeHookPort.cs) already use the game's points, range and winchable terrain. [The carried line](../src/Hooks/HookPoints.cs) samples a simple sag curve. [The overlay](../src/Host/UnityOverlay.cs) uses text symbols and [the renderer](../src/Hooks/HookRenderer.cs) draws a single pickup ring. | Keep the native queries. Share a set of candidates between proximity, carry and Q. Replace the marker and carried-line presentation. |
| The installed bindings expose `CarWinchPoint.OwningPlayerId`, `WinchedCarPlayerRef` and `AttachedToOtherPlayer`. [The adapter](../src/Winch/NativeWinchPort.cs) confirms fixed and registered portable endpoints. [Protocol 6](../src/Shared/CrewV1.cs) cannot identify a second truck socket independently. | First record an unmodified seated Q connection between the two real trucks with Hill Crew actions disabled. Compare it to a carried clip. Trace the actual selection, local coordinates, owning player, attachment state, load and release. Method names alone cannot establish success. |
| The game exposes separate `Stump` and `Winchable` flags, a tracked winch button and an attach indicator. | Observe the stock circles, a valid stump and a rejected lookalike. Use the game's eligibility for every class. Never infer a valid anchor from a name, arbitrary collider or silhouette. |
| [Walking](../src/Net/Walking.cs) checks distance for hook and motor use. The 60 m operator check is separate from walking. [The motor](../src/Foot/FootMotor.cs) can report a lost surface after 0.5 s of failed support, and [the walker](../src/Foot/WalkerModule.cs) can then return home. Seat and camera failures also have recovery paths. | Record the actual reason before changing recovery. Track floor, collision, water, streaming, pose acceptance, vehicle presence, camera, connection and every return request. Preserve cable limits independently. |
| [The current figure](../src/Foot/HumanRig.cs) assembles rigid primitive pieces. In the Emerald Lake captures, tall amber grass hides most of the lower body and the saturated jacket dominates the figure. | Replace the visible figure and animation from scratch. Keep the proven control, camera and networking behavior independently testable. |

## Four active slots

The coordinator works on the mod alongside three workers. The [assignment file](recovery05-wave.json) has four independent worker assignments. Start **winch**, **character** and **terrain** first. At the first verified terrain checkpoint, rotate that slot to **hands** while the coordinator runs the distance route. Keep that checkpoint small enough to start hands during the first working session. Resume terrain fixes as evidence arrives. If another worker frees up earlier, start hands then. With a fifth slot, start all four assignments immediately. A prepared worktree does not count as an active worker.

| Owner | First independently testable delivery | Next delivery while other work continues |
|---|---|---|
| Coordinator | Trace stock circles and towing. Own shared types, E targeting, UI and the signed-in PC. Build the circle display against deterministic camera and target samples. | Connect branches incrementally. Add compact trial reports, release packaging, protected PR and installer verification. |
| Winch | Classify a stock candidate and distinguish the far truck's mount from the source hook. Prove a moving endpoint with a replay before the asset work lands. | Integrate native attachment, wire identity, two-way load, invalidation, late join, release and regression cases. |
| Character | Compare three styles against the same truck. Load an original skinned test mesh, bend one elbow and show a planted stride with the correct grip and scale in Unity. | Finish original character, clothing, materials, expressive animation, first-person glove geometry and seated poses. Review side-by-side motion. |
| Terrain | Reproduce a false return, prove last-safe-ground recovery and demonstrate one accepted and one rejected climb with the old visual rig. | Check real traversal at distance, deal with streaming, supply foot contact and scramble samples. Review failures while hands proceeds. |
| Hands | Work against a temporary wrist, socket and timed button events. Show pickup, moving slack, cancel, handoff and remote presses without needing the final mesh. | Align to the new glove, add first-person finger motion and third-person arm poses, handle interrupted actions and collect rendered comparisons. |

### Three-day target

| When | Coordinator | Winch | Character | Rotating slot |
|---|---|---|---|---|
| Day 1, first checkpoint | Capture stock Q and prototype circles | Resolve two real truck endpoints | Compare three silhouettes and deliver wrist and foot references | Terrain records the recovery reason and replays lost footing |
| Day 1, next checkpoint | Combine proximity, E and a first pull | Validate native towing and failure cases | Show one skinned stride and a grip | Hands demonstrates a loose cable and button motion using stand-ins |
| Day 2 | Run short, targeted field routes as each part lands | Swap roles and check moving endpoints, release and rejoin | Finish clips, materials and hand and boot contact | Rotate between traversal fixes and final equipment animation |
| Day 3 | Freeze the build, run the full matrix and own the PR | Review paired cable traces | Review rendered motion and fix visible defects | Review distance results, contact and install behavior |

The first playable milestone is a short continuous shot from approach to highlighted socket, pickup, clip, pull and release. Temporary wrist geometry is fine for this integration only. If the desktop is occupied, run marker, movement, contact and endpoint replays immediately and reserve the stock observations for the next available field session. Treat the schedule as a target. Art quality, native towing and real terrain coverage decide readiness.

## Shared decisions before work starts

- **One target list.** Publish timestamped source truck and generation, source socket, destination identity, live world position, stock eligibility, hand reach, visibility and rejection reason. Reproject every frame. Refresh native eligibility on movement or state change and revalidate on E or Q confirmation. Aim picks one stable target. A changed target requires a new press. A hook in hand takes priority over boarding.
- **One moving endpoint.** Identify the destination truck by network ID, generation and mount, with a body-local offset where the stock trace requires it. A world position is for display. The source owner resolves both live bodies and confirms the stock attachment. Preserve exact identity for static, registered portable and other verified stock targets. Plan for protocol 7 and reject incompatible peers clearly. Keep existing controls and saved settings.
- **Hand contact.** Keep interaction reach tied to the world grip. Supply named wrist, hook grip, finger pads, feet and seated pelvis transforms. First-person arms follow the world contact, with a separate camera presentation for readability. Third person and the other client use the full body. Animation never changes reach, authors truck movement or delays a motor stop.
- **Independent builds.** Freeze field meanings, units, coordinate spaces, sample events and invalidation rules at kickoff. Use existing public events or narrow adapters in each worker's own files. Build against recorded examples while another branch is unfinished. The coordinator binds new shared data and assembles cross-branch tests in a detached checkout. Keep shared edits out of worker commits. The coordinator owns `src/Shared`, `src/Host`, project files, test entry points and installer rules. Winch owns the wire format. Terrain supplies ground and phase samples. Character owns the skeleton and skin. Hands owns equipment and action overlays.

## Character and animation trade

Use the same lighting, camera, truck and action for every comparison. The game's broad shapes, warm grass, cooler shadows and straightforward vehicle details are the reference. The character has to read above the waist in grass and look like a person at arm's length.

| Direction | Advantage | Cost or concern |
|---|---|---|
| Faceted miniature | Readable at a distance, economical to render | A rigid face, mitten-like grip and broad joints risk repeating the current problems. |
| **Stylized outdoor worker** | Human proportions with a slightly stronger silhouette, sculpted fabric, expressive brow and hands. Fits the truck while supporting close-ups. | Needs careful skin weights, authored timing and a real grip. Recommended starting direction. |
| Realistic expedition gear | Rich glove and material detail at close range | Fine texture can compete with the simple truck shapes. Higher production cost and weaker readability at distance. |

Build one original character with a weathered canvas chore coat, soft collar, rolled cuffs, worn leather gloves, sturdy boots and a personal detail such as a repaired elbow or an enamel trail pin. Try clay red versus muted petrol blue for player recognition. Give the face a readable profile, eyes that follow the task, small blinks and a shift of weight before lifting a hook. Keep the head looking toward the work without driving the player's camera.

**Art review before full production.** Compare three silhouette and material studies beside the same cabin truck. Score world fit, personality, movement, grip clarity and visibility in the cab. Test the best two in a short loop with a stop, turn, step up, hook pickup and remote press. Review first person, the follow camera, a seat and another player's view in sun and rain. Record the choice with reasons and show the best motion comparison. A still image or green unit tests cannot pass the motion review.

**Production.** Author a new deforming mesh, skeleton and clips. Prove the skinning, shader, shadows and animation path in the installed Unity player before detailing it. Use authored in-place motion matched to actual velocity, plus contact correction for ground, grip, steering and seat. Cover idle, start, stop, turn, strafe, backpedal, walk, sprint, jump, land, uphill scramble, reach, carry, clip, drop, remote use, entry, riding, driving and exit. Check planted boots, finger contact, elbow clearance, body weight, believable transitions and head visibility when B changes view. Keep gameplay movement independent from animation timing.

**Installation.** Keep editable original assets and a reproducible export. Prefer compact versioned resources embedded in HillCrew.dll if the runtime test and current package limits permit. Otherwise extend the package manifest, checksum verification, installer, repeat-update and rollback tests together. Never distribute game assets. Confirm the one-click install works on a clean machine without any authoring tools.

## Player-facing acceptance

### Approaching, carrying and clipping

Use the game's tracked winch circles if they work without taking the driver's menu or camera. Otherwise use original, screen-facing rings matched to the measured size, outline, contrast and focus behavior. Fade in with proximity and fade out farther away to prevent popping. Show all valid visible sockets, give the aimed one a distinct inner mark and show only its E prompt. Suppress points behind solid obstacles, the camera and menus. Keep the ordinary driver's Q wheel untouched.

While carrying, switch the same display to the destination list. Distinguish a point that needs a few more steps from one that can be clipped now. Check real cable length, the native line of sight and hand reach separately. Preserve Q's ranged choice. Record accepted and refused pairs for a tree, stump, placed anchor, other valid stock scenery and the far truck. A source socket and a destination mount have different roles. Do not reject a target merely because its own outgoing winch is busy if the stock game accepts an incoming line.

### Visible cable and remote

During pickup and carry, show the hook and continuous cable in first person, follow view and the other player's view. Test the stock visual for a loose end first. If it requires a loaded connection, use a visual-only loose line with gravity, slack, swing, ground clearance and damping. Keep it pinned to the original socket and closed glove. At maximum reach give a clear limit cue and keep the line within the native cable length. There is no pulling force before attachment. On confirmation, hand over to exactly one native cable without a gap or duplicate. Cancel, rejection, blur and lost attachments must leave a consistent grip and motor state.

After an on-foot attachment, lift a compact weathered remote low in the frame. Put distinctive raised IN and OUT buttons under a gloved thumb and a guarded release under a separate finger. The pressed control moves down, stays depressed while held and springs up on release. Follow the bound actions after remapping. Distinguish a local press from confirmed motor activity and stalled or rejected input. Stop immediately on release, focus loss, a menu or a broken connection. Releasing R or T holds the cable. Detaching or leaving the task stows the remote. Preserve sight of the target and avoid forced camera motion.

### Walking, climbing and recovery

The current 42° walk limit and 0.32 m step are baselines. Keep easy walking and safe vehicle exits separate from climbing. Try slower uphill scrambling on supported slopes with a foothold, a finite rise, a clear capsule and room to stand at the top. Forward movement handles steep walking. Forward plus Space can mantle a qualifying low ledge. A free hand can brace while carrying. Reject climbs requiring both hands while holding a hook. Ordinary jumping remains available. Probe 35°, 42°, 45°, 50°, 55°, 65° and vertical surfaces with low and high steps. These are test samples. Tune the limits on actual rock, grass and banks. Reject smooth walls, overhangs, excessive rises, air climbing, deep water and repeated jumps up a cliff.

Distance from any truck must never by itself return a walker to a seat. Probe ahead for terrain and collision availability, use a supported game streaming mechanism if needed, and hold or step back to the last verified footing while ground is missing. Retry and allow a retreat. Keep Ctrl+Home, disconnect cleanup and irrecoverable-state recovery. Record the reason for every return. Test a player walking away and a friend driving away while the player stands still. A blocked streaming boundary is a recorded failure of the distance goal even if the character stays on foot.

## Live evidence and fast repeats

| Real-game observation | Small reusable regression | Release proof |
|---|---|---|
| Stock Q circles and available points on one truck, two trucks, a tree, stump and portable | Replay visible points, camera, occluders, door overlap and a disappearing target. Check identical E and Q identities where both apply. | Both players can approach, take, carry and clip with E, then use Q at range. Verify a refused example and no accidental boarding. |
| Seated truck-to-truck attachment, target turns, cable pays out, reels, stops and detaches | Replay local endpoint transformations, generation reuse, target loss, stale inputs, direction change, duplicate stop, focus loss and late join. | Repeat in both directions with the other player operating. Both peers identify the same mounts. Measure real cable length, tension, truck movement versus an idle comparison, neutral and persistent release. |
| Glove, hook, remote and boot positions in rendered motion | Replay contact, animation phase, remote buttons and carry handoff at 30, 60 and 120 fps. Detect missing or duplicate lines, sliding feet and residual input. | Save short private clips of the same actions from each perspective. Compare to 0.4.0 for readability, weight, clipping, animation and frame cost. Inspect the motion itself. |
| A bank the starter truck cannot crest, a cliff, an overhang and terrain near streaming transitions | Reuse sanitized normal, height, ground-loss and pose traces. Change one factor across each acceptance boundary. | Prove a successful climb with a hook, a blocked wall, a safe descent and a walk back. At 50 m, 250 m and 1 km verify terrain, collisions, visible peer, input, camera and correct return reason. Check both sides of the 60 m motor boundary separately. |

Start with the stock observations before new behavior is wired in. For each surprise, save the smallest sanitized trace, its contrary case and a focused command in the owning suite, then repeat the live case. Pool related checks in one map load where state can be restored. Use fresh sessions for spent inventory, destructive scene changes and role resets. Return a compact record with commit, plugin and asset hashes, role, elapsed time, verdict, measured values and the first divergence. Keep raw captures, player data and game assemblies private.

For targeting, verify that the active ring, E prompt and submitted identity agree on every recorded press. For the cable, require one visible line throughout a successful handoff and zero remaining loose lines after cancel. For the remote, compare input, thumb contact, button travel and the actual motor trace on a common clock. Holding a button must never postpone neutral. Compare update cost and allocations against the same route with 0.4.0, including crowded forests and two moving trucks.

## Execution and release

Follow [the team procedure](../docs/TEAM.md). The coordinator launches the assignments on approval, reports active owners, checks each pinned handoff with `Verify -Lane`, and consumes the reviewed increment once. Do not wait for every branch to finish. From the clean main checkout on refreshed `origin/master`, supply the reviewed plan file by path. The planning worktree can provide it before the plan is merged.

```powershell
$base = git rev-parse refs/remotes/origin/master
$plan = './sprint/recovery05-wave.json'
if (!(Test-Path $plan)) { $plan = '../hc-plan05/sprint/recovery05-wave.json' }
$assignments = ./tools/Team/Wave.ps1 Start -Wave recovery05 -Base $base -Plan $plan
```

Use a fresh wave name if the reviewed plan or base changes. The command prepares prompts and worktrees. The coordinator starts the chats. Each worker owns its tests. Only the coordinator runs a signed-in session or publishes. Validate on the prepared private copies with slot 5 backed up. Keep the normal Steam installation and other mods intact. One signed-in pair runs at a time while offline CI, isolated Unity, clip review and regression reduction proceed concurrently.

Use `./tools/Test-Candidate.ps1 -RunLab -RunRescue -RunControls -RunRecovery -Json` for all 16 release sessions. Run focused window checks, length variants and stock observations separately. Freeze the release binary and assets before the full pass. Compare to the [0.4.0 measurements](https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/v0.4.0-build.40.1/sprint/VERIFICATION.md), including the 400 ms motor timeout, and record every remaining gap. A single-PC pass cannot establish internet play.

Require a demonstrated native vehicle-to-vehicle pull, usable traversal, reviewed character motion and first-person button contact. If a required path fails, report the specific blocked case and continue independent work. Keep 0.4.0 as Latest until the new candidate passes. Then follow the protected PR flow, compare all published hashes, verify anonymous first and repeat installs and retest the pinned two-window launcher. Keep the friend download URL stable.
