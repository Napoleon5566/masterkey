<#
.SYNOPSIS
  建置並把 Masterkey 的 server 模組與 client plugin 安裝到 SPT 開發用安裝（sptRoot 或 sptRootDaily）；或移除。

.DESCRIPTION
  - -Target test   安裝到 MK_SPT_ROOT；-Target daily 安裝到 MK_SPT_ROOT_DAILY。不接受其他路徑。
  - 安裝：server 到 SPT_Runtime\user\mods\Masterkey，client 到 BepInEx\plugins\Masterkey。
    已有其他版本的 dll 時覆寫，config、backups、diag 保留。
  - -Remove：兩個資料夾分別移到 build\removed\<target>-<UTC>\server、client，不刪除，需要時可以放回。
  - -NoBuild：只複製已建置的輸出（供測試）。
  - -ClientOnly：只建置並安裝 client plugin，不碰 server 模組、bundle 與圖示快取。
    server 模組已存在時 exit 2，什麼都不寫入（「腳本遺失」基準啟動必須沒有 server 模組）。
  - -ServerOnly：只建置並安裝 server 模組與 bundle，不建置也不碰 client plugin。
    用於 client 尚未能對目前遊戲版本建置時，單獨驗證 server。client plugin 已存在時 exit 2，什麼都不寫入。
    不能和 -ClientOnly 同時使用。
  - 圖示快取：安裝的 bundle 和已安裝的不同時（或指定 -ResetIconCache），把
    SPT_Runtime\user\sptappdata\live 整個移到 build\icon_cache_backups\<target>-<UTC>\，不刪除。
    遊戲以模板與 slot 計算圖示 key，不看模型，換模型後舊圖示會一直被沿用。
    這份快取在開發用複製內，不和官方版共用。
  - 該複製的遊戲或 server 正在執行時 exit 65，不寫入任何檔案（server 會鎖住模組的 dll）。

  結束碼：0 OK；2 參數或前置錯誤；60 建置失敗；61 複製後 SHA256 不符；64 根目錄有指向其他位置的捷徑或連結；
  65 該複製的遊戲或 server 正在執行。
  相容 Windows PowerShell 5.1：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test -Remove
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('test', 'daily')][string]$Target,
    [switch]$Remove,
    [switch]$NoBuild,
    [switch]$ClientOnly,
    [switch]$ServerOnly,
    [string]$SptRootOverride = $null,
    [string]$OutputDir = $null,
    [string]$ClientOutputDir = $null,
    [string]$BundleDir = $null,
    [string]$RemovedRoot = $null,
    [switch]$ResetIconCache,
    [string]$IconCacheBackupRoot = $null,
    # 只供 fixture 測試：模擬該複製的遊戲或 server 正在執行。
    [switch]$AssumeGameRunning
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent $PSScriptRoot
function Fail([int]$Code, [string]$Message) { Write-Host "[install] FAIL: $Message" -ForegroundColor Red; exit $Code }
function Get-Sha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

if ($ClientOnly -and $ServerOnly) { Fail 2 "-ClientOnly and -ServerOnly cannot be combined" }
$root = $SptRootOverride
if ([string]::IsNullOrEmpty($root)) { $root = if ($Target -eq 'test') { $env:MK_SPT_ROOT } else { $env:MK_SPT_ROOT_DAILY } }
if ([string]::IsNullOrEmpty($root)) { Fail 2 "root for target '$Target' is not set (start the session with dev.cmd)" }
$mods = Join-Path $root 'SPT_Runtime\user\mods'
if (-not (Test-Path -LiteralPath (Join-Path $root 'SPT_Runtime') -PathType Container)) { Fail 2 "$root is not an SPT install" }
$dest = Join-Path $mods 'Masterkey'
$clientDest = Join-Path $root 'BepInEx\plugins\Masterkey'
$clientFiles = @('Masterkey.Client.dll', 'Masterkey.Logic.dll')

# 安裝前確認這不是會把人帶到其他安裝的目錄。移除不受影響。
. (Join-Path $PSScriptRoot 'SptRootLinks.ps1')
if (-not $Remove) {
    $linkProblems = Get-SptRootLinkProblems $root
    if ($linkProblems.Count -gt 0) { Fail 64 ("links pointing elsewhere: " + ($linkProblems -join '; ')) }
}

if ($Remove) {
    $present = @(@(@{ From = $dest; Name = 'server' }, @{ From = $clientDest; Name = 'client' }) | Where-Object { Test-Path -LiteralPath $_.From -PathType Container })
    if ($present.Count -eq 0) { Write-Host "[install] nothing to remove: $dest, $clientDest"; exit 0 }
    if ([string]::IsNullOrEmpty($RemovedRoot)) { $RemovedRoot = Join-Path $RepoRoot 'build\removed' }
    $to = Join-Path $RemovedRoot ("$Target-" + (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Force -Path $to | Out-Null
    foreach ($item in $present) { Move-Item -LiteralPath $item.From -Destination (Join-Path $to $item.Name) }
    Write-Host ("[install] OK removed (" + (($present | ForEach-Object { $_.Name }) -join ', ') + "); moved to $to")
    exit 0
}

# 該複製的遊戲或 server 執行中不安裝，也不移動快取。
$running = @()
if ($AssumeGameRunning) { $running += 'EscapeFromTarkov (assumed)' }
$prefix = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
foreach ($p in @(Get-Process -Name 'EscapeFromTarkov', 'SPT.Server' -ErrorAction SilentlyContinue)) {
    $exe = $null
    try { $exe = $p.Path } catch { $exe = $null }
    if (-not [string]::IsNullOrEmpty($exe) -and $exe.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $running += $p.ProcessName }
}
if ($running.Count -gt 0) { Fail 65 ("running from this install: " + (($running | Select-Object -Unique) -join ', ') + "; close it first") }

if ([string]::IsNullOrEmpty($OutputDir)) { $OutputDir = Join-Path $RepoRoot 'server\Masterkey.Server\bin\Release\net10.0' }
if ([string]::IsNullOrEmpty($ClientOutputDir)) { $ClientOutputDir = Join-Path $RepoRoot 'client\Masterkey.Client\bin\Release\netstandard2.1' }
if (-not $NoBuild) {
    $projects = @('server\Masterkey.Server\Masterkey.Server.csproj', 'client\Masterkey.Client\Masterkey.Client.csproj')
    if ($ClientOnly) { $projects = @('client\Masterkey.Client\Masterkey.Client.csproj') }
    if ($ServerOnly) { $projects = @('server\Masterkey.Server\Masterkey.Server.csproj') }
    foreach ($project in $projects) {
        & dotnet build (Join-Path $RepoRoot $project) -c Release --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { Fail 60 "dotnet build failed: $project" }
    }
}
if ($ClientOnly) {
    if (Test-Path -LiteralPath $dest) { Fail 2 "server mod present: $dest; remove it first (-Remove) or install without -ClientOnly" }
    foreach ($name in $clientFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $ClientOutputDir $name) -PathType Leaf)) { Fail 2 ("client build output missing: " + (Join-Path $ClientOutputDir $name)) }
    }
}
if ($ServerOnly -and (Test-Path -LiteralPath $clientDest)) { Fail 2 "client plugin present: $clientDest; remove it first (-Remove) or install without -ServerOnly" }
if (-not $ClientOnly) {
New-Item -ItemType Directory -Force -Path $dest | Out-Null
# bundle 與 SPT 的 bundles.json。
if ([string]::IsNullOrEmpty($BundleDir)) { $BundleDir = Join-Path $RepoRoot 'build\bundles' }
$manifestFile = Join-Path $BundleDir 'bundle-manifest.json'
if (-not (Test-Path -LiteralPath $manifestFile -PathType Leaf)) { Fail 2 "bundle missing, run tools/unity/build-bundle.ps1: $manifestFile" }
$prefabPath = (Get-Content -LiteralPath $manifestFile -Raw -Encoding UTF8 | ConvertFrom-Json).prefabPath
foreach ($name in 'Masterkey.Server.dll', 'Masterkey.Core.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $OutputDir $name) -PathType Leaf)) { Fail 2 ("build output missing: " + (Join-Path $OutputDir $name)) }
}
if (-not $ServerOnly) {
    foreach ($name in $clientFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $ClientOutputDir $name) -PathType Leaf)) { Fail 2 ("client build output missing: " + (Join-Path $ClientOutputDir $name)) }
    }
}
$bundleFile = Join-Path $dest ('bundles\' + $prefabPath.Replace('/', '\'))
$bundleSource = Join-Path $BundleDir (Split-Path -Leaf $bundleFile)
$bundleChanged = -not (Test-Path -LiteralPath $bundleFile -PathType Leaf)
if (-not $bundleChanged) { $bundleChanged = (Get-Sha256 $bundleSource) -ne (Get-Sha256 $bundleFile) }
$iconCache = Join-Path $root 'SPT_Runtime\user\sptappdata\live'
if (($bundleChanged -or $ResetIconCache) -and (Test-Path -LiteralPath $iconCache -PathType Container)) {
    if ([string]::IsNullOrEmpty($IconCacheBackupRoot)) { $IconCacheBackupRoot = Join-Path $RepoRoot 'build\icon_cache_backups' }
    $cacheTo = Join-Path $IconCacheBackupRoot ("$Target-" + (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Force -Path $IconCacheBackupRoot | Out-Null
    Move-Item -LiteralPath $iconCache -Destination $cacheTo
    Write-Host "[install] icon cache moved to $cacheTo"
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $bundleFile) | Out-Null
Copy-Item -LiteralPath $bundleSource -Destination $bundleFile -Force
Copy-Item -LiteralPath $manifestFile -Destination (Join-Path $dest 'bundles\bundle-manifest.json') -Force
Copy-Item -LiteralPath (Join-Path $BundleDir 'bundles.json') -Destination (Join-Path $dest 'bundles.json') -Force
foreach ($name in 'Masterkey.Server.dll', 'Masterkey.Core.dll') {
    $src = Join-Path $OutputDir $name
    if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { Fail 2 "build output missing: $src" }
    $to = Join-Path $dest $name
    Copy-Item -LiteralPath $src -Destination $to -Force
    if ((Get-Sha256 $src) -ne (Get-Sha256 $to)) { Fail 61 "sha256 mismatch: $to" }
}
}
if ($ServerOnly) { Write-Host "[install] OK installed server only to $dest"; exit 0 }
New-Item -ItemType Directory -Force -Path $clientDest | Out-Null
foreach ($name in $clientFiles) {
    $src = Join-Path $ClientOutputDir $name
    $to = Join-Path $clientDest $name
    Copy-Item -LiteralPath $src -Destination $to -Force
    if ((Get-Sha256 $src) -ne (Get-Sha256 $to)) { Fail 61 "sha256 mismatch: $to" }
}
if ($ClientOnly) { Write-Host "[install] OK installed client only to $clientDest" } else { Write-Host "[install] OK installed to $dest and $clientDest" }
exit 0
