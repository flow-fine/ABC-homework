param(
    [ValidateSet('balance', 'comet', 'kite', 'orca', 'rush', 'all')]
    [string]$Opponent = 'balance',
    [string]$Seeds = '2001,2002,2003,2004,2005,2006,2007,2008'
)

$ErrorActionPreference = 'Stop'
$neonRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $neonRoot
$env:REPO_ROOT = $repoRoot

$dotnet = Join-Path $repoRoot 'tmp\sdk\dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

$arena = Join-Path $neonRoot 'DuelArena\bin\publish\DuelArena.dll'
$neon = Join-Path $neonRoot 'bin\publish\NeonTeam.dll'
if (!(Test-Path -LiteralPath $arena) -or !(Test-Path -LiteralPath $neon)) {
    & (Join-Path $neonRoot 'build.ps1')
}

$pilot = Join-Path $repoRoot 'artifacts\Pilot\Pilot.dll'
$rivals = Join-Path $repoRoot 'artifacts\Rivals\Rivals.dll'
if (!(Test-Path -LiteralPath $pilot) -or !(Test-Path -LiteralPath $rivals)) {
    throw '请先在仓库根目录运行 Build.cmd 以生成本地裁判和对手程序。'
}

$csv = Join-Path $neonRoot 'logs\custom_battle.csv'
if (Test-Path -LiteralPath $csv) { Remove-Item -LiteralPath $csv -Force }

$targets = if ($Opponent -eq 'all') { @('balance', 'comet', 'kite', 'orca', 'rush') } else { @($Opponent) }
foreach ($t in $targets) {
    $dll = if ($t -in @('comet', 'kite', 'orca')) { $rivals } else { $pilot }
    $name = if ($t -eq 'balance') { 'ABC' } elseif ($t -eq 'rush') { 'Rush' } else { 'Rival' }
    Write-Host "=== Neon(full) vs $name($t) ==="
    & $dotnet $arena $neon Neon full $dll $name $t $csv $Seeds
    if ($LASTEXITCODE -ne 0) { throw "Match failed against $t" }
}
Write-Host "Done. CSV saved to: $csv"
