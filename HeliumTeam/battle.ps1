param(
    [ValidateSet('balance', 'neon', 'vanguard', 'brawler', 'strafer', 'sniper', 'comet', 'kite', 'orca')]
    [string]$Opponent = 'balance',
    [string]$Map = '1000x800',
    [string]$Seeds = '6001,6002'
)

$ErrorActionPreference = 'Stop'
$heliumRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $heliumRoot
$env:REPO_ROOT = $repoRoot

$dotnet = Join-Path $repoRoot 'tmp\sdk\dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

$arena = Join-Path $heliumRoot 'bin\HeliumArena\HeliumArena.dll'
$he = Join-Path $heliumRoot 'bin\publish\Helium.dll'
$spar = Join-Path $heliumRoot 'bin\SparBots\SparBots.dll'
if (!(Test-Path -LiteralPath $arena) -or !(Test-Path -LiteralPath $he) -or !(Test-Path -LiteralPath $spar)) {
    & (Join-Path $heliumRoot 'build.ps1')
}

$csv = Join-Path $heliumRoot 'logs\custom_battle.csv'
if (Test-Path -LiteralPath $csv) { Remove-Item -LiteralPath $csv -Force }

switch ($Opponent) {
    'balance' {
        $oppDll = Join-Path $repoRoot 'artifacts\Pilot\Pilot.dll'
        $oppName = 'ABC'; $oppArg = 'balance'
    }
    'neon' {
        $oppDll = Join-Path $repoRoot 'NeonTeam\bin\publish\NeonTeam.dll'
        if (!(Test-Path -LiteralPath $oppDll)) { & (Join-Path $repoRoot 'NeonTeam\build.ps1') }
        $oppName = 'Neon'; $oppArg = 'full'
    }
    { $_ -in @('comet', 'kite', 'orca') } {
        $oppDll = Join-Path $repoRoot 'artifacts\Rivals\Rivals.dll'
        $oppName = 'Rival'; $oppArg = $Opponent
    }
    default {
        $oppDll = $spar
        $oppName = if ($Opponent -eq 'vanguard') { 'Vanguard' } else { 'Spar' }
        $oppArg = $Opponent
    }
}

if (!(Test-Path -LiteralPath $oppDll)) {
    throw "未找到对手程序：$oppDll。请先在仓库根目录运行 Build.cmd。"
}

Write-Host "=== [$Map] Helium(v3) vs $oppName($oppArg) ==="
& $dotnet $arena $Map $he Helium v3 $oppDll $oppName $oppArg $csv $Seeds
if ($LASTEXITCODE -ne 0) { throw "Match failed against $Opponent" }
Write-Host "Done. CSV saved to: $csv"
