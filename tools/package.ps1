# Run Build.cmd on the development machine first. The resulting team needs no SDK.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$root = $PWD.Path
$env:DOTNET_ROOT = Join-Path $root 'tmp\sdk'
$env:DOTNET_CLI_HOME = Join-Path $root 'tmp\home'
$env:NUGET_PACKAGES = Join-Path $root 'tmp\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { throw 'Run Build.cmd first.' }
$version = '8.0.34'
$archive = "dotnet-runtime-$version-win-x64.zip"
$runtime = Join-Path $root "tmp\$archive"
$sha = 'd86d165a29dcdb71df23dd150a3fc5db6386fa55da5cb18c0c22889a0dab5071a3a2d852572e6cebfecf12b489870ac76243ae35665a746ed5b1011e7c68979d'
$stage = Join-Path $root ('tmp\submit-' + [guid]::NewGuid().ToString('N'))
$team = Join-Path $stage 'ABC-Team'
[void][IO.Directory]::CreateDirectory($team)
function Digest([string]$file) {
    $algo = [Security.Cryptography.SHA512]::Create()
    $s = [IO.File]::OpenRead($file)
    try { [BitConverter]::ToString($algo.ComputeHash($s)).Replace('-', '') }
    finally { $s.Dispose(); $algo.Dispose() }
}
if (!(Test-Path -LiteralPath $runtime)) {
    $download = Join-Path $stage $archive
    & curl.exe -fL --retry 3 --connect-timeout 20 -o $download "https://builds.dotnet.microsoft.com/dotnet/Runtime/$version/$archive"
    if ($LASTEXITCODE -or (Digest $download) -ne $sha) { throw 'Runtime download or checksum failed.' }
    Copy-Item -LiteralPath $download -Destination $runtime
}
if ((Digest $runtime) -ne $sha) { throw "Bad runtime checksum: $runtime" }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
[IO.Compression.ZipFile]::ExtractToDirectory($runtime, (Join-Path $team 'tmp\runtime'))
$pilot = Join-Path $team 'artifacts\Pilot'
& $dotnet restore src/Pilot --locked-mode --configfile NuGet.Config -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Pilot restore failed.' }
& $dotnet publish src/Pilot -c Release --no-restore -o $pilot -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Pilot publish failed.' }
function Include([string]$src, [string]$dest) {
    $file = Join-Path $team $dest
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    Copy-Item -LiteralPath $src -Destination $file
}
$members = (Get-Content -LiteralPath 'bots\ABC\ABC.json' -Raw -Encoding UTF8 | ConvertFrom-Json).teamMembers
if (($members -join ',') -ne 'ABC-A,ABC-B,ABC-C') { throw 'Unexpected roster.' }
Include 'bots\ABC\ABC.json' 'bots\ABC\ABC.json'
foreach ($name in $members) {
    $base = "bots\$name\$name"
    if (!(Get-Content -LiteralPath "$base.cmd" -Raw).Contains("$name balance")) { throw "Wrong entry: $name" }
    Include "$base.json" "$base.json"
    Include "$base.cmd" "$base.cmd"
}
foreach ($f in 'Pilot.cs','Pilot.csproj','packages.lock.json') { Include "src\Pilot\$f" "source\Pilot\$f" }
Include 'tools\submission\README.txt' 'README.txt'
foreach ($f in 'Apache-2.0.txt','NOTICE.txt') { Include "tools\submission\$f" "licenses\$f" }
$seen = @{}
foreach ($d in (Get-Content 'src\Pilot\packages.lock.json' -Raw -Encoding UTF8 | ConvertFrom-Json).dependencies.'net8.0'.PSObject.Properties) {
    $notice = Join-Path $env:NUGET_PACKAGES ($d.Name.ToLowerInvariant() + '\' + $d.Value.resolved + '\THIRD-PARTY-NOTICES.TXT')
    if (Test-Path -LiteralPath $notice) {
        $hash = Digest $notice
        if (!$seen.ContainsKey($hash)) {
            $seen[$hash] = $true
            Include $notice ('licenses\third-party-' + $seen.Count + '.txt')
        }
    }
}
foreach ($f in 'ABC-3V3-实验报告.pdf','对照赛.csv','错峰变向.csv','稳分对照.csv','新开局挑战.csv') { Include "docs\$f" "report\$f" }
foreach ($f in 'artifacts\Pilot\Pilot.dll','artifacts\Pilot\api.dll','tmp\runtime\dotnet.exe',"tmp\runtime\shared\Microsoft.NETCore.App\$version\coreclr.dll") {
    if (!(Test-Path -LiteralPath (Join-Path $team $f))) { throw "Missing: $f" }
}
$zipFile = Join-Path $stage 'team.zip'
$zip = [IO.Compression.ZipFile]::Open($zipFile,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
try {
    foreach ($f in Get-ChildItem -LiteralPath $team -File -Recurse -Force) {
        if ($f.Extension -eq '.pdb') { continue }
        $entry = $f.FullName.Substring($stage.Length+1).Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$f.FullName,$entry,[IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $zip.Dispose() }
[void][IO.Directory]::CreateDirectory((Join-Path $root 'artifacts'))
$dest = Join-Path $root 'artifacts\ABC-3V3-Submit-Win64.zip'
Copy-Item -LiteralPath $zipFile -Destination $dest -Force
Write-Host "Team archive: $dest"
