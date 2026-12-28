$ErrorActionPreference = 'Stop'
$neonRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $neonRoot

$runtimeZip = Join-Path $repoRoot 'tmp\dotnet-runtime-8.0.34-win-x64.zip'
if (!(Test-Path -LiteralPath $runtimeZip)) {
    throw "未找到离线运行时压缩包：$runtimeZip。请先在仓库根目录运行 Build.cmd 和 tools\package.ps1 下载缓存，或手动放入 dotnet-runtime-8.0.34-win-x64.zip。"
}

if (!(Test-Path -LiteralPath (Join-Path $neonRoot 'bin\publish\NeonTeam.dll'))) {
    & (Join-Path $neonRoot 'build.ps1')
}

$stageRoot = Join-Path $repoRoot 'artifacts\neon-submit-stage'
$stage = Join-Path $stageRoot 'Neon-Team'
if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
[void][IO.Directory]::CreateDirectory($stage)

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression

[IO.Compression.ZipFile]::ExtractToDirectory($runtimeZip, (Join-Path $stage 'runtime'))

$appDir = Join-Path $stage 'app'
[void][IO.Directory]::CreateDirectory($appDir)
$pubDir = Join-Path $neonRoot 'bin\publish'
Get-ChildItem -LiteralPath $pubDir -Recurse | ForEach-Object {
    if ($_.PSIsContainer -or $_.Extension -eq '.pdb') { return }
    $rel = $_.FullName.Substring($pubDir.Length + 1)
    $dst = Join-Path $appDir $rel
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst))
    Copy-Item -LiteralPath $_.FullName -Destination $dst -Force
}

$botsDir = Join-Path $stage 'bots'
[void][IO.Directory]::CreateDirectory((Join-Path $botsDir 'Neon'))
Copy-Item -LiteralPath (Join-Path $neonRoot 'bots\Neon\Neon.json') -Destination (Join-Path $botsDir 'Neon\Neon.json') -Force

foreach ($name in @('Neon-A', 'Neon-B', 'Neon-C')) {
    $dir = Join-Path $botsDir $name
    [void][IO.Directory]::CreateDirectory($dir)
    Copy-Item -LiteralPath (Join-Path $neonRoot "bots\$name\$name.json") -Destination (Join-Path $dir "$name.json") -Force
    $cmd = @(
        '@echo off'
        'setlocal'
        'set "ABC_PRACTICE_POSITION="'
        'set "DOTNET_ROOT=%~dp0..\..\runtime"'
        'set "DOTNET_GCHeapHardLimit=4000000"'
        'set "DOTNET_EnableDiagnostics=0"'
        "`"%DOTNET_ROOT%\dotnet.exe`" `"%~dp0..\..\app\NeonTeam.dll`" $name full"
        'exit /b %ERRORLEVEL%'
    ) -join "`r`n"
    Set-Content -LiteralPath (Join-Path $dir "$name.cmd") -Value ($cmd + "`r`n") -NoNewline -Encoding ASCII
}

$srcDir = Join-Path $stage 'source'
[void][IO.Directory]::CreateDirectory($srcDir)
Copy-Item -LiteralPath (Join-Path $neonRoot 'Program.cs') -Destination (Join-Path $srcDir 'Program.cs') -Force
Copy-Item -LiteralPath (Join-Path $neonRoot 'NeonTeam.csproj') -Destination (Join-Path $srcDir 'NeonTeam.csproj') -Force

$repDir = Join-Path $stage 'report'
[void][IO.Directory]::CreateDirectory($repDir)
foreach ($f in @('ablation.csv', 'vs_abc_same.csv', 'vs_abc_holdout.csv', 'vs_rivals.csv', 'vs_all_final.csv')) {
    $src = Join-Path $neonRoot "logs\$f"
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $repDir $f) -Force
    }
}

$readme = @"
Neon 战队 · Robocode Tank Royale 1.6.0 离线提交包 (Windows x64)
================================================================

一、如何在裁判机 / Tank Royale GUI 中运行（完全离线，无需安装 .NET 8）
1. 完整解压本压缩包到本地任意目录（保持 bots、app、runtime 相对位置不变）。
2. 打开 Robocode Tank Royale 1.6.0 GUI。
3. 进入 Config -> Bot Root Directories，添加解压后的 Neon-Team\bots 目录。
4. 开始 3V3 对战，选择 Neon 整队（自动包含 Neon-A、Neon-B、Neon-C）点击 Boot 即可。

二、目录说明
- bots\      Tank Royale 识别目录（Neon、Neon-A、Neon-B、Neon-C）
- app\       已发布的 NeonTeam.dll 及离线依赖
- runtime\   内置 .NET 8.0.34 Windows x64 运行时（请勿删除）
- source\    核心源码（Program.cs、NeonTeam.csproj）
- report\    单变量消融与换边实测 CSV 日志
"@
Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Value $readme -Encoding UTF8

$outDir = Join-Path $repoRoot 'artifacts'
[void][IO.Directory]::CreateDirectory($outDir)
$zipPath = Join-Path $outDir 'Neon-3V3-Submit-Win64.zip'
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create, [Text.Encoding]::UTF8)
try {
    $baseLen = $stageRoot.Length + 1
    foreach ($f in Get-ChildItem -LiteralPath $stage -File -Recurse -Force) {
        $entry = $f.FullName.Substring($baseLen).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally {
    $zip.Dispose()
}

Remove-Item -LiteralPath $stageRoot -Recurse -Force
$sizeMB = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
Write-Host "PACKAGED OK: $zipPath ($sizeMB MB)"
