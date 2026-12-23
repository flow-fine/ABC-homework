# After Build.cmd: powershell -NoProfile -ExecutionPolicy Bypass -File tools\compare.ps1
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:ABC_NO_BROWSER = '1'
$rows = @()
$out = Join-Path $PWD ('artifacts\compare-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.csv')
foreach ($seed in @(101..108) + @(211..218)) {
    $opp = if ($seed -le 104) { 'spar' } elseif ($seed -in 211..214) { 'nearest' } else { 'rush' }
    $modes = if (($seed % 2 -eq 0) -xor ($seed -ge 211)) { 'focus','nearest' } else { 'nearest','focus' }
    $opening = $null
    foreach ($mode in $modes) {
        & .\Start.cmd $mode $opp $seed --batch
        if ($LASTEXITCODE -ne 0) { throw "Battle failed: $seed $mode" }
        $r = Get-Content -LiteralPath 'artifacts\last.json' -Raw -Encoding UTF8 | ConvertFrom-Json
        $p = ConvertTo-Json -InputObject $r.positions -Depth 4 -Compress
        if ($r.seed -ne $seed -or $r.mode -ne $mode -or $r.spar -ne $opp -or ($opening -and $opening -ne $p)) { throw 'Unexpected pairing' }
        $opening = $p
        $row = [pscustomobject]@{seed=$seed;mode=$mode;opponent=$opp;ABC=$r.us;Rival=$r.other;turns=$r.turns;skips=$r.skips;radios=$r.radios;A_MiB=$r.peaks[0];B_MiB=$r.peaks[1];C_MiB=$r.peaks[2];positions=$p}
        $row | Export-Csv -LiteralPath $out -NoTypeInformation -Append -Encoding UTF8
        $rows += $row
    }
}
$rows | Group-Object mode | ForEach-Object {
    [pscustomobject]@{ Mode=$_.Name; Games=$_.Count; Wins=@($_.Group | Where-Object { $_.ABC -gt $_.Rival }).Count; Average=($_.Group | Measure-Object ABC -Average).Average }
} | Format-Table
Write-Host "Saved $out"
