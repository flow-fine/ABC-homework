$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$base = (Get-Location).Path
$cache = Join-Path $base 'tmp'
[void][IO.Directory]::CreateDirectory($cache)
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_HOME = Join-Path $cache 'home'
$env:NUGET_PACKAGES = Join-Path $cache 'packages'
$env:DOTNET_ROOT = Join-Path $cache 'sdk'
if (!$env:APPDATA) { $env:APPDATA = [Environment]::GetFolderPath('ApplicationData') }
if (!$env:LOCALAPPDATA) { $env:LOCALAPPDATA = [Environment]::GetFolderPath('LocalApplicationData') }
if (!$env:ProgramData) { $env:ProgramData = 'C:\ProgramData' }
function FileDigest($path, $algorithm) {
    # Keep archive verification available in minimal Windows PowerShell environments.
    $hash = switch ($algorithm) {
        'SHA256' { [Security.Cryptography.SHA256]::Create() }
        'SHA512' { [Security.Cryptography.SHA512]::Create() }
        default { throw "Unsupported checksum: $algorithm" }
    }
    try {
        $file = [IO.File]::OpenRead($path)
        try { return [BitConverter]::ToString($hash.ComputeHash($file)).Replace('-', '') }
        finally { $file.Dispose() }
    } finally { $hash.Dispose() }
}
function Fetch($url, $dest, $sha, $algorithm) {
    if ((Test-Path -LiteralPath $dest) -and (FileDigest $dest $algorithm) -eq $sha) { return }
    Write-Host ('Downloading ' + [IO.Path]::GetFileName($dest))
    & curl.exe -fL --retry 3 --connect-timeout 20 -o "$dest.partial" $url
    if ($LASTEXITCODE -ne 0) { throw "Download failed: $url" }
    if ((FileDigest "$dest.partial" $algorithm) -ne $sha) { throw "Hash mismatch: $url" }
    Copy-Item -LiteralPath "$dest.partial" -Destination $dest -Force
    Remove-Item -LiteralPath "$dest.partial"
}
function Extract($zip, $to) {
    [void][IO.Directory]::CreateDirectory($to)
    & tar.exe -xf $zip -C $to
    if ($LASTEXITCODE -ne 0) { throw "Cannot unpack $zip" }
}
$dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) {
    Fetch 'https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.428/dotnet-sdk-8.0.428-win-x64.zip' "$cache\net8.zip" 'cce1dc5cfb2c5b73ddd9d3658f6009deb85be3a58dbec44a6dfe3910bb32b044ad2fc6bb28c77aded70c73270a204d207fe790dcb82ffca6c7b42c1335b51c21' SHA512
    Extract "$cache\net8.zip" $env:DOTNET_ROOT
}
if (!(Test-Path "$cache\jre\*\bin\java.exe")) {
    Fetch 'https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.21.1%2B2/OpenJDK17U-jre_x64_windows_hotspot_17.0.21.1_2.zip' "$cache\jdk17.zip" '739d8f2fd286dc2736d55cc8c9260980baefd275ad48cda242335bb0f08e0795' SHA256
    Extract "$cache\jdk17.zip" "$cache\jre"
}
Fetch 'https://github.com/robocode-dev/tank-royale/releases/download/v1.6.0/robocode-tankroyale-server-1.6.0.jar' "$cache\server.jar" '715f5f409de93c1aa93d57e865795220b6f0070d3ca2dc835eb82e03a7e4283a' SHA256
foreach ($name in @('Pilot','Arena','Rivals')) {
    & $dotnet restore "src/$name" --locked-mode --configfile NuGet.Config -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw "Restore failed: $name" }
    & $dotnet publish "src/$name" -c Release --no-restore -o "artifacts/$name" -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $name" }
}
Write-Host 'Ready: double-click Start.cmd'
