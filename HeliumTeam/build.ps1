$ErrorActionPreference = 'Stop'
$heliumRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $heliumRoot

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
$cfg = Join-Path $heliumRoot 'NuGet.Config'

Write-Host '[1/3] Restore & Publish Helium...'
& $dotnet restore (Join-Path $heliumRoot 'src\Helium\Helium.csproj') --configfile $cfg -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Helium restore failed' }
& $dotnet publish (Join-Path $heliumRoot 'src\Helium\Helium.csproj') -c Release --no-restore -o (Join-Path $heliumRoot 'bin\publish') -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Helium publish failed' }

Write-Host '[2/3] Restore & Publish SparBots...'
& $dotnet restore (Join-Path $heliumRoot 'sparring\SparBots\SparBots.csproj') --configfile $cfg -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'SparBots restore failed' }
& $dotnet publish (Join-Path $heliumRoot 'sparring\SparBots\SparBots.csproj') -c Release --no-restore -o (Join-Path $heliumRoot 'bin\SparBots') -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'SparBots publish failed' }

Write-Host '[3/3] Build HeliumArena...'
& $dotnet build (Join-Path $heliumRoot 'tools\HeliumArena\HeliumArena.csproj') -c Release -o (Join-Path $heliumRoot 'bin\HeliumArena') -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'HeliumArena build failed' }

Write-Host 'Helium build OK.'
