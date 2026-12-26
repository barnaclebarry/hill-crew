# Hill Crew 0.2.3 alpha

**Both players should use the same build.** Press F9 to compare versions. Earlier 0.1.0 copies use a different message format. Your existing 0.1.0 settings still work.

**Board with Ctrl+J.** The old Ctrl+F shortcut opens the game's Feedback screen. Since 0.2.2 Hill Crew updates the original default layout in memory and leaves your settings file intact. If you customized the layout and still have Ctrl+F under `Keys.Board`, change it to a free key with the game closed. Check F9 for the active shortcut.

This build also detects the starter truck's child-mounted winch and stops the walker at solid walls even when Unity ignores contacts on the character layer.

A driver can keep steering while a second player rides, gets out, carries a hook to a tree and operates the winch. Each player keeps their own truck. This build provides one passenger seat.

## Test status

Two real local game processes on Steam build `27598189` passed the Emerald Lake boarding, ride, free hook, return and driving checks. Each driver also passed the window focus test. The [one-PC developer launcher](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/master/live/Local) is separate from this player installer. A two-PC connection, precise cab alignment, stock rope movement, controller input and long-distance terrain still need playtesting. Use disposable saves and an isolated setup. A copied game folder can share your Steam profile and cloud saves.

## Install or update on Windows x64

**Download a fresh installer on both PCs for this update.** Older saved scripts fetch the latest mod but keep the earlier Windows networking library. Close the game, download [Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) and double-click it. Save this copy for future updates. Windows may ask you to confirm the unsigned installer. Review the [source](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/master/installer) if unsure.

The installer locates the game's Steam library. If it cannot identify a single copy, select `over the hill.exe` in the file picker. To target a separate test copy, set `HILLCREW_GAME_DIR` for the current PowerShell session before running the script.

```powershell
$env:HILLCREW_GAME_DIR = 'D:\Games\over the hill test'
& .\Install-HillCrew.cmd
```

The script downloads the latest published master package and verifies it against the GitHub release digest and package checksums. It adds missing [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) and [JoofOTHFramework 1.2.0 for Windows, Hill Crew build 2](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/joof-1.2.0-hc2). A partial or conflicting loader stops the installation. Repair the loader manually or select a clean test copy. The script never starts the game.

Windows build 2 preserves the full 16-byte label on Fusion messages so the game can recognize co-op traffic. It includes the MIT license and omits the optional Proton shutdown timer. The installer recognizes the previous Hill Crew framework and notice by their exact checksums and backs them up before replacement. It keeps other compatible framework builds, custom settings and unrelated mods. If you supply your own library, check both players have the message fix. The two Windows builds both report version 1.2.0. The bundled `UserLibs/JoofOTHFramework.NOTICE.txt` identifies the build.

Launch through Steam and allow the loader to complete its first-run setup. If a dependency prompt appears, check the [loader requirements](https://github.com/LavaGang/MelonLoader/tree/v0.7.3#requirements). Compare the build number printed by the installer on both PCs. Keep the same framework version on each.

## Manual setup for a specific ZIP

1. Start with matching copies of *over the hill*. The development target is Steam build `27598189`.
2. Use [MelonLoader 0.7.3 for Windows x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) on the test copy. Let the loader prepare its game libraries once, then close the game.
3. For co-op, use the [Windows build 2 framework ZIP](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/joof-1.2.0-hc2) on both PCs. On a clean test copy, place `JoofOTHFramework.dll` in `UserLibs` and keep the included license and notice alongside it as `JoofOTHFramework.LICENSE.txt` and `JoofOTHFramework.NOTICE.txt`. Solo play can run without this library. Use a private session with matching copies of Hill Crew and the framework.
4. From this build, copy `Mods/HillCrew.dll` and `UserData/HillCrew.json` to the corresponding directories under the test game's root. Keep a previous configuration if you have already customized it.
5. Start the test game and enter a truck. Look for the **Hill Crew** panel. Press **F9** to see the controls and input sample count. Move the steering control. The count should rise. If it stays at zero, retain stock driver winch controls and see the diagnostics below.

For an older or development ZIP, copy the two mod files manually. The included installer always follows the latest master release. Wheel Tuning is optional and independent of the build.

## First trip

Park two trucks side by side on level, dry ground near a stock winch tree. Leave room at the passenger door.

1. The second player presses **Ctrl+E** to get out, walks to the first truck's right door and presses **Ctrl+J**. The driver accepts with **Ctrl+Y**. Confirm that only the driver steers.
2. Stop the truck. The passenger gets out, approaches a bumper socket and presses **Ctrl+G** when prompted. Carry the free line to the tree. Press **Ctrl+C** when the clip prompt appears. The driver may need to approve the attachment. Wait for the cable length to appear.
3. The person outside presses **Ctrl+R**. The driver approves. Hold **[** to pull, release to hold, then hold **]** to pay out. **Ctrl+X** detaches the cable. The driver can revoke control with **Ctrl+V**.
4. Walk back to the passenger door and board again. Take a short drive, stop and check both players can see the exit. **Ctrl+Home** returns control to your own vehicle at its parked location.

For solo play, get out of your truck and follow the same hook and winch steps. Your own request needs no second approval. Walk to the left door and press **Ctrl+J** to drive again.

## Controls

| Action | Default key |
|---|---|
| Show or hide detailed controls | F9 |
| Get out when stationary | Ctrl+E |
| Walk and jog | WASD and left Shift, or left stick and stick click |
| Enter the closest available door | Ctrl+J |
| Accept or decline the active prompt | Ctrl+Y or Ctrl+N |
| Recover control of the original truck | Ctrl+Home |
| Take the nearest eligible hook | Ctrl+G |
| Cancel carrying | Ctrl+B |
| Clip to a reachable tree or existing ground anchor | Ctrl+C |
| Ask for the current cable | Ctrl+R |
| Reel in or pay out | Hold [ or ] |
| Stop the motor and keep the cable | Release the key or press backslash |
| Detach | Ctrl+X |
| Revoke or surrender operation | Ctrl+V |

### Ground anchors

Use the game's normal placement controls to set a portable anchor first. While carrying a hook, walk to the placed anchor and look for **Ctrl+C clip ground anchor**. The driver verifies its current network ID. If the object was replaced, pick it again. Moving targets are excluded. **Ctrl+P** is reserved. Direct placement from the walking controls is disabled pending a live inventory test. Hill Crew applies no pulling force while you carry a loose hook.

### Settings

Edit `UserData/HillCrew.json` with the test game closed. Set `ShowHints` to false for a quieter HUD. `Help` and the entries under `Keys` accept distinct letters, digits, F1 through F12, Home, End, Insert, Delete, Space, Tab, Enter, Backspace, PageUp, PageDown and common punctuation. Prefix a key with `Ctrl+` for a chord. Choose a different base key for each action. Walking axes use the built-in movement bindings. Set `Multiplayer` to false for solo testing only. Set `Enabled` to false to disable the plugin on the next start.

## Limits and recovery

- The cab and door offsets use one provisional profile. Verify body alignment on a specific truck before driving. Long-distance terrain visibility and collision need live checks at 50 m, 250 m and 1 km.
- The original input owner drives and confirms cable changes. Delegated movement cuts out after 400 ms without a refresh at the receiving motor. Menus and lost focus also interrupt control. Request it again after an interruption. A neutral command keeps the cable attached.
- After a connection problem, release both winch keys. If offered, press **Ctrl+R** for fresh approval. A held button cannot restart a stopped motor after reapproval. A silent command channel times out after five seconds even if the lobby still lists both players. Check your original truck and request another ride when connected.
- If the input count stays at zero for five seconds of active play, the mod tries the next supported callback. Keep using the driver's stock controls until the counter rises. If the game cannot confirm clearance, brake state or a safe floor, stay seated or reposition the truck. If the camera or driving inputs behave unexpectedly, pause the test and exit the isolated session.
- Set `Diagnostics` to true for local troubleshooting. Record the game build, vehicle model, the Hill Crew messages, whether the input count rose and which step failed. Exclude personal identifiers and room codes.
- To roll back the mod, close the game. Copy a previous `UserData/HillCrew/Backups/HillCrew-*.bak` over `Mods/HillCrew.dll`. If you also need to undo the framework update, copy the matching `JoofOTHFramework.dll-*.bak` and `JoofOTHFramework.NOTICE.txt-*.bak` from the same backup folder over their original files in `UserLibs`. Match the final identifier in both filenames. Returning to Windows build 1 also restores the co-op message issue.
- To remove the mod, remove only `Mods/HillCrew.dll`. Keep your settings in `UserData/HillCrew.json` if desired. Leave shared libraries used by other mods in place. Check ordinary driving, braking, camera and the stock winch before further testing.
