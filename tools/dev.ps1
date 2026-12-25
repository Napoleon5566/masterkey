<#
.SYNOPSIS
  開發環境入口：設定「只在本程序有效」的環境變數，然後執行指定動作。

.DESCRIPTION
  - 路徑設定讀自 repo 根目錄的 local.settings.json（不提交；範本為 local.settings.example.json）。
  - 環境變數只設定在本程序及其子程序，不寫入系統設定。
  - uv 的 Python 與快取放在 repo 內的 .uv\，虛擬環境放在 .venv\，.NET 套件放在 .nuget\；刪掉 repo 即全部移除。
  - 相容 Windows PowerShell 5.1（Windows 內建），不需要 PowerShell 7。

  用法（在 repo 根目錄）：
    dev.cmd               開一個已設定好環境的 PowerShell（同 dev.cmd shell）
    dev.cmd setup         建立 .venv（Python 3.13、bpy、pytest）並還原 .NET 本機工具
    dev.cmd test          執行 Blender 管線測試（其餘參數轉交給 pytest）
    dev.cmd check         只驗證設定並印出將使用的環境
    dev.cmd run <命令>    在設定好的環境中執行任意命令，例如：dev.cmd run dotnet test server/Masterkey.sln

  結束碼：0 成功；2 設定錯誤；3 缺少工具；4 setup 失敗；其他 = 子程序的結束碼。
#>
# No param() block on purpose: an advanced script would bind short flags such as -p / -v / -d
# to PowerShell's own common parameters (-PipelineVariable, -Verbose, -Debug) and never pass
# them on. Parsing $args by hand keeps every argument intact for pytest / run.
$Modes = @('setup', 'test', 'shell', 'check', 'run')
$Mode = 'shell'
$Rest = @($args)
if ($Rest.Count -gt 0 -and ($Modes -contains [string]$Rest[0])) {
    $Mode = ([string]$Rest[0]).ToLowerInvariant()
    $Rest = @($Rest | Select-Object -Skip 1)
}

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent $PSScriptRoot
$SettingsPath = Join-Path $RepoRoot 'local.settings.json'
$ExamplePath = Join-Path $RepoRoot 'local.settings.example.json'
$PythonVersion = '3.13'
$Requirements = Join-Path $RepoRoot 'blender\requirements-dev.txt'

function Write-Fail([string]$Message, [int]$Code) {
    Write-Host "[dev] $Message" -ForegroundColor Red
    exit $Code
}

function Get-Setting($Obj, [string]$Name, [bool]$Required) {
    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -eq $prop -or [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
        if ($Required) { Write-Fail "local.settings.json: '$Name' is required" 2 }
        return $null
    }
    return [Environment]::ExpandEnvironmentVariables([string]$prop.Value)
}

function Assert-Path([string]$Name, [string]$Path, [string]$Type) {
    # [string] parameters turn $null into '', so test for empty, not $null.
    if ([string]::IsNullOrEmpty($Path)) { return }
    if (-not (Test-Path -LiteralPath $Path -PathType $Type)) {
        Write-Fail "local.settings.json: '$Name' not found: $Path" 2
    }
}

function Assert-Command([string]$Name, [string]$Hint) {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        Write-Fail "'$Name' not found on PATH. $Hint" 3
    }
}

# ---------------------------------------------------------------- settings
if (-not (Test-Path -LiteralPath $SettingsPath -PathType Leaf)) {
    Write-Fail "local.settings.json not found. Copy local.settings.example.json to local.settings.json and fill in your paths." 2
}
try {
    $settings = Get-Content -LiteralPath $SettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
} catch {
    Write-Fail "local.settings.json is not valid JSON: $($_.Exception.Message)" 2
}

$sptRoot        = Get-Setting $settings 'sptRoot' $true
$blenderExe     = Get-Setting $settings 'blenderExe' $false   # 只有建置模型時需要
$unityExe       = Get-Setting $settings 'unityExe' $false
$assetRipperDir = Get-Setting $settings 'assetRipperDir' $false
$sptRootDaily   = Get-Setting $settings 'sptRootDaily' $false

Assert-Path 'sptRoot' $sptRoot 'Container'
Assert-Path 'blenderExe' $blenderExe 'Leaf'
Assert-Path 'unityExe' $unityExe 'Leaf'
Assert-Path 'assetRipperDir' $assetRipperDir 'Container'
Assert-Path 'sptRootDaily' $sptRootDaily 'Container'

# ---------------------------------------------------------------- session-only environment
$env:MK_REPO_ROOT = $RepoRoot
$env:MK_SPT_ROOT = $sptRoot
if (-not [string]::IsNullOrEmpty($blenderExe))     { $env:MK_BLENDER_EXE = $blenderExe }
if (-not [string]::IsNullOrEmpty($unityExe))       { $env:MK_UNITY_EXE = $unityExe }
if (-not [string]::IsNullOrEmpty($assetRipperDir)) { $env:MK_ASSETRIPPER_DIR = $assetRipperDir }
if (-not [string]::IsNullOrEmpty($sptRootDaily))   { $env:MK_SPT_ROOT_DAILY = $sptRootDaily }

$uvHome = Join-Path $RepoRoot '.uv'
$env:UV_CACHE_DIR = Join-Path $uvHome 'cache'
$env:UV_PYTHON_INSTALL_DIR = Join-Path $uvHome 'python'
$env:UV_PYTHON_PREFERENCE = 'only-managed'

# .NET：套件快取放在 repo 內 .nuget\packages（dotnet tool restore 也用這裡），關閉遙測與首次執行訊息。
$env:NUGET_PACKAGES = Join-Path $RepoRoot '.nuget\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$venv = Join-Path $RepoRoot '.venv'
$venvPython = Join-Path $venv 'Scripts\python.exe'

Write-Host "[dev] repo      $RepoRoot"
Write-Host "[dev] spt       $sptRoot"
if ([string]::IsNullOrEmpty($blenderExe)) { Write-Host "[dev] blender   (not set; needed only to build the model)" }
else { Write-Host "[dev] blender   $blenderExe" }

# ---------------------------------------------------------------- actions
switch ($Mode) {
    'check' {
        Write-Host "[dev] unity     $(if ($unityExe) { $unityExe } else { '(not set)' })"
        Write-Host "[dev] venv      $venv  exists=$(Test-Path -LiteralPath $venvPython)"
        Write-Host "[dev] settings OK"
        exit 0
    }
    'setup' {
        Assert-Command 'uv' 'Install uv first: https://docs.astral.sh/uv/'
        if (-not (Test-Path -LiteralPath $Requirements -PathType Leaf)) { Write-Fail "missing $Requirements" 4 }
        if (-not (Test-Path -LiteralPath $venvPython -PathType Leaf)) {
            & uv venv $venv --python $PythonVersion
            if ($LASTEXITCODE -ne 0) { Write-Fail "uv venv failed ($LASTEXITCODE)" 4 }
        }
        & uv pip install --python $venvPython -r $Requirements
        if ($LASTEXITCODE -ne 0) { Write-Fail "uv pip install failed ($LASTEXITCODE)" 4 }
        & $venvPython -c "import bpy, pytest; print('[dev] bpy', bpy.app.version_string, '| pytest', pytest.__version__)"
        if ($LASTEXITCODE -ne 0) { Write-Fail "venv verification failed ($LASTEXITCODE)" 4 }
        Assert-Command 'dotnet' 'Install the .NET SDK first.'
        Push-Location $RepoRoot
        try { & dotnet tool restore; $code = $LASTEXITCODE } finally { Pop-Location }
        if ($code -ne 0) { Write-Fail "dotnet tool restore failed ($code)" 4 }
        Write-Host "[dev] setup OK"
        exit 0
    }
    'test' {
        if (-not (Test-Path -LiteralPath $venvPython -PathType Leaf)) { Write-Fail "no .venv yet - run: dev.cmd setup" 4 }
        Push-Location (Join-Path $RepoRoot 'blender')
        try { & $venvPython -m pytest @Rest; $code = $LASTEXITCODE } finally { Pop-Location }
        exit $code
    }
    'shell' {
        Write-Host "[dev] nested PowerShell with the session environment; type 'exit' to leave."
        & powershell.exe -NoLogo -NoExit -NoProfile
        exit $LASTEXITCODE
    }
    'run' {
        if ($Rest.Count -eq 0) { Write-Fail "usage: dev.cmd run <command> [args...]" 2 }
        $command = [string]$Rest[0]
        $commandArgs = @($Rest | Select-Object -Skip 1)
        Push-Location $RepoRoot
        try { & $command @commandArgs; $code = $LASTEXITCODE } finally { Pop-Location }
        exit $code
    }
}
