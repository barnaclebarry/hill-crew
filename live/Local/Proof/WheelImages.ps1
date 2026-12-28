#Requires -Version 7.2
# Private paired field observations only. Native UI state alone can describe a
# correct selection while its rendered icon layer is completely transparent.
# Compare pixels in projected icon boxes, excluding all labels at the centre.
function Read-WheelPhoto([string]$Path,[int]$Width,[int]$Height) {
    # Unity writes asynchronously. Never inspect a partial capture. Verify
    # projected dimensions before letting the Windows image decoder allocate.
    if (![IO.File]::Exists($Path)) { throw 'Missing Q photograph.' }
    $file=[IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        $header='89504E470D0A1A0A0000000D49484452{0:X8}{1:X8}' -f $Width,$Height
        if ([Convert]::ToHexString($file.ReadBytes(24)) -cne $header -or $file.BaseStream.Length -lt 57) {
            throw 'Wrong Q PNG dimensions or format.'
        }
        $null=$file.BaseStream.Seek(-12,[IO.SeekOrigin]::End)
        if ([Convert]::ToHexString($file.ReadBytes(12)) -cne '0000000049454E44AE426082') {
            throw 'Incomplete Q screenshot.'
        }
    }
    finally { $file.Dispose() }
    return [Drawing.Bitmap]::new($Path)
}

function Get-WheelBox($Shot,$Item,[int]$Index,[bool]$Ready) {
    $r=$Item.rect; $g=$Item.image; $key=$Item.key
    if (!$Item.node -or !$Item.root -or !$r.enabled -or $r.x.Count -ne 4 -or $r.y.Count -ne 4 -or
        $r.scale -le 0 -or $r.width -le 0 -or $r.height -le 0) { throw "Missing Q geometry for $key." }
    foreach ($n in $r.x+$r.y) { if (![double]::IsFinite($n)) { throw "Invalid Q corner for $key." } }
    $x=$r.x|Measure-Object -Minimum -Maximum; $y=$r.y|Measure-Object -Minimum -Maximum
    $dx=($x.Minimum+$x.Maximum-$Shot.width)/2
    $dy=($y.Minimum+$y.Maximum-$Shot.height)/2
    $radius=[math]::Sqrt($dx*$dx+$dy*$dy)
    $sector=([math]::Round([math]::Atan2($dx,$dy)*4/[math]::PI)+8)%8
    # Unity projects from bottom left. PNG rows start at the top.
    $left=[int][math]::Ceiling($x.Minimum); $top=[int][math]::Ceiling($Shot.height-$y.Maximum)
    $width=[int][math]::Floor($x.Maximum)-$left; $height=[int][math]::Floor($Shot.height-$y.Minimum)-$top
    if ($sector -ne $Index -or $left -lt 0 -or $top -lt 0 -or $left+$width -gt $Shot.width -or
        $top+$height -gt $Shot.height -or $width -lt 8 -or $height -lt 8 -or
        [math]::Max($width,$height) -gt $radius) { throw "Q icon off sector or clipped for $key." }
    if ($Ready -and (!$g.enabled -or !$g.isActiveAndEnabled -or $g.cull -ne $false -or
        $g.materialCount -lt 1 -or $g.absoluteDepth -lt 0 -or (!$Item.sprite -and !$Item.alternate) -or
        $g.alpha*$g.inherited*$g.tint[3] -lt .5)) { throw "Hidden enabled Q icon for $key." }
    return [Drawing.Rectangle]::new($left,$top,$width,$height)
}

function Measure-WheelGlyph($Base,$Choice,$Box) {
    $light=$still=$changed=$gold=$edge=0
    for ($y=$Box.Top;$y -lt $Box.Bottom;$y++) {
        $prior=$null
        for ($x=$Box.Left;$x -lt $Box.Right;$x++) {
            $a=$Base.GetPixel($x,$y); $b=$Choice.GetPixel($x,$y)
            # The observed stock cream is (255,249,238), selected gold
            # (255,214,83). Allow 12/255 per channel for blended edges.
            $v=$a.R -ge 243 -and $a.G -ge 237 -and $a.B -ge 226 -and $a.B -le 250
            if ($null -ne $prior -and $prior -ne $v) { $edge++ }
            $prior=$v
            if ($v) { $light++ }
            if ($b.R -ge 243 -and $b.G -ge 237 -and $b.B -ge 226 -and $b.B -le 250) { $still++ }
            # Gold tint replaces neutral strokes; static amber in the
            # world, a centre caption or a label in another slice cannot win.
            if ($b.R -ge 243 -and $b.G -ge 202 -and $b.G -le 226 -and $b.B -ge 71 -and $b.B -le 95) {
                $gold++
                if ($v) { $changed++ }
            }
        }
    }
    return [ordered]@{light=$light;edges=$edge;white=$still;gold=$gold;toGold=$changed;area=$Box.Width*$Box.Height}
}

function Assert-WheelImages($Visual) {
    $names='Camera','Map','Photo','Compendium','Music','Tools','Winch','Ignition'
    $enabled=$Visual.available
    foreach ($frame in $Visual.from,$Visual.to) {
        if ($frame -isnot [int] -and $frame -isnot [long]) { throw 'Invalid Q frame number.' }
    }
    if ($Visual.status -cne 'PASS' -or $Visual.selected -cne 'Camera' -or
        $Visual.from -lt 1 -or $Visual.to -le $Visual.from -or $enabled -isnot [array] -or
        @($names|Where-Object {$_ -cin $enabled}).Count -ne $enabled.Count -or
        'Camera' -cnotin $enabled -or 'Map' -cnotin $enabled -or 'Photo' -cnotin $enabled -or
        'Compendium' -cnotin $enabled) { throw 'Missing Q phases or availability.' }
    foreach ($key in $names) {
        $m=$Visual.pixels.$key
        foreach ($n in $m.area,$m.light,$m.edges,$m.white,$m.gold,$m.toGold) {
            if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0 -or $n -gt $m.area) {
                throw "Invalid Q pixel counts for $key."
            }
        }
        if ($m.area -lt 64 -or $m.toGold -gt $m.light -or $m.toGold -gt $m.gold -or $m.white+$m.gold -gt $m.area) {
            throw "Inconsistent Q counts for $key."
        }
        # Stock opaque strokes covered at least a third of each sampled
        # 22x22 box. Require area and edges to reject a few pixels or a
        # uniform wash. Availability controls which buttons can be muted.
        $min=[math]::Max(8,[math]::Ceiling($m.area*.1))
        if ($key -cin $enabled -and ($m.light -lt $min -or $m.edges -lt 4 -or
            ($key -cne 'Camera' -and $m.white -lt $min))) { throw "Blank or dim Q icon for $key." }
        if (($key -ceq 'Camera' -and $m.toGold -lt [math]::Max($min,$m.light*.6)) -or
            ($key -cne 'Camera' -and $m.toGold -ge $min)) { throw "Wrong Q selection on $key." }
    }
}

function Measure-WheelImages([string]$Dir,[ValidateSet('Host','Guest')]$Walker,$Before,$First) {
    Add-Type -AssemblyName System.Drawing
    $layers=@{}; $bitmaps=@{}
    try {
        foreach ($stage in 'Settled','Selected') {
            $path=Join-Path $Dir "$Walker.picker.$stage"
            $shot=Get-Content -LiteralPath "$path.json" -Raw|ConvertFrom-Json -AsHashtable
            if ($shot.items.Count -ne 8 -or $shot.width -lt 320 -or $shot.height -lt 180 -or
                $shot.width -gt 8192 -or $shot.height -gt 8192 -or $shot.frame -le $Before.view.frame -or
                $shot.frame -gt $First.view.frame) { throw "Missing Q layers or stale $stage geometry." }
            $bitmaps[$stage]=Read-WheelPhoto "$path.png" $shot.width $shot.height
            $layers[$stage]=$shot
        }
        $a=$layers.Settled; $b=$layers.Selected; $w=$First.navigation.wheel
        if ($a.sector -cne 'Neutral' -or $b.sector -cne 'Camera' -or $a.frame -ge $b.frame -or
            $a.width -ne $b.width -or $a.height -ne $b.height -or $w.selected -cne $b.sector -or
            $w.order.Count -ne 8 -or 'Camera' -cnotin $w.enabled) { throw 'Unmatched Q visual phases.' }
        $observed=[ordered]@{}
        for ($i=0;$i -lt 8;$i++) {
            $key=$w.order[$i]; $ready=$key -cin $w.enabled
            $l=@($a.items|Where-Object key -CEQ $key); $r=@($b.items|Where-Object key -CEQ $key)
            if ($l.Count -ne 1 -or $r.Count -ne 1 -or $l[0].node -ne $r[0].node -or
                $l[0].root -ne $r[0].root) { throw "Mismatched Q icon for $key." }
            $box=Get-WheelBox $a $l[0] $i $ready
            if (!$box.Equals((Get-WheelBox $b $r[0] $i $ready))) { throw "Shifted Q icon for $key." }
            $observed[$key]=Measure-WheelGlyph $bitmaps.Settled $bitmaps.Selected $box
        }
        $result=[ordered]@{status='PASS';from=$a.frame;to=$b.frame;selected=$b.sector;available=$w.enabled;pixels=$observed}
        Assert-WheelImages $result
        return $result
    }
    finally { foreach ($bmp in $bitmaps.Values) { $bmp.Dispose() } }
}
