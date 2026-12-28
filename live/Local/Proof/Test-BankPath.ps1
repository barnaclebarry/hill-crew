#Requires -Version 7.2
$ErrorActionPreference='Stop'
if (!('HillCrew.Local.BankPathTests' -as [type])) {
    Add-Type -Path "$PSScriptRoot/BankPath.cs","$PSScriptRoot/BankPathTests.cs",
        "$PSScriptRoot/FarBankPath.cs","$PSScriptRoot/FarBankPathTests.cs"
}
"PASS $([HillCrew.Local.BankPathTests]::Check()) bank path checks and $([HillCrew.Local.FarBankPathTests]::Check()) opposite bank checks"
