#Requires -Version 7.2
# Optional pre-rename check in a full checkout. Only the pinned asset validator
# runs. It gets an invented release and cannot initiate a download or install.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$original='barnaclebarry/rv-over-the-hill-yet'
$destination='barnaclebarry/hill-crew'
$revisions=@{
    '0.4.0'='c256abe31b2d975387df0153cb07a9a9d8e979e9'
    '0.5.0'='9ab2889173579ea2fb632f6d4fc48d6f9c6b8cd1'
}

function New-HillReleaseExample([string]$Project) {
    $tag='v0.7.0-build.88.1'
    $web="https://github.com/$Project/releases"
    return @{ tag_name=$tag; html_url="$web/tag/$tag"; immutable=$true; draft=$false; prerelease=$false
        assets=@(@{ name='HillCrew-win-x64.zip'; state='uploaded'; size=1024; digest='sha256:'+('a'*64)
            browser_download_url="$web/download/$tag/HillCrew-win-x64.zip" }) }
}
function Confirm-HillAssetCheck([string]$Project,[bool]$Expected) {
    $accepted=$false
    try { $accepted=(Get-HillAsset (New-HillReleaseExample $Project)).size -eq 1024 }
    catch {
        if ($Expected -or $_.Exception.Message -notmatch 'Expected a published master|missing a valid Windows package') { throw }
    }
    if ($accepted -ne $Expected) { throw "Unexpected package acceptance result for $Project" }
}
function Test-HillHistoricalAsset([string]$Revision) {
    $body=git -C $PSScriptRoot show ($Revision+':installer/Install-HillCrew.ps1')
    if($LASTEXITCODE){ throw "A full project checkout is required for $Revision." }
    $errors=$null
    $tree=[Management.Automation.Language.Parser]::ParseInput(($body -join "`n"),[ref]$null,[ref]$errors)
    if ($errors.Count) { throw 'Unable to parse the pinned historical installer.' }
    $declarations=$tree.EndBlock.Statements
    $validator=@($declarations | Where-Object { $_ -is [Management.Automation.Language.FunctionDefinitionAst] -and $_.Name -ceq 'Get-HillAsset' })
    $assignment=@($declarations | Where-Object { $_ -is [Management.Automation.Language.AssignmentStatementAst] -and $_.Left.Extent.Text -ceq '$repository' })
    if ($validator.Count -ne 1 -or $assignment.Count -ne 1 -or
        $assignment[0].Right.Extent.Text -cne "'$original'") { throw 'Unexpected historical repository or validator.' }
    $repository=$original
    . ([scriptblock]::Create($validator[0].Extent.Text))
    Confirm-HillAssetCheck $original $true
    Confirm-HillAssetCheck $destination $false
}

foreach ($version in $revisions.Keys | Sort-Object) {
    Test-HillHistoricalAsset $revisions[$version]
    Write-Output "$version accepts the original URL and requires a replacement after the move."
}
. (Join-Path $PSScriptRoot '../installer/Install-HillCrew.ps1')
foreach ($project in $original,$destination) {
    $repository=Resolve-HillRepository @{ id=1512193808; full_name=$project; private=$false }
    Confirm-HillAssetCheck $project $true
    Confirm-HillAssetCheck 'someone-else/hill-crew' $false
    $rejected=$false
    try { $null=Resolve-HillRepository @{ id=1512193809; full_name=$project; private=$false } }
    catch { if ($_.Exception.Message -notmatch 'official public Hill Crew repository') { throw }; $rejected=$true }
    if (!$rejected) { throw 'Name reuse must fail on a different GitHub repository ID.' }
}
Write-Output 'PASS current installer accepts both official names under the same public project ID.'
