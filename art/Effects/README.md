# Field effects

The [lamp](../../src/Effects/LampKit.cs) uses original geometry and palette colours. The left glove wraps around the 26 mm barrel. A raised switch under the thumb moves 3 mm. The right glove remains available for a cable or the controller. During a two-handed push or climb, the lamp moves to the jacket.

A passenger aims independently. The outside view shows a clamp at the right window. The hood camera shows only the passenger's left glove, sleeve and lamp. Both views use the same world light at the window. A vehicle can block the beam, particularly when aiming across its cabin. The mount follows the standard seat layout.

The [sound generator](../../src/Effects/Impacts.cs) creates short mono effects in memory at 22,050 samples per second. Footfalls combine a thud, filtered scrape and scattered impacts. Stance, speed relative to the supporting surface, water depth and landing affect the playback level. Doors use a latch and a low body resonance. A held switch or repeated state update stays quiet. Neither the installer nor the plugin needs a downloadable art or sound pack.

## Checking changes

Run `./Build.ps1 -Suite Foot` for the glove, switch, climb, brace and boot contacts. Run `./Build.ps1 -Suite Runtime` for two independent projected lights, snapshots, cleanup, sound variations and spatial playback requests. These checks run without a game window or speakers.

For a night trial, compare both clients' screenshots with [lamp observations](../../live/Local/Proof/NightTrial.cs) from the same action. Check the actual hotspot and shadows on a nearby surface, then turn the light off and return to vehicle orbit. The recorded strike is the first physics hit along the central ray. Rendering settings and material response determine the visible result. Compare the [event and source readings](../../live/Local/Proof/FootstepTrial.cs) with audio from both clients to judge distance, volume and missing or doubled sounds.
