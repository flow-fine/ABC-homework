# Build.cmd first. The full default set has eight openings x two sides x two opponents.
param([ValidateRange(1,100)][int]$Openings = 8, [ValidateSet('nearest','focus','weave','bank','limit','balance')][string]$Mode = 'nearest', [int]$FirstSeed = 301, [switch]$KiteCheck, [switch]$Stability, [switch]$ScoreCheck, [switch]$SetA, [switch]$ChallengeCheck)
$ErrorActionPreference = 'Stop'
if ($SetA -and !$ScoreCheck) { throw 'Use -SetA with -ScoreCheck.' }
$custom = $PSBoundParameters.ContainsKey('Mode') -or $PSBoundParameters.ContainsKey('FirstSeed') -or $PSBoundParameters.ContainsKey('Openings')
if ($ChallengeCheck -and ($Stability -or $ScoreCheck -or $KiteCheck -or $custom)) {
    throw 'Use -ChallengeCheck by itself for the fixed Comet and Kite schedule.'
}
if (($Stability -or $ScoreCheck) -and (($Stability -and $ScoreCheck) -or $KiteCheck -or $custom)) {
    throw 'Select one fixed schedule (-Stability or -ScoreCheck) without custom match options.'
}
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:ABC_NO_BROWSER = '1'
$out = New-Item -Type Directory -Path ('artifacts\challenge-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$csv = Join-Path $out.FullName 'scores.csv'
$rows = @()
Write-Host "Match files: $out"
# In a normal run rotate opponents, in a paired test rotate ABC strategies.
$schedule = if ($ChallengeCheck) {
    foreach ($seed in 6101..6132) { [pscustomobject]@{ seed=$seed } }
} elseif ($ScoreCheck) {
    foreach ($set in @(
        @{ rival='kite'; seeds=3101..3116 }, @{ rival='weave'; seeds=3201..3212 },
        @{ rival='orca'; seeds=3301..3304 }, @{ rival='rush'; seeds=3401..3404 },
        @{ rival='nearest'; seeds=3501..3504 }, @{ rival='spar'; seeds=3601..3604 }
    )) {
        foreach ($seed in $set.seeds) {
            $opening = if ($SetA) { $seed - 1000 } else { $seed }
            [pscustomobject]@{ seed=$opening; rival=$set.rival }
        }
    }
} elseif ($Stability) {
    foreach ($set in @(
        @{ rival='kite'; seeds=501..512 }, @{ rival='orca'; seeds=601..604 },
        @{ rival='rush'; seeds=701..704 }, @{ rival='nearest'; seeds=801..804 },
        @{ rival='spar'; seeds=901..904 }
    )) {
        foreach ($seed in $set.seeds) { [pscustomobject]@{ seed=$seed; rival=$set.rival } }
    }
} else {
    for ($i = 0; $i -lt $Openings; $i++) {
        [pscustomobject]@{ seed=($FirstSeed + $i); rival='kite' }
    }
}
$paired = $KiteCheck -or $Stability -or $ScoreCheck
$i = 0
foreach ($match in $schedule) {
    $seed = $match.seed
    $base = $null
    $variants = if ($ChallengeCheck) { 'comet','kite' }
        elseif ($ScoreCheck) { 'weave','bank','limit','balance' }
        elseif ($Stability) { 'nearest','weave' }
        elseif ($KiteCheck) { 'nearest','focus' }
        else { 'orca','kite' }
    if ($i++ % 2) { [array]::Reverse($variants) }
    foreach ($variant in $variants) {
        $opp = if ($paired) { $match.rival } else { $variant }
        $strategy = if ($ChallengeCheck) { 'balance' } elseif ($paired) { $variant } else { $Mode }
        foreach ($side in @('normal','swap')) {
            $swap = $side -eq 'swap'
            $options = @($strategy,$opp,$seed)
            if ($swap) { $options += '--swap' }
            & .\Start.cmd @options
            if ($LASTEXITCODE -ne 0) { throw "Match failed: $options" }
            $r = Get-Content -LiteralPath 'artifacts\last.json' -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($r.seed -ne $seed -or $r.mode -ne $strategy -or $r.spar -ne $opp -or $r.swap -ne $swap -or $r.peaks.Count -ne 6) { throw 'Unexpected match' }
            # Normalize the two trios before comparing all variants and sides at this seed.
            $poses = $r.positions
            if ($swap) { $poses = $poses[3,4,5,0,1,2] }
            $key = ConvertTo-Json -InputObject $poses -Depth 4 -Compress
            if ($base -and $base -ne $key) { throw "Opening mismatch: $options" }
            $base = $key
            $prefix = Join-Path $out.FullName "$variant-$seed-$side"
            Copy-Item -LiteralPath 'artifacts\last.json' -Destination "$prefix.json"
            Copy-Item -LiteralPath 'artifacts\replay.html' -Destination "$prefix.html"
            $a = $r.results | Where-Object name -eq 'ABC'
            $b = $r.results | Where-Object name -eq 'Rival'
            $row = [pscustomobject]@{
                seed=$seed; side=$side; mode=$strategy; opponent=$opp; ABC=$r.us; Rival=$r.other; turns=$r.turns
                ABC_bullet=$a.bulletDamage; Rival_bullet=$b.bulletDamage; ABC_survival=$a.survival; Rival_survival=$b.survival
                ABC_skips=$r.skips; Rival_skips=$r.rivalSkips; ABC_radios=$r.radios; Rival_radios=$r.rivalRadios
                A_MiB=$r.peaks[0]; B_MiB=$r.peaks[1]; C_MiB=$r.peaks[2]
                Rival_A_MiB=$r.peaks[3]; Rival_B_MiB=$r.peaks[4]; Rival_C_MiB=$r.peaks[5]
                positions=(ConvertTo-Json -InputObject $r.positions -Depth 4 -Compress)
            }
            $row | Export-Csv -LiteralPath $csv -NoTypeInformation -Append -Encoding UTF8
            $rows += $row
        }
    }
}
$group = if ($Stability -or $ScoreCheck) { 'opponent','mode' } elseif ($paired) { 'mode' } else { 'opponent' }
$groups = @($rows | Group-Object $group)
if ($ScoreCheck) { $groups += @($rows | Group-Object mode) }
$groups | ForEach-Object {
    $tail = $_.Group | Sort-Object ABC | Select-Object -First ([math]::Ceiling($_.Count / 5))
    [pscustomobject]@{
        Variant=$_.Name; Games=$_.Count
        ABCWins=@($_.Group | Where-Object { $_.ABC -gt $_.Rival }).Count
        Low20=[math]::Round(($tail | Measure-Object ABC -Average).Average, 1, [MidpointRounding]::AwayFromZero)
        Under300=@($_.Group | Where-Object { $_.ABC -lt 300 }).Count
        BigLosses=@($_.Group | Where-Object { ($_.Rival - $_.ABC) -ge 300 }).Count
        Ties=@($_.Group | Where-Object { $_.ABC -eq $_.Rival }).Count
        ABCScore=($_.Group | Measure-Object ABC -Sum).Sum
        RivalScore=($_.Group | Measure-Object Rival -Sum).Sum
    }
} | Format-Table -AutoSize | Out-String -Width 180
Write-Host "Results: $csv"
