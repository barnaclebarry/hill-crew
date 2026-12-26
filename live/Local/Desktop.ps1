#Requires -Version 7.2
# The UI owns only its own progress window. The game windows manage their own controls.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
[Windows.Forms.Application]::SetHighDpiMode([Windows.Forms.HighDpiMode]::SystemAware) | Out-Null
$title='Over the Hill  |  Local Co-op'
$state=[hashtable]::Synchronized(@{ Label='Preparing your local session';Percent=2;Ready=$false;Cancelled=$false })
$form=[Windows.Forms.Form]::new()
$worker=[PowerShell]::Create()
$async=$null
try {
    $form.Text=$title
    $form.StartPosition='CenterScreen'
    $form.FormBorderStyle='FixedDialog'
    $form.MaximizeBox=$false
    $form.ClientSize=[Drawing.Size]::new(494,228)
    $form.BackColor=[Drawing.Color]::FromArgb(22,39,42)
    $form.ForeColor=[Drawing.Color]::FromArgb(242,242,226)
    $form.Font=[Drawing.Font]::new('Segoe UI',10)
    $form.AutoScaleMode='Dpi'
    $exe=Join-Path $env:LOCALAPPDATA 'HillCrew/Field/27598189/Host/over the hill.exe'
    if (Test-Path -LiteralPath $exe) { $form.Icon=[Drawing.Icon]::ExtractAssociatedIcon($exe) }
    function New-ProgressLabel([string]$Text,[int]$Y,[int]$Height) {
        $line=[Windows.Forms.Label]::new()
        $line.Text=$Text
        $line.SetBounds(25,$Y,448,$Height)
        $form.Controls.Add($line)
        return $line
    }
    $heading=New-ProgressLabel 'Emerald Lake' 18 38
    $heading.Font=[Drawing.Font]::new('Segoe UI Semibold',19)
    $heading.ForeColor=[Drawing.Color]::FromArgb(255,201,112)
    $null=New-ProgressLabel 'Host on the left     /     Guest on the right' 62 27
    $label=New-ProgressLabel $state.Label 101 31
    $progress=[Windows.Forms.ProgressBar]::new()
    $progress.SetBounds(26,134,438,7)
    $form.Controls.Add($progress)
    $tip=New-ProgressLabel 'Both games will enter the map automatically.' 158 25
    $hint=New-ProgressLabel 'Close either game to end the session and restore settings.' 181 26
    $hint.ForeColor=[Drawing.Color]::FromArgb(166,202,193)
    $form.Add_FormClosing({ param($s,$eventArgs)
        if (!$state.Done) {
            $eventArgs.Cancel=$true
            $state.Cancelled=$true
            $s.Hide()
        }
    })
    $form.Show()
    [void]$worker.AddCommand((Join-Path $PSScriptRoot 'Start.ps1')).AddParameter('ProgressState',$state)
    $async=$worker.BeginInvoke()
    $readyAt=$null
    while (!$async.IsCompleted) {
        [Windows.Forms.Application]::DoEvents()
        if (!$readyAt -and $state.Ready) {
            $readyAt=[DateTime]::UtcNow
            $tip.Text='Ctrl+E to get out   /   WASD to walk   /   F9 for controls'
        }
        if ($readyAt -and ([DateTime]::UtcNow-$readyAt).TotalSeconds -gt 1.5) {
            $form.Hide()
            break
        }
        $label.Text=$state.Label
        $progress.Value=$state.Percent
        Start-Sleep -Milliseconds 110
    }
    $null=$worker.EndInvoke($async)
    if ($worker.HadErrors) { throw $worker.Streams.Error[-1] }
} catch {
    $state.Cancelled=$true
    $form.Hide()
    [void][Windows.Forms.MessageBox]::Show($_.Exception.GetBaseException().Message,$title,'OK','Warning')
    exit 1
} finally {
    $state.Done=$true
    $form.Dispose()
    $worker.Dispose()
}
