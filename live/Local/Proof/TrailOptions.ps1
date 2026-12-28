#Requires -Version 7.2
# Validate before preparing a game copy, and without opening any windows.
function Assert-TrailFinishOptions([Collections.IDictionary]$Options,[bool]$SourceCheckout) {
    $other=@($Options.Keys | Where-Object {
        $_ -cnotin 'Controls','Trial','Driver','Trail','TrailDrive','TrailFinish','TrailCrawl','Verbose','ErrorAction'
    })
    if (!$SourceCheckout -or !$Options.Controls -or !$Options.Trail -or !$Options.TrailDrive -or
        !$Options.TrailFinish -or $Options.Trial -cne 'Cabin' -or $other.Count -or
        ($Options.ContainsKey('Driver') -and $Options.Driver -cnotin 'Host','Guest')) {
        throw 'Use -Controls -Trial Cabin -Trail -TrailDrive -TrailFinish in a private checkout. Add -TrailCrawl only for the supervised slow route.'
    }
}
