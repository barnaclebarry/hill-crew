#Requires -Version 7.2
# Optional flat-ground animation report. No game assemblies, saved traces or pass threshold.
[CmdletBinding()]
param([switch]$Json)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '../../src'
$files = @("$src/Shared/CrewV1.cs", "$src/Host/Live.cs") + @(
    Get-ChildItem -LiteralPath "$src/Foot" -Recurse -File -Filter '*.cs' | ForEach-Object FullName
)
Add-Type -Path $files

function Measure-BootWindow($Frames, $First, $Last, $Rate, $Speed, $Phase) {
    $windows = 0
    $travel = $update = 0.0
    foreach ($side in 'Left', 'Right') {
        $origin = $previous = $null
        for ($i = $First; $i -le $Last; $i++) {
            $sole = $Frames[$i].$side
            # Match StrideChecks in CharacterTests.cs. A lift ends this boot's contact.
            if ([math]::Abs($sole.Y) -ge 0.00001) {
                $origin = $previous = $null
                continue
            }
            $point = [System.Numerics.Vector2]::new($sole.X, $sole.Z)
            if ($null -eq $origin) {
                $origin = $point
                continue
            }
            if ($null -eq $previous) {
                $windows++
                $previous = $origin
            }
            $travel = [math]::Max($travel, [System.Numerics.Vector2]::Distance($origin, $point))
            $update = [math]::Max($update, [System.Numerics.Vector2]::Distance($previous, $point))
            $previous = $point
        }
    }
    [pscustomobject]@{
        Hz = $Rate
        SpeedMps = $Speed
        Phase = $Phase
        Contacts = $windows
        MaxTravelMm = if ($windows) { [math]::Round(1000 * $travel, 3) }
        MaxUpdateMm = if ($windows) { [math]::Round(1000 * $update, 3) }
    }
}

$report = foreach ($rate in 30, 60, 120) {
    foreach ($speed in 2.15, 5.4) {
        $rig = [HillCrew.Foot.HumanRig]::new(1)
        $stop = 3 * $rate
        # Include the last stationary pose before launch and the last moving pose before stopping.
        $frames = for ($i = 0; $i -le $stop + $rate / 2; $i++) {
            $v = if ($i -gt 0 -and $i -le $stop) { $speed } else { 0 }
            $root = [HillCrew.V1.Vec]::new(0, 0, [math]::Min($i, $stop) * $speed / $rate)
            $rig.Walk([HillCrew.V1.Pose]::new(1, $root, 0, $v, $false), 1 / $rate)
            [pscustomobject]@{ Left = $rig.LeftBoot.World; Right = $rig.RightBoot.World }
        }
        Measure-BootWindow $frames 0 ($rate / 2) $rate $speed Start
        Measure-BootWindow $frames $rate $stop $rate $speed Steady
        Measure-BootWindow $frames $stop ($stop + $rate / 2) $rate $speed Stop
    }
}
if ($Json) { $report | ConvertTo-Json -Compress } else { $report | Format-Table -AutoSize }
