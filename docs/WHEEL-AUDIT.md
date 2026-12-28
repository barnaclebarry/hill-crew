# Q wheel and portable tools

This audit covers the 0.6 paths on Steam build `27598189`, game `26.12.22_4754739`.
It separates an icon the player can select, an action the game accepted and an
effect both players could observe. Each live row refers to a specific earlier
test revision. The table does not certify a later package or a two-PC session.

## Q visibility in 0.7

In 0.6 the icons could be selectable inside an empty ring. The stock car
has two separate panels. One paints the backdrop. The other contains all
eight icons. On the affected build the individual images were active at
full opacity, but every icon inherited zero opacity from its parent.

On foot and in a passenger seat, Hill Crew now shows both idle panels
together. It leaves the car controller closed and turns off pointer input on
both panels until release. If either is missing, inactive or mid-fade, the
wheel uses text labels. The game still controls the driver’s entire menu.

A private stock capture on the same game build establishes the icon layout
and opacity. Check the settled frame and Camera selection against that layout
as well as confirming the actions. Neither a control callback nor an opaque
image tint proves a player can see the icon.

## What the driver and walker see

The stock seat checks (`18f833b`, regular and tools routes) each recorded four
opens, eight selection observations, four closes with `performSelectedAction=false`
and four closed states. The clockwise order from the top was **Photo, Compendium,
Map, Music, Camera, Ignition, Tools, Winch**. A driver's Q and vehicle inputs stay
with the game. The test used the game's own Winch and Tools actions. The other
six entries were present in the stock list.

The registered items were visible with individual interaction enabled. Their
parent disabled pointer interaction, so `IsInteractable()` was false even on
working items. No nonempty scrolling prompt was captured. The toggle emitter
reported playing at 16 of 20 observations in each route. Select and confirm
reported none. These samples cannot establish audible feedback or its absence.

On foot and in a passenger seat, hold **Q**, point at the **named** icon and
release. Center cancels. **X** cancels an active choice. **E** or a fresh left
click can confirm early. The mod reads the current layout from the local
vehicle's registered radial and borrows its idle canvas. It restores the
canvas before dispatch and leaves the parked car's selector and emitters alone.
If the canvas is busy it can draw labels instead. Without an unambiguous
registered wheel, Photo, Compendium and Music stay unavailable. The label layout
can differ from the installed wheel. A tutorial restriction or a missing,
hidden or individually disabled native item blocks that sector. A change of
actor, seat, binding or game state invalidates the pending handoff.

| Stock sector | On foot and as a passenger | What has been verified |
|---|---|---|
| Photo | Open the game's own photo menu when available. Hill Crew gives it the player's viewpoint once and leaves aiming and zoom to the game. | The earlier first-frame check missed a switch to the truck roof. In the 0.7.0 guest walker's Polaroid test, the corrected lens stayed at the requested origin across 23 renders and 23 completed frames. Escape restored the walking view. No shutter or photo save was tested. |
| Compendium | Open the local journal through the registered menu. | `5d22a44` opened the native journal on foot and returned to walking using one Escape. The matched driver stayed in control. |
| Map | Open a read-only inset centered on the walker or occupied truck. **M** toggles it. Scroll changes scale. The driver keeps the stock map. | `91fb4d0` used **M** as a passenger. Fog and terrain tracked 5.57 m of travel across 33 moving repaints, with maximum inverse error below 1 mm. That pilot ended with a game analytics error at shutdown, so it was diagnostic only. `5d22a44` also opened and closed the inset with two walking Q releases. Map edges, bends and custom waypoints remain open. |
| Music | Use the native selector. A passenger can change the cabin selection. | `73cd18d` showed Music in 7 of 7 borrowed-canvas frames, one stock song selection, both native decks agreeing and no extra edits. Solo selection on foot remains open. |
| Camera | Toggle the local view, like **B**. On foot this is first person or follow. A passenger has hood and exterior views. | `5d22a44` switched the walking guest from first person to follow and back via Q. Both transitions restored walking input. The normal B path was exercised in `c45ef76`. |
| Ignition | Face a nearby panel on foot. The label must identify a current, stable engine state. The controlling client sends the game's own toggle. | `73cd18d` exercised both directions from the walking host on the guest's truck. Server RPM went to 0 then 750. Both labels agreed. The guest's local engine sample still read 0 on restart. Do not infer agreement of both native simulations. |
| Tools | Open the local inventory on foot. See below. | `79a4341` recorded Tools on the borrowed canvas in 18 of 18 frames and a repair of the other truck. |
| Winch | Select a truck socket, then a legal stock point. **E** by hand still needs reach. | `c45ef76` recorded a tree 6.17 m from the socket and 5.55 m from the hand, cancel, Q attachment, loaded pull, payout and release. |

Passengers saw Photo, Compendium, Map, Music and Camera enabled in both tested
roles (`91fb4d0`, `73cd18d`). An enabled icon alone does not prove that its
native screen can open. Winch, Tools, Ignition and cable release require
leaving the passenger seat. **W** and **D** after Q always address Winch and
Tools. **S** selects release and **A** backs out. Movement held before Q
does not select an item. These shortcuts are independent of arrow direction.

## Tool identity and cost

**Q → Tools** or the legacy **Ctrl+P** asks the registered local radial to
open the game's tool selector. Items come from the operator's equipped and
available lists. A live observed panel or an entry in the code is not evidence
that a particular item is equipped. The parked truck stays bound to the stock
placement state. The mod supplies a fresh E confirmation only for a matching
live placement, cursor hit and unchanged stock. It does not move the vehicle
transform to bypass placement range or terrain checks. Use the game's cancel
control to leave a native preview.

| Item | Native gate or operation | Evidence and limits |
|---|---|---|
| Portable anchor | Stock positioning state, local winch identity, valid placement and available charge. Pay at placement. | The seat checks observed one placement and one consumption request each. `1b445b0` is a **0.5.1** paired Q cancel and placement check. It is not a new 0.6 placement result. |
| Repair kit | Select the local kit, aim at the damaged truck, confirm with E or cancel with X. | `79a4341` used a disposable kit. Guest stock changed from 1 to 0. Host damage changed from 20 to 0. This direction does not prove the reverse. |
| Jack | Native Jack preview, with the local car transform and the game's own placement rules. | Offline single-submit and wrong-vehicle rejection. No live relocation, charge or cancellation claim. |
| Plank | Native Plank preview with the same identity checks. | Offline single-submit and wrong-vehicle rejection. Real placement and stock change remain open. |
| Camp | Native Camp placement with stock limits. | Offline single-submit and wrong-vehicle rejection. Tent and camp behavior remain open. |
| Cloud-clearing bell | Observe local tool identity and quantity. Use native controls. | Offline recognition. No generic E placement or live weather claim. |
| Meteorite compass | Observe local tool identity and quantity. Use native controls. | Offline recognition. No generic E placement or live guidance claim. |

## Other controls and limits

The installed tool panel exposes seven operations, including
`OpenCampUI`, `CloudClearingBell` and `MeteoriteRadar`. The input asset also
names `CampingAction`, but the recorded wheel contains eight sectors and no
separate camping icon. The radial exposes no matching direct camping method.
Use Tools for camp. Object rotation, camp cancellation and effect-specific
input stay with the game. Their presence in the binding list does not confirm
a particular key or that the current loadout can use them.

**H** asks to push a nearby solid panel on foot. It requires a fresh hold with
free hands and a valid contact. **L** toggles the player's light on foot or as
a passenger. These are separate from the game's vehicle push and headlight
actions. In `c45ef76` the passenger toggled twice with a local hand light
and an observed peer mount. That test did not score illumination at a target.

## Recheck on a new build

1. Run the focused Runtime and Hooks suites. `RadialTests` covers the installed
   order, focus loss, menu replacement, tutorial restrictions and repeated
   input. `NativePortableTests` and `PlacementKeyTests` cover item identity,
   fresh confirmation, cancellation and non-placement screens.
2. Record the stock wheel again with a disposable player before comparing the
   paired walker and passenger. Check the order, enabled items, selected icon,
   restored controls and both players' camera and movement.
3. In the local supervised lab, `-Controls -Trial Cabin -Driver Host -WheelScreens`
   runs six Q selections after the first exit. The walker switches to follow
   and back, opens and closes the map, then opens the journal and Photo in
   order. A screen needs two independent observations and a safe Escape
   binding. Any absence, conflict, unexpected dialog, shutter signal or
   unverified return stops the proof. Repeat with `-Driver Guest`.
4. Repeat each missing action next to a friend's truck and away from home.
   For consumables, record both inventories and targets before cancellation
   and after one accepted use. For Photo, check entry and safe return only.
   Do not take a picture or override a native restriction. A distant-home
   sweep, every tool in both roles, audio parity and all eight screen outcomes
   remain unverified as a set.
