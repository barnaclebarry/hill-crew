#Requires -Version 7.2
[CmdletBinding()]
param([switch] $Built)
$ErrorActionPreference = 'Stop'
if (!$Built) {
    & "$PSScriptRoot/../../Build.ps1" -Suite Runtime
}
# Run the focused replay directly in a fresh assembly load context. This also works
# before the coordinator has registered the lane's entry point in the Runtime suite.
$assembly = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes(
    "$PSScriptRoot/bin/Release/net6.0/Runtime.Tests.dll"))
$count = $assembly.GetType('HandTests', $true).GetMethod('Run').Invoke($null, @())
if ($count -lt 1) { throw "Empty hands replay" }
"PASS $count equipment checks at 30, 60 and 120 fps"
