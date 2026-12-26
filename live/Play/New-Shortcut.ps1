#Requires -Version 7.2
# Optional desktop launcher for this trusted development checkout.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'The interactive client requires Windows.' }
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$launcher=(Resolve-Path -LiteralPath "$PSScriptRoot/Start.ps1").Path
$shell=Join-Path $env:ProgramFiles 'PowerShell/7/pwsh.exe'
if (!(Test-Path -LiteralPath $shell -PathType Leaf)) { throw 'Install PowerShell 7 for Windows first.' }
$folder=[Environment]::GetFolderPath('DesktopDirectory')
$file=Join-Path $folder 'Hill Crew - Two Players.lnk'
$arguments="-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -File """ + $launcher + """"
$ws=New-Object -ComObject WScript.Shell
$link=$ws.CreateShortcut($file)
if ((Test-Path -LiteralPath $file) -and ((Get-Item -LiteralPath $file).LinkType -or
    $link.TargetPath -ine $shell -or $link.Arguments -cne $arguments)) {
    throw 'Another shortcut already uses that name. Your existing file was kept.'
}
# A local mountain badge distinguishes practice from the normal Steam shortcut.
$icon=Join-Path $root 'artifacts/play/HillCrew.ico'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($icon))
if (Test-Path -LiteralPath $icon) {
    if ((Get-Item -LiteralPath $icon).LinkType) { throw 'Unexpected link for practice icon.' }
} else {
    Add-Type -AssemblyName System.Drawing.Common
    $bitmap=[Drawing.Bitmap]::new(128,128)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $bytes=[IO.MemoryStream]::new()
    $bg=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#112C32'))
    $green=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#66DFCC'))
    $sun=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#FFBA54'))
    try {
        $g.FillEllipse($bg,2,2,124,124)
        $g.FillEllipse($sun,35,29,23,23)
        $g.FillPolygon($green,[Drawing.Point[]]@(
            (New-Object Drawing.Point 14,89),(New-Object Drawing.Point 45,47),
            (New-Object Drawing.Point 58,64),(New-Object Drawing.Point 79,34),
            (New-Object Drawing.Point 115,89),(New-Object Drawing.Point 99,89),
            (New-Object Drawing.Point 79,58),(New-Object Drawing.Point 66,75),
            (New-Object Drawing.Point 76,89),(New-Object Drawing.Point 59,89),
            (New-Object Drawing.Point 45,69),(New-Object Drawing.Point 30,89)
        ))
        $bitmap.Save($bytes,[Drawing.Imaging.ImageFormat]::Png)
        $out=[IO.BinaryWriter]::new([IO.File]::Open($icon,'CreateNew','Write','None'))
        try {
            $out.Write([byte[]]@(0,0,1,0,1,0,128,128,0,0,1,0,32,0))
            $out.Write([int]$bytes.Length)
            $out.Write([int]22)
            $out.Write($bytes.ToArray())
        } finally { $out.Dispose() }
    } finally {
        foreach ($part in $bg,$green,$sun,$g,$bitmap,$bytes) { $part.Dispose() }
    }
}
$link.TargetPath=$shell
$link.Arguments=$arguments
$link.WorkingDirectory=$root
$link.Description='Two local Hill Crew practice windows. Tab switches players. F5 resets both.'
$link.IconLocation="$icon,0"
$link.Save()
$check=$ws.CreateShortcut($file)
if ($check.TargetPath -ine $shell -or $check.Arguments -cne $arguments -or $check.WorkingDirectory -ine $root) {
    throw 'Could not verify the desktop launcher.'
}
$file
