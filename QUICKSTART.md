# Hill Crew 0.9.0 alpha

**Both PCs need the same build.** This guide covers wire protocol **12** and the default keyboard and mouse controls for *over the hill* on Windows x64. The development target is Steam build `27598189`. Use a disposable save and back up your saves. A copied game folder can still share your Steam profile and cloud saves.

**This alpha has partial live coverage.** We verified a parked hang, one standing rider on the move, and a brake-induced fall and recovery on a bank. Multiple riders hanging together, other fall types, weather, four seats in one cabin, pickup beds and passenger finishes need further live checks. See [the full test record](https://github.com/barnaclebarry/hill-crew/blob/master/sprint/VERIFICATION.md).

## Install or update on Windows x64

1. Close the game. On each PC, [download a fresh Install-HillCrew.cmd](https://github.com/barnaclebarry/hill-crew/releases/latest/download/Install-HillCrew.cmd). No GitHub login is required. Windows may ask about the unsigned file. You can [review the installer](https://github.com/barnaclebarry/hill-crew/tree/master/installer).
2. **For the usual Steam copy**, double-click the file. If asked to locate the game, select `over the hill.exe`. **For a separate test copy**, use the PowerShell commands below. Keep the same target folder on updates.
3. Compare the version, ten-character build ID and protocol printed on both PCs. Download a fresh installer if you saved a copy before 0.5.1. The installer verifies the original GitHub project ID after the move to `hill-crew`.
4. Launch the updated copy yourself, through Steam for the usual install. Allow MelonLoader to finish its first launch. Start a private session and invite your friend as usual. In each truck press **F9**. Check for **Host** on one panel, **Guest** on the other and advancing input sample counts. **Solo** is for playing alone.

To update a separate copy, open PowerShell in the installer folder. Change the example path and run both commands in the same window.

```powershell
$env:HILLCREW_GAME_DIR = 'D:\Games\over the hill test'
& .\Install-HillCrew.cmd
```

The script checks the release digest and package checksums. It adds missing [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) and [JoofOTHFramework 1.2.0, Hill Crew Windows build 2](https://github.com/barnaclebarry/hill-crew/releases/tag/joof-1.2.0-hc2). It backs up the mod and recognized build 1 framework files before replacing them. It keeps other compatible installations, settings and mods. Wheel Tuning is optional. If the script reports a partial loader or file conflict, repair that installation or use a clean test copy.

The [two-window developer setup](https://github.com/barnaclebarry/hill-crew/tree/master/live/Local) exercises real game physics on one PC. Separate-PC Steam play, controller support, distant terrain and alignment on other vehicles still need playtesting. See the [verification record](https://github.com/barnaclebarry/hill-crew/blob/master/sprint/VERIFICATION.md).

## Get out, explore and ride

| Default | Action |
|---|---|
| **E** | Stop and step out in first person. Aim at a free passenger door to ride or your own left front door to drive. Check the seat indicator. The experimental four-seat layout needs two measured rear seats. |
| **Z** | On foot, approach a grip point with free hands and hold at the prompt. Release to let go. |
| **J** | In an accessible pickup bed, sit or stand when prompted. You can also walk and crouch there. |
| **G** | As a passenger, hold to pull the handbrake. Release to let go. The driver's own inputs still apply. |
| **Hold E** | If a blocked door has a safe alternate exit, hold for one second while the preview stays in place. Releasing the key or losing the preview cancels. |
| **C** | Crouch and walk under obstacles. Press again to stand when you have room overhead. The collision capsule stays low while crouched. Stand to sprint or jump. |
| **Q** | Hold to open the wheel on foot or as a passenger. Point and release to choose. Release in the center to close it. In the driver's seat the game's own wheel stays in charge. |
| **H** | Face a truck on foot with empty hands. Hold when the push prompt appears to shove at the contact point. |
| **Q → Tools → Repair kit** | Face the damaged truck. Select your kit and check the target. **E** spends your kit on that truck. **X** cancels. |
| **L** | Toggle a shared flashlight on foot or from the passenger seat. Turn your view to aim the beam. |
| **M** | Open or close navigation. In the passenger seat the small map leaves the road visible. |
| **WASD**, **Left Shift**, **Space** | Walk with **WASD**, hold **Left Shift** to sprint or tap **Space** to jump. On a continuous steep bank, keep walking to scramble up. |
| **W + Space** | Face a low ledge, hold forward and tap jump. You need room overhead and a clear landing. Press **S** during the lift to back down. Carrying a hook reduces your reach. |
| **B** | Switch between first person and follow on foot. Left-drag to orbit, right-drag to turn and scroll to zoom in follow view. In a seat, toggle hood and exterior. In hood view, turn toward your door, then look down. Use the left side for the driver or rear left seat and the right side for the others. Tall grass can hide the ground. |
| **Ctrl+Home** | Return to your original truck. Walking away alone won't recall you. Release movement keys before driving. |
| **F9** | Toggle details, current controls, version and input count. |

### Using the wheel outside

Hold **Q** and point at the named segment. Release **Q** over it to act, or move back to the center before releasing to cancel. An unavailable action shows why it is disabled. Check the vehicle number before changing ignition. The wheel reads the engine state from the host, since the guest's stock dashboard and RPM can lag or disagree. Wait for a fresh status before trying again.

### Water and moving trucks

Walk into deeper water to swim. Aim toward a gentle bank and use **WASD** to cross. Let go to tread. Your feet take over when there is solid ground close enough below the surface.

Climb a low surface with **W + Space**, then walk or crouch on a solid roof or deck as your friend drives. The vehicle carries you along until you leave the surface. A seat inside stays available to another player.

### Riding shotgun

Use **Q** and choose music to change the selection for everyone in that vehicle. Each player hears their own installed game audio at their own volume. Press **M** for the map and scroll to zoom. You can leave the inset open while the driver steers and looks around.

Board before a challenge starts. Stay in the same passenger seat with the same driver through a checkpoint and the finish. Press **F9** between trails to see your passenger finishes for this session. You can follow the route if you join partway through. That ride won’t add a finish. The count resets with the session. Check the game’s own results for saved rewards.

### Keeping your balance

On a side slope, move uphill across the deck to shift your weight. To hang from the uphill side, ask the driver to stop. Stand still on dry ground with empty hands, face the truck and look up at the roof edge. If the prompt is missing, take a small step toward or away from the truck and stop again.

Wait for **Hold Z** and **roof edge**, then hold **Z** through the hop. The prompt changes to **Release Z** when you have a grip. Keep holding to hang. Let go to drop or to try again after a missed grab.

A sudden stop, crash or rollover can throw you from the outside of a truck. Your camera stays level while you tumble. Once you settle, you get up automatically if there’s room, or recover in a crouch under low cover. A deep-water landing can put you straight into a swim. If there’s no room to recover, **Ctrl+Home** returns you to your truck.

Weather effects are experimental. We have yet to verify visible accumulation, spray transfer, melting or washing in this build.

## Winch by hand

1. **Park both trucks.** Approach either truck with empty hands. Free hook points appear as circles. A **broken white circle** guides you closer. A **solid white circle** is within reach. The **larger gold circle with a dot** is your target. If icons can't draw, look for `o` and `[+]`.
2. **Aim and press E** at the pickup prompt. Get your hand within **1.5 m** for pickup or clipping. The loose rope follows your glove. You can walk with it, but you can't sprint. It won't pull the truck yet. The display shows how much cable is left and the circles switch to possible destinations.
3. **Walk to the other end.** Look for a circle on a winchable tree or stump, a placed ground anchor, a fixed scenery anchor or a free socket on another truck. Aim and press **E** once at the clip prompt. If the path is blocked or the target moves, reposition and aim again. Walking beyond the cable length drops the hook. Return to the truck and pick it up again.
4. **Check the connection.** The remote replaces the hook. Look for the winch truck’s **P** number, cable length and tension. A slack line can read **0%**. At another truck you may also see **E take** for that truck’s own hook. You don’t need to press E again.
5. **Step clear of the truck and line.** The remote favors your last attached truck, then the nearest truck with a cable in range. If branches hide your hand, walk out from under them before winching. Hold **R** to reel in or **T** to pay out. Watch the gloved hand press the remote and check the cable length for movement. Release both keys to stop before reversing or handing over.
6. **Press X** with the menu closed to drop a loose hook or detach the selected cable. Releasing the motor keys leaves the line attached.

**Taking turns.** Keep the cable attached and check the same driver number on both screens. Release both motor keys. The waiting player sees **P… is winching** while someone else runs the motor. When that message clears, the next player can press **R** or **T** on foot. The driver of the truck with the winch can use `[` or `]` from the seat.

The remote works within **60 m of the truck with the winch**. The truck’s cable length limits where you can attach. You can keep exploring on foot beyond remote range.

### Choose points from a distance

Hold **Q**, point at **Winch** or tap **W**, then release **Q**. A quick tap or a centered release cancels. Aim, scroll or use **A**, **D** or **Tab** to cycle. The top label names the current choice. A gold dot marks it in view. White circles show alternatives, even beyond hand reach. Press **E** or left-click to confirm the selected truck socket, then the destination. A carried hook can skip the socket step. The game checks cable range and obstructions even when a point is beyond arm's reach. **Q** or **X** closes the chooser.

### Place a portable anchor

Equip a charged anchor on **your own truck**, even when you plan to use a friend's winch. Hold **Q**, point at **Tools** or tap **D**, then release **Q**. Select the anchor in the game's menu. Aim at clear ground and tap **E** once on a valid preview or use the game's cancel control. Placement spends one charge. Connect by hand or with **Q**. Reusing the point costs nothing.

**While seated**, the driver keeps the game's controls and **Q** wheel. Hold `[` to reel or `]` to pay out. Release to stop. **Ctrl+X** detaches.

## If something goes wrong

- **Waiting for a compatible host** or no Guest panel. Compare installer IDs and check `UserLibs/JoofOTHFramework.NOTICE.txt` on both PCs. Windows builds 1 and 2 both report 1.2.0. Build 2 fixes co-op messages. Rejoin after restarting both games. If using your own compatible framework, check it includes the full 16-byte message label fix.
- **No pickup circles.** Ask the driver to close the stock winch menu and free any attached cable. Move close to a free socket and face it.
- **Stopped on a slope or after a jump.** Keep steering, shimmy along the ledge or back down. A snagged landing can put you back at a nearby clear foothold. Use **Ctrl+Home** if you want to return to the truck.
- **No movement or stuck controls.** Release both winch keys after a menu, lost focus or a range change. Return within range and press again. Remote input expires after 400 ms without a fresh command. The drum can take a few more frames to stop. Five seconds without mod communication can return a passenger to their truck. Rejoin and board again.
- **Zero input samples.** Give the mod five seconds of active play to retry. Use the driver's stock winch until the count rises. If a door or landing is blocked, reposition the truck. If controls or camera stay stuck, end the session. For troubleshooting, set `Diagnostics` to true and record the game build, truck, step and Hill Crew messages. Omit account IDs and room codes.
- **Roll back or remove.** Close the game. Restore a previous `UserData/HillCrew/Backups/HillCrew-*.bak` as `Mods/HillCrew.dll` or remove only that DLL. Leave shared dependencies in place. To undo a framework upgrade, restore the matching `JoofOTHFramework.dll-*.bak` and `JoofOTHFramework.NOTICE.txt-*.bak` from the same backup folder to their original names under `UserLibs`. Match the final identifier. Windows build 1 restores the message bug.

## Settings and manual install

With the game closed, edit `UserData/HillCrew.json`. Set `ShowHints` to false for fewer hints, `Multiplayer` to false for solo testing or `Enabled` to false to disable the mod. Existing settings inherit missing defaults. To remap actions, edit the `Controls` object. If missing, add `Controls` alongside `Keys`, using the values shown here.

```json
{
  "Controls": {
    "Use": "E", "Menu": "Q", "View": "B", "Sprint": "LeftShift",
    "Jump": "Space", "Reel": "R", "Pay": "T", "Cancel": "X",
    "Crouch": "C", "Flashlight": "L", "Map": "M", "Push": "H",
    "Grip": "Z", "BedSit": "J", "PassengerBrake": "G"
  }
}
```

Use distinct single keys within `Controls`. In `Help` and `Keys`, each base key must be unique across both groups, even for Ctrl combinations. A plain shortcut in either group takes priority over the same key in `Controls`. Open the panel with F9 or your saved `Help` shortcut to check for conflicts. Hold **Z** at a grip prompt on foot. In the driver’s seat **Z** still sounds the horn. The game keeps **F** for feedback and **V** for vehicle reset. Legacy shortcuts include **Ctrl+E** to exit, **Ctrl+J** to board, **Ctrl+G** to take a hook, **Ctrl+C** to clip, **Ctrl+B** to drop a loose hook and **Ctrl+P** for Tools.

**For a specific ZIP**, prepare a clean test copy with MelonLoader 0.7.3 x64, run the game once and close it. For co-op put the Windows build 2 framework DLL, license and notice in `UserLibs` on both PCs as `JoofOTHFramework.dll`, `JoofOTHFramework.LICENSE.txt` and `JoofOTHFramework.NOTICE.txt`. From the desired Hill Crew ZIP, copy `Mods/HillCrew.dll` and `UserData/HillCrew.json` to matching folders under the game root. Keep an existing custom configuration.
