$ErrorActionPreference = 'Stop'
$neonRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $neonRoot

$sdkDotnet = Join-Path $repoRoot 'tmp\sdk\dotnet.exe'
if (Test-Path -LiteralPath $sdkDotnet) {
    $env:DOTNET_ROOT = Join-Path $repoRoot 'tmp\sdk'
    $env:DOTNET_CLI_HOME = Join-Path $repoRoot 'tmp\home'
    $env:NUGET_PACKAGES = Join-Path $repoRoot 'tmp\packages'
    $dotnet = $sdkDotnet
} else {
    $dotnet = 'dotnet'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

Write-Host '[1/2] Restore & Publish NeonTeam...'
& $dotnet restore (Join-Path $neonRoot 'NeonTeam.csproj') --configfile (Join-Path $neonRoot 'NuGet.Config') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'NeonTeam restore failed' }
& $dotnet publish (Join-Path $neonRoot 'NeonTeam.csproj') -c Release --no-restore -o (Join-Path $neonRoot 'bin\publish') -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'NeonTeam publish failed' }

Write-Host '[2/2] Build DuelArena...'
& $dotnet build (Join-Path $neonRoot 'DuelArena\DuelArena.csproj') -c Release -o (Join-Path $neonRoot 'DuelArena\bin\publish') -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'DuelArena build failed' }

Write-Host 'Build OK.'
