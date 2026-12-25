<#
.SYNOPSIS
  本機一鍵建置：測試、Blender、Unity、.NET、檢查、打包。任一步失敗就停止，輸出步驟名稱與 log 路徑。

.DESCRIPTION
  依序：
    1. pytest（Blender 管線）
    2. Blender 建置（build_report.json 的 status 必須為 ok，警告逐條列出）
    3. Unity 建置（tools/unity/build-bundle.ps1）與 Unity 自測（SelfTest，RESULT 0）
    4. dotnet test server
    5. dotnet test client/Masterkey.Logic.Tests
    6. dotnet build -c Release（server、client）
    7. 工具測試、check_repo_hygiene、check_privacy（git 內容與歷史不得含個人資訊）
    8. 打包（tools/package_release.py，含 check_release、check_privacy）
  -SkipAssets：略過第 1～3 步，用 build\bundles 現有的 bundle（只改程式或文件時）。
  第 2、3 步啟動 Blender、Unity 前檢查程序：有路徑不在 MK_SPT_ROOT、MK_SPT_ROOT_DAILY 的遊戲或 BattlEye 程序就停止。
  log：build\logs\build-all\<步驟>.log。
  結束碼：0 OK；2 環境未設定；3 官方版遊戲執行中；10+n 第 n 步失敗。
  相容 Windows PowerShell 5.1：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1 [-SkipAssets]
#>
param([switch]$SkipAssets)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent $PSScriptRoot
[Console]::OutputEncoding = [Text.Encoding]::UTF8   # dotnet、python、Blender 輸出 UTF-8；預設以系統碼頁解讀會變亂碼
$Python = Join-Path $RepoRoot '.venv\Scripts\python.exe'
$Logs = Join-Path $RepoRoot 'build\logs\build-all'
New-Item -ItemType Directory -Force -Path $Logs | Out-Null

function Fail([int]$Code, [string]$Message) { Write-Host "[build-all] FAIL: $Message" -ForegroundColor Red; exit $Code }

function Step([int]$Number, [string]$Name, [scriptblock]$Body) {
    $log = Join-Path $Logs ("{0}-{1}.log" -f $Number, $Name)
    Write-Host ("[build-all] {0}. {1}" -f $Number, $Name)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'   # 外部程式寫到 stderr 不算失敗，只看結束碼
    $global:LASTEXITCODE = 0
    try { & $Body *>&1 | Out-File -FilePath $log -Encoding utf8 } catch { $_ | Out-File -FilePath $log -Append -Encoding utf8; $global:LASTEXITCODE = 1 }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $previous
    if ($code -ne 0) { Fail (10 + $Number) ("step {0} '{1}' failed (exit {2}); log: {3}" -f $Number, $Name, $code, $log) }
}

function Assert-NoOfficialGame {
    $allowed = @($env:MK_SPT_ROOT, $env:MK_SPT_ROOT_DAILY) | Where-Object { -not [string]::IsNullOrEmpty($_) } | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') + '\' }
    $found = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match 'EscapeFromTarkov|BattlEye|BEService' } | Where-Object {
        $path = $null
        try { $path = $_.Path } catch { }
        if ([string]::IsNullOrEmpty($path)) { return $true }   # 讀不到路徑時保守視為官方版
        -not ($allowed | Where-Object { $path.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })
    }
    if ($found) { Fail 3 ("a game or BattlEye process outside the dev copies is running: " + (($found | ForEach-Object { $_.ProcessName }) -join ', ')) }
}

if ([string]::IsNullOrEmpty($env:MK_REPO_ROOT)) { Fail 2 'MK_REPO_ROOT is not set; start the session with dev.cmd' }
if (-not (Test-Path -LiteralPath $Python -PathType Leaf)) { Fail 2 "missing $Python; run dev.cmd setup" }
Set-Location $RepoRoot

if (-not $SkipAssets) {
    Step 1 'pytest-blender' { Push-Location (Join-Path $RepoRoot 'blender'); try { & $Python -m pytest -q } finally { Pop-Location } }

    Assert-NoOfficialGame
    Step 2 'blender' {
        if ([string]::IsNullOrEmpty($env:MK_BLENDER_EXE)) { throw 'MK_BLENDER_EXE is not set' }
        & $env:MK_BLENDER_EXE -b -P blender/build_masterkey.py -- --config blender/config/masterkey_build.json --save-blend assets_src/built/masterkey.blend
        if ($LASTEXITCODE -ne 0) { return }
        $report = Get-Content -LiteralPath (Join-Path $RepoRoot 'assets_src\built\build_report.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($w in @($report.warnings)) { if ($w) { Write-Output "[build-all] blender warning: $w" } }
        if ($report.status -ne 'ok') { Write-Output "[build-all] build_report status: $($report.status)"; $global:LASTEXITCODE = 1 }
    }
    $blenderLog = Join-Path $Logs '2-blender.log'
    Select-String -LiteralPath $blenderLog -Pattern '^\[build-all\] blender warning' | ForEach-Object { Write-Host $_.Line -ForegroundColor Yellow }

    Assert-NoOfficialGame
    Step 3 'unity' {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $RepoRoot 'tools\unity\build-bundle.ps1')
        if ($LASTEXITCODE -ne 0) { return }
        $selfLog = Join-Path $RepoRoot 'build\logs\unity-selftest.log'
        $p = Start-Process -FilePath $env:MK_UNITY_EXE -ArgumentList '-batchmode', '-nographics', '-quit', '-projectPath', (Join-Path $RepoRoot 'unity\MasterkeyAssets'), '-executeMethod', 'Masterkey.Build.SelfTest.Run', '-logFile', $selfLog -Wait -PassThru -NoNewWindow
        Select-String -LiteralPath $selfLog -Pattern '\[MK-TEST\]' | ForEach-Object { Write-Output $_.Line }
        $global:LASTEXITCODE = $p.ExitCode
    }
}
else {
    Write-Host '[build-all] -SkipAssets: steps 1-3 skipped, using build\bundles as it is'
}

Step 4 'test-server' { & dotnet test (Join-Path $RepoRoot 'server\Masterkey.sln') --nologo }
Step 5 'test-client-logic' { & dotnet test (Join-Path $RepoRoot 'client\Masterkey.Logic.Tests') --nologo }
Step 6 'build-release' {
    & dotnet build (Join-Path $RepoRoot 'server\Masterkey.Server') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { return }
    & dotnet build (Join-Path $RepoRoot 'client\Masterkey.Client') -c Release --nologo
}
Step 7 'checks' {
    & $Python -m pytest -q tools/ci/tests tools/anim
    if ($LASTEXITCODE -ne 0) { return }
    & $Python tools/ci/check_repo_hygiene.py
    if ($LASTEXITCODE -ne 0) { return }
    & $Python tools/ci/check_privacy.py
}
Step 8 'package' { & $Python tools/package_release.py }
Get-Content -LiteralPath (Join-Path $Logs '8-package.log') | Where-Object { $_ -match '^\[package\]' } | ForEach-Object { Write-Host $_ }
Write-Host '[build-all] OK' -ForegroundColor Green
exit 0
