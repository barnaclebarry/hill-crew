# Hill Crew 0.4.0 alpha

**Install the same release on both PCs.** Version 0.4.0 uses protocol 6. Older builds cannot join this crew. Start a private session in the game and invite your friend as usual. Press **F9** in each truck to show the Hill Crew panel. If you changed the Help key, use that key instead. Wait for **Host** on one panel and **Guest** on the other. Check that both show version **0.4.0** and that the input counters advance. For an exact build match, compare the ten-character IDs printed by the installers.

The player installer supports the normal Steam game on Windows x64. The [two-window developer launcher](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/master/live/Local) has its own setup. Use a disposable save for testing. A copied folder can still share your Steam profile and cloud saves.

The target is Steam build `27598189`. Check the [release verification](https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/master/sprint/VERIFICATION.md) before testing. Separate-PC Steam play, controller input, long-distance terrain and seat alignment across vehicles still need playtesting.

## Install or update on Windows x64

**Download a fresh installer on both PCs for this update.** Scripts from before 0.2.3 can fetch the latest mod while keeping the earlier Windows networking library. Close the game, download [Install-HillCrew.cmd](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/latest/download/Install-HillCrew.cmd) on each PC. Double-click it to update the usual Steam copy. For a separate test folder, use the command below instead. Save the installer for future updates. Windows may ask you to confirm the unsigned installer. Review the [source](https://github.com/barnaclebarry/rv-over-the-hill-yet/tree/master/installer) if unsure.

The installer locates the game's Steam library. If it cannot identify a single copy, select `over the hill.exe` in the file picker. To target a separate test copy, open PowerShell in the installer folder and replace the example path with your test game folder. Run both commands in the same window.

```powershell
$env:HILLCREW_GAME_DIR = 'D:\Games\over the hill test'
& .\Install-HillCrew.cmd
```

The script downloads the latest published master package and verifies it against the GitHub release digest and package checksums. It adds missing [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) and [JoofOTHFramework 1.2.0 for Windows, Hill Crew build 2](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/joof-1.2.0-hc2). If the installer finds a compatible MelonLoader DLL and `version.dll`, it keeps that setup without checking for additional loaders. Otherwise, it stops if it detects files from a partial or different loader. Repair the loader manually or select a clean test copy. The script never starts the game.

Windows build 2 preserves the full 16-byte label on Fusion messages so the game can recognize co-op traffic. It includes the MIT license and omits the optional Proton shutdown timer. The installer recognizes the previous Hill Crew framework and notice by their exact checksums and backs them up before replacement. It keeps other compatible framework builds, custom settings and unrelated mods. If you supply your own library, check both players have the message fix. The two Windows builds both report version 1.2.0. The bundled `UserLibs/JoofOTHFramework.NOTICE.txt` identifies the build.

Start the copy you installed to, through Steam for a normal installation, and allow the loader to complete its first-run setup. If a dependency prompt appears, check the [loader requirements](https://github.com/LavaGang/MelonLoader/tree/v0.7.3#requirements). Keep the same framework version on each PC.

## Manual setup for a specific ZIP

1. Start with matching copies of *over the hill*. The development target is Steam build `27598189`.
2. Use [MelonLoader 0.7.3 for Windows x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) on the test copy. Let the loader prepare its game libraries once, then close the game.
3. For co-op, use the [Windows build 2 framework ZIP](https://github.com/barnaclebarry/rv-over-the-hill-yet/releases/tag/joof-1.2.0-hc2) on both PCs. On a clean test copy, place `JoofOTHFramework.dll` in `UserLibs` and keep the included license and notice alongside it as `JoofOTHFramework.LICENSE.txt` and `JoofOTHFramework.NOTICE.txt`. Solo play can run without this library. Use a private session with matching copies of Hill Crew and the framework.
4. From this build, copy `Mods/HillCrew.dll` and `UserData/HillCrew.json` to the corresponding directories under the test game's root. Keep a previous configuration if you have already customized it.
5. Start the game and enter a truck. Wait until the Hill Crew panels show **Host** and **Guest** for co-op, or **Solo** when playing alone. Press **F9** to see the controls and input sample count. Move the steering control. The count should rise. If it stays at zero, use the stock driver winch controls and see the diagnostics below.

For an older or development ZIP, copy the two mod files manually. The included installer always follows the latest master release. Wheel Tuning is optional and independent of the build.

## First trip

1. Park side by side on dry ground. Leave room for both doors. Each driver starts on the hood. Look toward your side, then down to check the ground. **B** switches to the exterior and back.
2. Stop and press **E**. Each exit starts at eye height. Use **WASD** to move, hold **Left Shift** to sprint and press **Space** to jump. Press **B** to follow from behind. Left-drag to orbit, right-drag to turn your character and scroll to zoom.
3. Look at your friend's **right door**. Wait for the **E ride** prompt, then press **E**. The driver keeps steering. You can inspect the passenger side independently. Stop before getting out. Approach your own left door and use **E** to drive again.
4. For a recovery, park near a winchable tree. Take a hook or select a point using the steps below. Check the truck number and cable length on the HUD. Step clear of the truck’s path and the cable before you pull.

### On-foot controls

| Key | Action |
|---|---|
| E | Use the highlighted door, socket or anchor. Tap again to confirm a new choice. |
| Q | Tap for Winch. Hold and move the mouse or tap W, A, S or D to select a sector, then release Q. |
| E or left click | In Winch, confirm the socket, then the attachment point. Aim, use A / D, press Tab or scroll to change the highlighted choice. |
| R / T | Hold R to pull or T to pay out. Release to stop. |
| X | Cancel the chooser, drop a loose hook or detach the selected cable. |
| B | Toggle first person and third person. In a seat, toggle hood and exterior. |
| F9 | Show the controls, version and input counter. |
| Ctrl+Home | Return to your original truck where you left it. |

**Carry a hook.** Walk up to a free socket on either parked truck. Aim at the hook and tap **E**. Walk it to a tree or existing portable anchor. When the clip prompt appears, press **E** again. A loose hook exerts no force.

**Select a point.** Tap **Q**, choose the truck and hook, press **E**, then aim or cycle to a highlighted point and press **E**. The chooser uses the selected truck's native winch points and cable range. The point can be farther away than you can physically reach. Press **Q** or **X** to cancel. Wait for the cable length before using **R** or **T**.

**Place a ground anchor.** Equip a portable anchor with an available charge. Stand where you can see clear ground and the intended hook. Hold **Q**, move the mouse right or tap **D** to highlight **Tools**, then release **Q**. Choose the anchor in the game's Tools menu. Move the mouse over the terrain. When the preview is valid, tap **E** once to place it or use the game's cancel control to back out. The game checks the terrain and spends one charge on placement.

**Use that anchor.** Check for a clear line from the truck's hook to the anchor. A tree can block a point even inside winch range. Either carry the hook over or select the point with **Q**. Reusing the point costs no extra charge. Press **R** or **T** after leaving the menu. A key held through the preview won't start the winch.

**While seated**, use **E** to exit when stopped and clear of obstacles. The driver's stock Q wheel, gears, brake and winch controls remain available. Hold **[** or **]** to operate a connected cable from the seat. Release to stop. **Ctrl+X** detaches.

### Settings and upgrades

Close the game before editing `UserData/HillCrew.json`. The installer preserves existing settings and other mods. An older settings file gets the new defaults in memory. You can add the following top-level property alongside `Keys` to remap them. Include a comma between JSON properties.

```json
"Controls": {
  "Use": "E", "Menu": "Q", "View": "B", "Sprint": "LeftShift",
  "Jump": "Space", "Reel": "R", "Pay": "T", "Cancel": "X"
}
```

Use distinct single keys in `Controls`. `Keys` and `Help` also accept Ctrl chords. Letters, numbers, F1 through F12, Space, Tab, Home, End, Insert, Delete, PageUp, PageDown, Enter, Backspace and common punctuation are supported. Avoid the game's F and V shortcuts for feedback and vehicle reset. A custom plain key in the old map takes priority over a new binding on the same key. The HUD flags which action to rebind.

The original shortcuts still work. **Ctrl+E** exits, **Ctrl+J** boards at the nearest eligible door, **Ctrl+G** takes a hook, **Ctrl+C** clips it, **Ctrl+B** cancels and **Ctrl+P** opens Tools on foot. Replace a custom **Ctrl+F** boarding shortcut if it opens Feedback.

Set `ShowHints` to false for fewer hints, `Multiplayer` to false for solo testing or `Enabled` to false to disable Hill Crew on the next start.

## Limits and recovery

- During a co-op connection the guest panel can be hidden or show **Waiting for a compatible host**. If it stays that way, check that both players installed the same package and the Windows build 2 framework, then restart both games and rejoin the private session. The host panel or truck count alone cannot confirm the guest connection.
- The cab and door offsets use one provisional profile. Verify body alignment on a specific truck before driving. Long-distance terrain visibility and collision need live checks at 50 m, 250 m and 1 km.
- One person operates each cable at a time. Release before changing directions or handing over. The motor stops after 400 ms without a fresh command. A stopped cable stays attached.
- After a menu, lost focus or connection problem, release both winch keys and press again. Five seconds of silence on the mod connection can return a passenger to their own truck. Reconnect and board again.
- If the truck pins your character or the ground disappears, the mod can return you to the driver seat. Release WASD to resume driving, check your parking brake and look for the attached cable before continuing.
- If the input count stays at zero for five seconds of active play, the mod tries the next supported callback. Keep using the driver's stock controls until the counter rises. If the game cannot confirm clearance, brake state or a safe floor, stay seated or reposition the truck. If the camera or driving inputs behave unexpectedly, pause the test and exit the isolated session.
- Set `Diagnostics` to true for local troubleshooting. Record the game build, vehicle model, the Hill Crew messages, whether the input count rose and which step failed. Exclude personal identifiers and room codes.
- To roll back the mod, close the game. Copy a previous `UserData/HillCrew/Backups/HillCrew-*.bak` over `Mods/HillCrew.dll`. If you also need to undo the framework update, copy the matching `JoofOTHFramework.dll-*.bak` and `JoofOTHFramework.NOTICE.txt-*.bak` from the same backup folder over their original files in `UserLibs`. Match the final identifier in both filenames. Returning to Windows build 1 also restores the co-op message issue.
- To remove the mod, remove only `Mods/HillCrew.dll`. Keep your settings in `UserData/HillCrew.json` if desired. Leave shared libraries used by other mods in place. Check ordinary driving, braking, camera and the stock winch before further testing.
