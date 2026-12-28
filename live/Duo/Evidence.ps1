# Ordered contract for one two-process trial. A second log has to reciprocate
# process IDs, packet counts, pose counts and the actual frame transcripts.
param([switch]$WithBlockedExit)
$duoSteps = [ordered]@{
    linked=12; exit=20; direct=28; occupied=36; board=52; travel=64; dismount=79
    carry=87; cancel=95; walk=137; clip=150; idle=158; 'direct-pull'=166
    pull=180; cutoff=190; reconcile=214; inhibit=230; resume=242; stop=249
    payout=262; detach=276; home=284; reboard=308; silence=418; rejoin=466
    'fresh-seat'=490
}
if ($WithBlockedExit) {
    $optional=[ordered]@{
        'doors-open'=495; 'opposite-door'=501; curbs=509
        's1-short'=517; 's1-cancel'=523; 's1-held'=543; 's1-landed'=558
        's0-short'=566; 's0-cancel'=572; 's0-held'=592; 's0-landed'=607
        cleanup=607; 'curbs-clean'=607
    }
    foreach ($key in $optional.Keys) { $duoSteps[$key]=$optional[$key] }
} else { $duoSteps['cleanup']=490 }
$duoChecks = [ordered]@{'duo-loaded'=''; 'duo-plugin'=''; 'duo-linked'=''}
foreach ($number in 1,2) {
    foreach ($check in $duoSteps.Keys) {
        $duoChecks["d$number-$check"] = 'tick=' + (($number-1)*$duoSteps.cleanup + $duoSteps[$check])
    }
}
$duoChecks['duo-traffic']=''
$duoChecks['duo-transcript']=''
$duoChecks['duo-complete']='both-drivers'

function Read-DuoDetail([string]$Role,[string]$Check,[string]$Value,[hashtable]$Data) {
    if ($WithBlockedExit -and $Check -cmatch '^d([12])-s([01])-landed$') {
        $driver=[int]$Matches[1]
        $seat=[int]$Matches[2]
        $player=if ($seat) {3-$driver} else {$driver}
        $side=if ($seat) {2366} else {-2366}
        if ($Value -cnotmatch '\Atick=([1-9][0-9]{0,4}) player=([12]) seq=([1-9][0-9]{0,9}) x=(-?[0-9]{1,4}) y=(-?[0-9]{1,3}) z=([0-9]{1,3})\z' -or
            "tick=$($Matches[1])" -cne $duoChecks[$Check] -or [int]$Matches[2] -ne $player -or
            [long]$Matches[3] -gt [uint32]::MaxValue -or [math]::Abs([int]$Matches[4]-$side) -gt 20 -or
            [math]::Abs([int]$Matches[5]) -gt 20 -or [math]::Abs([int]$Matches[6]-258) -gt 20) {throw 'landing'}
        $Data[$Check]=$Value
        return
    }
    switch ($Check) {
        'duo-loaded' {
            $player=if ($Role -ceq 'host') { 1 } else { 2 }
            if ($Value -cne "player=$player") { throw 'role' }
        }
        'duo-plugin' {
            if ($Value -cnotmatch '\A[A-F0-9]{64}\z') { throw 'dll' }
            $Data.Plugin=$Value
        }
        'duo-linked' {
            if ($Value -cnotmatch '\A([a-f0-9]{32}) ([a-f0-9]{32})\z' -or
                $Matches[1] -ceq $Matches[2]) { throw 'identity' }
            $Data.Local=$Matches[1]
            $Data.Peer=$Matches[2]
        }
        'duo-traffic' {
            if ($Value -cnotmatch '\A[1-9][0-9]{0,5}( [1-9][0-9]{0,5}){5}\z') { throw 'counts' }
            $steps,$sent,$received,$sentPoses,$receivedPoses,$dropped=[int[]]$Value.Split(' ')
            if ($steps -ne 2*$duoSteps.cleanup -or $sentPoses -ge $sent -or $receivedPoses -ge $received -or
                $sent+$dropped -gt $steps*128 -or $received -gt $steps*128) { throw 'counts' }
            $Data.Sent=$sent
            $Data.Received=$received
            $Data.SentPoses=$sentPoses
            $Data.ReceivedPoses=$receivedPoses
            $Data.Dropped=$dropped
        }
        'duo-transcript' {
            if ($Value -cnotmatch '\A([A-F0-9]{64}) ([A-F0-9]{64})\z' -or
                $Matches[1] -ceq $Matches[2]) { throw 'transcript' }
            $Data.Outgoing=$Matches[1]
            $Data.Incoming=$Matches[2]
        }
        default {
            if (!$duoChecks.Contains($Check) -or $Value -cne $duoChecks[$Check]) { throw 'checkpoint' }
        }
    }
}

function Compare-DuoTrial($Left,$Right) {
    if ($Left.Plugin -cne $Right.Plugin) { return 'plugin-mismatch' }
    if ($Left.Peer -cne $Right.Local -or $Left.Local -cne $Right.Peer) { return 'peer-mismatch' }
    if ($Left.Sent -ne $Right.Received -or $Left.Received -ne $Right.Sent -or
        $Left.SentPoses -ne $Right.ReceivedPoses -or $Left.ReceivedPoses -ne $Right.SentPoses) { return 'traffic-mismatch' }
    if ($Left.Outgoing -cne $Right.Incoming -or $Left.Incoming -cne $Right.Outgoing) { return 'transcript-mismatch' }
    if ($WithBlockedExit) {
        foreach ($check in 'd1-s1-landed','d1-s0-landed','d2-s1-landed','d2-s0-landed') {
            if (!$Left[$check] -or $Left[$check] -cne $Right[$check]) { return 'exit-mismatch' }
        }
    }
    return ''
}
