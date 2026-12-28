#Requires -Version 7.2
# Optional continuation of a local candidate. CI, Duo and the cabin remain fresh.
# A receipt exists only after the route reader checked this exact log, including
# clean shutdown. Recheck the report with that same reader on every continuation.
function New-CrewContinuation([string]$Root,[string]$Previous,[string]$Key,[switch]$FieldCases) {
    $collection=if ($FieldCases) {'field-cases'} else {'candidates'}
    $source=$null
    if ($Previous) {
        if ($Previous -cnotmatch '\A[a-f0-9]{32}\z') { throw 'Expected a candidate ID.' }
        $source=$Root
        foreach ($part in 'artifacts',$collection,$Previous) {
            $source=Join-Path $source $part
            $item=[IO.DirectoryInfo]::new($source)
            if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw 'Missing or linked candidate.'
            }
        }
    }
    return @{from=$source;key=$Key;features=[bool]$FieldCases;restored=[Collections.Generic.List[string]]::new()}
}

function Assert-CrewFeatureContinuation([string]$Previous,[bool]$Run,[string]$Plugin,[int]$Count) {
    if ($Previous -and (!$Run -or !$Plugin -or $Count -lt 2)) {
        throw 'Use -ResumeFrom with -Run, the reviewed -Plugin hash and at least two trips. The last trip is always fresh.'
    }
}

function Restore-CrewRoute($State,[string]$Name,[string]$OutputDirectory) {
    if (!$State.from) { return $false }
    if ($State.features) {
        if ($Name -cnotmatch '\A([A-Za-z]+)-(Host|Guest)\z') { throw 'Invalid feature route.' }
        $null=Get-CrewFieldParameters $Matches[1] $Matches[2]
    } elseif ($Name -cnotmatch '\A(?:Controls-(?:Full|Picker)|Drive|Anchor|Tow[EQ]|Traverse|Cutoff|Climb|Repair)-(?:Host|Guest)\z') {
        throw 'Invalid field route.'
    }
    $receipt=[IO.FileInfo]::new((Join-Path $State.from "$Name.ok"))
    if (!$receipt.Exists) { return $false }
    $log=[IO.FileInfo]::new((Join-Path $State.from "$Name.log"))
    if (($receipt.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $receipt.Length -gt 2KB -or
        !$log.Exists -or ($log.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $log.Length -gt 1MB) {
        throw 'Unsafe or incomplete saved route.'
    }
    $bytes=[IO.File]::ReadAllBytes($log.FullName)
    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    if ([IO.File]::ReadAllText($receipt.FullName) -cne "$($State.key)|$Name|$hash") {
        throw 'Different candidate settings or saved report.'
    }
    $out=Join-Path $OutputDirectory "$Name.log"
    if (Test-Path -LiteralPath $out) { throw 'Route already exists.' }
    [IO.File]::WriteAllBytes($out,$bytes)
    $State.restored.Add($Name)
    return $true
}

function Save-CrewRoute($State,[string]$Name,[string]$Directory) {
    $hash=(Get-FileHash -LiteralPath (Join-Path $Directory "$Name.log") -Algorithm SHA256).Hash
    $receipt=Join-Path $Directory "$Name.ok"
    [IO.File]::WriteAllText("$receipt.tmp","$($State.key)|$Name|$hash")
    [IO.File]::Move("$receipt.tmp",$receipt)
}
