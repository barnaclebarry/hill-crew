#Requires -Version 7.2
$ErrorActionPreference='Stop'
if (!('HillCrew.Local.BankPathTests' -as [type])) {
    Add-Type -Path "$PSScriptRoot/BankPath.cs","$PSScriptRoot/BankPathTests.cs"
}
"PASS $([HillCrew.Local.BankPathTests]::Check()) bank path checks"
