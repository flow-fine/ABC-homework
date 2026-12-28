$ErrorActionPreference = 'Stop'
$heliumRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $heliumRoot

$runtimeZip = Join-Path $repoRoot 'tmp\dotnet-runtime-8.0.34-win-x64.zip'
if (!(Test-Path -LiteralPath $runtimeZip)) {
    throw "未找到离线运行时压缩包：$runtimeZip。请先在仓库根目录运行 Build.cmd 和 tools\package.ps1 下载缓存。"
}

if (!(Test-Path -LiteralPath (Join-Path $heliumRoot 'bin\publish\Helium.dll'))) {
    & (Join-Path $heliumRoot 'build.ps1')
}

$stageRoot = Join-Path $repoRoot 'artifacts\helium-submit-stage'
$stage = Join-Path $stageRoot 'Helium-Team'
if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
[void][IO.Directory]::CreateDirectory($stage)

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression

[IO.Compression.ZipFile]::ExtractToDirectory($runtimeZip, (Join-Path $stage 'runtime'))

$appDir = Join-Path $stage 'app'
[void][IO.Directory]::CreateDirectory($appDir)
$pubDir = Join-Path $heliumRoot 'bin\publish'
Get-ChildItem -LiteralPath $pubDir -Recurse | ForEach-Object {
    if ($_.PSIsContainer -or $_.Extension -eq '.pdb') { return }
    $rel = $_.FullName.Substring($pubDir.Length + 1)
    $dst = Join-Path $appDir $rel
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst))
    Copy-Item -LiteralPath $_.FullName -Destination $dst -Force
}

$botsDir = Join-Path $stage 'bots'
[void][IO.Directory]::CreateDirectory((Join-Path $botsDir 'Helium'))
Copy-Item -LiteralPath (Join-Path $heliumRoot 'bots\Helium\Helium.json') -Destination (Join-Path $botsDir 'Helium\Helium.json') -Force

foreach ($name in @('Helium-A', 'Helium-B', 'Helium-C')) {
    $dir = Join-Path $botsDir $name
    [void][IO.Directory]::CreateDirectory($dir)
    Copy-Item -LiteralPath (Join-Path $heliumRoot "bots\$name\$name.json") -Destination (Join-Path $dir "$name.json") -Force
    $cmd = @(
        '@echo off'
        'setlocal'
        'set "HELIUM_START_POS="'
        'set "DOTNET_ROOT=%~dp0..\..\runtime"'
        'set "DOTNET_GCHeapHardLimit=4000000"'
        'set "DOTNET_EnableDiagnostics=0"'
        "`"%DOTNET_ROOT%\dotnet.exe`" `"%~dp0..\..\app\Helium.dll`" $name"
        'exit /b %ERRORLEVEL%'
    ) -join "`r`n"
    Set-Content -LiteralPath (Join-Path $dir "$name.cmd") -Value ($cmd + "`r`n") -NoNewline -Encoding ASCII
}

$srcDir = Join-Path $stage 'source'
[void][IO.Directory]::CreateDirectory($srcDir)
Copy-Item -LiteralPath (Join-Path $heliumRoot 'src\Helium\Program.cs') -Destination (Join-Path $srcDir 'Program.cs') -Force
Copy-Item -LiteralPath (Join-Path $heliumRoot 'src\Helium\Helium.csproj') -Destination (Join-Path $srcDir 'Helium.csproj') -Force

$logDir = Join-Path $stage 'logs'
[void][IO.Directory]::CreateDirectory($logDir)
Get-ChildItem -LiteralPath (Join-Path $heliumRoot 'logs') -Filter '*.csv' | ForEach-Object {
    if ($_.Name -eq 'custom_battle.csv') { return }
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $logDir $_.Name) -Force
}

$readme = @"
Helium 3V3 正式参赛包 (Robocode Tank Royale 1.6.0 / Windows x64 离线版)
========================================================================

1. 离线启动方式（无需安装 .NET 8 SDK/Runtime，无需联网）
   - 完整解压本压缩包至本地可读目录，保持 bots、app、runtime 相对位置不变；
   - 打开 Robocode Tank Royale 1.6.0 GUI；
   - 在 Config -> Bot Root Directories 中添加解压后的 Helium-Team\bots 目录；
   - 选择 Helium 整队（自动包含 Helium-A、Helium-B、Helium-C）点击 Boot 即可参赛。

2. 目录说明
   - bots\      Tank Royale 正式识别目录（仅含 Helium 整队与 A/B/C，不含陪练）
   - app\       已编译发布的 Helium.dll 及离线依赖
   - runtime\   内置 .NET 8.0.34 Windows x64 运行时（请勿删除）
   - source\    核心源码（Program.cs、Helium.csproj）
   - logs\      三张地图（800x600 / 1000x800 / 1200x900）实测 CSV 记录
"@
Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Value $readme -Encoding UTF8

$outDir = Join-Path $repoRoot 'artifacts'
[void][IO.Directory]::CreateDirectory($outDir)
$zipPath = Join-Path $outDir 'Helium-3V3-Submit-Win64.zip'
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create, [Text.Encoding]::UTF8)
try {
    $baseLen = $stageRoot.Length + 1
    foreach ($f in Get-ChildItem -LiteralPath $stage -File -Recurse -Force) {
        $entry = $f.FullName.Substring($baseLen).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $zip.Dispose() }

Remove-Item -LiteralPath $stageRoot -Recurse -Force
$sizeMB = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
Write-Host "HELIUM_PACKAGED_OK: $zipPath ($sizeMB MB)"
