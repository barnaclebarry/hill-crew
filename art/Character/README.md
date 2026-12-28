# Field character

The source in [src/Foot/Character](../../src/Foot/Character) describes an original operator, clothing, skeleton, animation curves and skin weights in metres. It uses the normal game camera and world lighting. The release carries the source-built model in Hill Crew. No game mesh, texture, screenshot, motion clip, editor installation or external asset bundle is required.

## Visual direction

The art review used a common camera, sunlight direction and warm grass and blue hill colors informed by the private Emerald Lake field view. The offline backgrounds are deliberately simple original scenery. Only a field screenshot can establish actual game exposure, occlusion, scale against a vehicle and UI overlap.

| Study in the contact sheet | Readability comparison |
| --- | --- |
| Left, Miniature | Flat shading and a larger head make the face easy to find at distance. The small planes break up the hand and the nose in close views. |
| Center, Trail | Smooth fabric, compact forms and deliberate silhouettes keep the boots, eyes and opposing thumb distinct. The matching stitched sunrise, cap and field equipment use the same warm and cool color families. This is the shipped direction. |
| Right, Natural | A smaller head, more subdued palette and finer shapes reward close portraits. Eyes and gestures lose contrast across a truck. |

The jacket color changes by player. A bright fleece collar, rust and petrol fabrics, work gloves and a recognizable back patch keep the crew readable against warm terrain, dark mud and muted blue vehicles. The eyes move and blink, the brows lift on a reach and the jaw and shoulders carry a little breathing motion.

## Asset and pose budgets

* Four skinned sections share one authored geometry set across all actors. Each player has a point-filtered 16 by 16 RGBA palette, one material and 55 transforms. Body, trousers, sleeves and gloves have no decorative colliders. First person hides only the upper section.
* Trail uses 18,558 vertices, 26,248 triangles and 32 colors. The offline checks enforce fewer than 22,000 vertices and 30,000 triangles, one or two normalized bone weights per vertex, consistent UVs, nonzero face area and identical topology across the six jacket palettes.
* The pose solver and the managed mock of the projected transform loop run without managed heap allocation after warmup. Actual Unity rendering, native calls, control input and the optional observer have independent costs.
* Each participant owns its root, skeleton, material and palette. Removal destroys them. The immutable meshes are released with the view. Regression cases exercise failed appearance setup, boarding, external scene destruction, rejoin and final disposal.

### Stable contacts

| Index | Joint or range | Use |
| --- | --- | --- |
| 0 | Pelvis | World seat frame or walking hip |
| 1–4 | Spine, chest, neck and head | Lean, twisting and gaze |
| 5–11 | Brows, eyes, lids and jaw | Facial animation |
| 12–17 | Left and right thighs, knees and ankles | Actual boot roots at 14 and 17 |
| 18–23 | Left and right shoulders, elbows and wrists | Wrist roots at 20 and 23 |
| 24–38 | Left digits | Three joints each in thumb to little finger order |
| 39–53 | Right digits | Identical order, with independent thumb and index pad targets |
| 54 | Displayed grip | Hook socket or controller grip including first-person orientation |

`HumanRig.Grip` is the authoritative interaction contact. Only `CarryDisplay` takes the camera correction. The device follows that solved socket throughout draw and stow. The thumb and index finger follow the moving button surfaces. The folded strap runs through the palm along local +Z. It loops around the forged shank below the pivot. The line ends in the swage beside the pinned thimble. During a steady stride the support foot moves back relative to the body at the measured movement speed. A boot can slide briefly when the player starts or stops. The [boot contact report](../../tests/Foot/README.md#optional-boot-measurements) measures this on a level floor. The short sprint flight belongs to the animation. The terrain motor alone decides whether a player is airborne. A ledge uses its probed lip and actual traversal progress for the leading boot and bracing palm, including a retreat and a one-handed lift.

## Repeat the checks

Use PowerShell 7.2 or newer at the repository root. On a fresh machine, run `./tools/Prepare-Build.ps1 -Sdk` once to prepare the .NET 6 SDK.

```powershell
./Build.ps1 -Suite Foot
./tests/Foot/CharacterChecks.ps1
./tests/Foot/CharacterChecks.ps1 -Render
```

The fast checks vary movement direction, rate and step speed. They reject stale samples, invisible sleeves, broken contacts, changing topology, missing motion and unexpected material or shader state. With the gear sources available the standalone check exercises steady grip and button samples at 30, 60 and 120 Hz, five pitch positions and three yaw headings. Its leather compression test uses the folded webbing and case volumes. The small button bevels and outer hook details still need visual inspection.

The optional render writes local PNGs under `artifacts/studio`. Review `studies.png`, `angles.png`, `steps.png`, `grasp.png`, `eyes.png` and `pitch.png` together. The steps sheet runs from level walk to sprint, bank, ledge, equipment and seat poses. `-Frames` writes 120 stills each for Trail and Natural. The still comparison also includes Miniature. The software renderer uses weighted geometry from source. It does not launch Unity or provide a live pass.

The coordinator's supervised Controls route samples [CharacterTrial](../../live/Local/Proof/CharacterTrial.cs) in a running field client. It inspects the active shaders, textures, root and visible sections, compares the pelvis and grip transforms and measures Unity's baked skin against both glove pads and toe references once per observed phase. Bounded private game screenshots are optional review evidence. The [movement scorer](../../live/Local/Proof/CharacterTrial.ps1) uses the same run, player, controller frames and interval as the capsule trial. The field candidate must repeat this on each applicable role. Never publish the private captures or substitute playback of a previous run.

### Hook profile

Use the [3/8-inch off-road replacement](https://www.roadrunneroffroad.com.au/3-8-winch-recovery-clevis-hook-for-4x4-4wd-winch-g) for the 129 × 87 mm body, 29 mm opening and 11 mm pin. The [TACTIK assembly figures, page 5](https://www.quadratec.com/sites/default/files/installation_instructions/TACTIK_Winch_A4_Web.pdf#page=5) show the separate pull strap, cable eye and pin retainer. These references guide the silhouette and connections. The mesh, colours, webbing, facets and motion are original. Dimensions describe the visual prop only.

Run `./Build.ps1 -Suite Runtime` to measure the generated profile, contact and gate travel. After building the portrait tool, run `dotnet tools/Character/bin/Release/net6.0/Portrait.dll artifacts/hardware hook` to render it closed, open and in the glove. The short cable extension shows the local line exit. Actual slack, bends, direction on opposite sides of a truck and clipping at low camera angles need the field check.
