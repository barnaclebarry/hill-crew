#Requires -Version 7.2
# Synthetic UI geometry and PNGs. The original failure had all native
# actions working but a transparent icon group above a visible empty ring.
. "$PSScriptRoot/WheelImages.ps1"
Add-Type -AssemblyName System.Drawing
function New-WheelPair([string]$Dir,[string]$Role,$Order,[string]$Fault) {
    foreach ($phase in 'Settled','Selected') {
        $choice=$phase -ceq 'Selected'
        $shot=@{width=480;height=320;sector='Neutral';frame=10;items=@()}
        if ($choice) { $shot.sector='Camera'; $shot.frame=14 }
        $path=Join-Path $Dir "$Role.picker.$phase"
        $bmp=[Drawing.Bitmap]::new(480,320)
        $paint=[Drawing.Graphics]::FromImage($bmp)
        $cream=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,249,238))
        $gold=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,214,83))
        try {
            $paint.Clear([Drawing.Color]::DarkSlateGray)
            $paint.FillEllipse([Drawing.Brushes]::Black,150,70,180,180)
            if ($choice) { $paint.FillRectangle($gold,196,151,88,18) }
            for ($i=0;$i -lt 8;$i++) {
                $key=$Order[$i]
                $x=[int](240+65*[math]::Sin($i*[math]::PI/4))
                $y=[int](160+65*[math]::Cos($i*[math]::PI/4))
                $g=@{enabled=$true;isActiveAndEnabled=$true;alpha=1;inherited=1;tint=@(1,1,1,1)
                    cull=$false;materialCount=1;absoluteDepth=10}
                $rect=@{x=@(($x-11),($x+11),($x+11),($x-11));y=@(($y-11),($y-11),($y+11),($y+11))
                    width=22;height=22;scale=1;enabled=$true}
                $item=@{key=$key;node=35+$i;root=15+$i;sprite=$true;alternate=$false;image=$g;rect=$rect}
                $shot.items+=$item
                if ($Fault -eq 'hidden') { $g.inherited=0 }
                if ($Fault -eq 'blank') { continue }
                if ($Fault -eq 'partial' -and $key -eq 'Map') { continue }
                if ($Fault -eq 'lost' -and $key -eq 'Music' -and $choice) { continue }
                if ($Fault -eq 'moved' -and $key -eq 'Photo') { $rect.x=@(0,2,2,0) }
                if ($Fault -eq 'stale' -and $choice) { $shot.frame=10 }
                if ($Fault -eq 'culled' -and $key -eq 'Tools') { $g.cull=$true }
                if ($Fault -eq 'sprite' -and $key -eq 'Photo') { $item.sprite=$false }
                $brush=$cream
                if ($key -eq 'Ignition' -or ($Fault -eq 'dim' -and $key -eq 'Compendium')) {
                    $brush=[Drawing.Brushes]::DimGray
                }
                if ($choice -and (($key -eq 'Camera' -and $Fault -notin 'wrong','label','dot') -or
                    ($key -eq 'Tools' -and $Fault -in 'wrong','double'))) { $brush=$gold }
                $paint.FillRectangle($brush,$x-6,320-$y-5,12,10)
                if ($choice -and $Fault -eq 'dot') { $paint.FillRectangle($gold,$x,320-$y,1,1) }
                if ($Fault -eq 'flat') { $paint.FillRectangle($brush,$x-11,320-$y-11,22,22) }
            }
            $bmp.Save("$path.png",[Drawing.Imaging.ImageFormat]::Png)
            if ($choice -and $Fault -eq 'missing') { [IO.File]::Delete("$path.png") }
            if ($choice -and $Fault -eq 'truncated') {
                $f=[IO.File]::OpenWrite("$path.png")
                try { $f.SetLength($f.Length-1) } finally { $f.Dispose() }
            }
            if ($choice -and $Fault -eq 'size') { $shot.width++ }
            $shot|ConvertTo-Json -Depth 10 -Compress|Set-Content -LiteralPath "$path.json"
        }
        finally { $gold.Dispose(); $cream.Dispose(); $paint.Dispose(); $bmp.Dispose() }
    }
}

function Test-WheelImages {
    $dir=Join-Path ([IO.Path]::GetTempPath()) ("crew-wheel-"+[guid]::NewGuid().ToString('N'))
    $null=[IO.Directory]::CreateDirectory($dir)
    $order='Photo','Compendium','Map','Music','Camera','Ignition','Tools','Winch'
    $enabled=@($order|Where-Object { $_ -ne 'Ignition' })
    $before=@{view=@{frame=7}}
    $first=@{view=@{frame=22};navigation=@{wheel=@{selected='Camera';order=$order;enabled=$enabled}}}
    $count=0
    try {
        foreach ($role in 'Guest','Host') {
            foreach ($fault in 'none','hidden','blank','partial','lost','moved','stale','culled','sprite',
                'dim','wrong','label','dot','double','flat','missing','truncated','size') {
                New-WheelPair $dir $role $order $fault
                try { $verified=Measure-WheelImages $dir $role $before $first }
                catch {
                    if ($fault -eq 'none' -or $_.Exception.Message -notmatch 'Q ') { throw }
                    $count++
                    continue
                }
                if ($fault -ne 'none' -or $verified.status -ne 'PASS' -or $verified.pixels.Camera.toGold -ne 120 -or
                    $verified.available.Count -ne 7 -or $verified.pixels.Ignition.light) { throw "Bad $role Q result for $fault." }
                $count++
            }
        }
    }
    finally {
        foreach ($role in 'Guest','Host') {
            foreach ($stage in 'Settled','Selected') {
                foreach ($type in 'png','json') { [IO.File]::Delete((Join-Path $dir "$role.picker.$stage.$type")) }
            }
        }
        [IO.Directory]::Delete($dir)
    }
    Write-Host "PASS $count Q image checks"
}
Test-WheelImages
