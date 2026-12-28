# Field guide illustrations

The five [README](../../../README.md) plates use the mod’s original character, gloves, hook, remote and flashlight meshes. The two helpers’ right hands are posed for the cover. The close-ups use the hand animator and a detail camera. The vehicles, landscape, lights and sky are illustrations created for these pages. Nothing here captures a game session or measures gameplay.

To reproduce them from the repository root on Windows, prepare the pinned SDK once and use PowerShell 7.2 or later.

```powershell
./tools/Prepare-Build.ps1 -Sdk
./art/Character/FieldGuide/Render.ps1
```

The CPU renderer writes a 1440 × 592 cover and four 672 × 372 panels to `artifacts/illustrations/`. It does not overwrite published images. Changes to the mod’s meshes or animation can change the next render. Review both players’ poses, cable clearance, button travel and the light direction before replacing a file under `docs/images/`.
