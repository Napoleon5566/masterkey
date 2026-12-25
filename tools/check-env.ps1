<#
.SYNOPSIS
  環境檢查與版本基線。

.DESCRIPTION
  每項輸出一行，前綴固定為 [OK] / [FAIL] / [MISSING] / [WARN] / [DIFF]。

  兩種模式：
  - 檢查模式（預設）：不寫入任何檔案。把目前環境與 baseline 比對（版本、SHA256、工具版本），
    每個差異輸出一行 [DIFF]。baseline 不存在時提示加 -WriteBaseline 並 exit 2。
  - 寫入模式（-WriteBaseline）：全部通過時寫入 baseline，只更新 check-env 負責的欄位
    （$OwnedFields），其他工具寫入的區塊（例如 assetRipper）原樣保留。
    任何失敗都不寫。

  結束碼（多項同時發生時取最小者）：
    0  全部 OK（檢查模式：與 baseline 無差異；寫入模式：已寫 baseline）
    2  參數誤用：-SkipTools 搭配正式 baseline 路徑；baseline 不存在且未加 -WriteBaseline；baseline 無法解析
       （皆在檢查環境之前結束，不寫入任何檔案）
    10 MK_SPT_ROOT 未設定或不是 SPT 安裝
    11 client build 不是 48982，或 SPT 版本不是 5.0.0
    12 缺少工具
    13 測試安裝不乾淨
    14 檢查模式：目前環境與 baseline 不符
    15 寫入模式：.venv Python 不存在或寫入程式失敗，baseline 未寫入

  只能在由 dev.cmd 啟動的工作階段中執行（環境變數由 dev.cmd 設定）。
  相容 Windows PowerShell 5.1。

.PARAMETER ClientBuildOverride
  僅供測試：以指定值取代從 exe 讀到的 client build。

.PARAMETER ToolManifestDir
  執行 `dotnet tool run ilspycmd` 的目錄，預設 repo 根目錄（.config/dotnet-tools.json）。
  僅供測試：指向含「isRoot、沒有工具」manifest 的目錄，模擬 ilspycmd 缺失
  （dotnet 會往上層找 manifest，只放空目錄在 repo 內仍會找到 repo 的 manifest）。

.PARAMETER SkipTools
  僅供測試（tools/tests/Test-CheckEnv.ps1）：略過工具檢查，只驗證 SPT 安裝相關項目。
  不得用於產生正式 baseline：搭配預設的 build/baseline.json 時直接 exit 2。

.PARAMETER BaselinePath
  baseline 路徑（檢查模式讀取、寫入模式寫入），預設 <repo>/build/baseline.json。舊名 -BaselineOut 仍可用。

.PARAMETER WriteBaseline
  寫入模式。只有明確加上才會寫 baseline。
#>
param(
    [int]$ClientBuildOverride = 0,
    [string]$ToolManifestDir = $null,
    [switch]$SkipTools,
    [Alias('BaselineOut')]
    [string]$BaselinePath = $null,
    [switch]$WriteBaseline
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$ExpectedClientBuild = 48982
$SupportedSptVersion = '5.0.0'   # 只支援 SPT 5.0.0
$MinDotnetMajor = 8          # 接受 8 以上並記錄
$RequiredPython = '3.13'
$MinBlender = [version]'5.1'
# 本專案自己的模組名稱；其他名稱出現在測試安裝即視為不乾淨
$AllowedPlugins  = @('sptushonka', 'Masterkey')
$AllowedPatchers = @('sptushonka-prepatch.dll')
$AllowedMods     = @('Masterkey')

$RepoRoot = Split-Path -Parent $PSScriptRoot
$DefaultBaseline = [IO.Path]::GetFullPath((Join-Path $RepoRoot 'build\baseline.json'))
$venvPy = Join-Path $RepoRoot '.venv\Scripts\python.exe'   # 檢查 Python 版本，也用來寫 baseline
if ([string]::IsNullOrEmpty($BaselinePath)) { $BaselinePath = $DefaultBaseline }
$BaselinePath = [IO.Path]::GetFullPath($BaselinePath)
# -SkipTools 沒有工具版本，不得寫入或比對正式 baseline：由程式強制，在讀取任何檔案之前拒絕。
if ($SkipTools -and [string]::Equals($BaselinePath, $DefaultBaseline, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Host "[FAIL] -SkipTools: refusing to write the official baseline ($DefaultBaseline); pass -BaselinePath <test path>" -ForegroundColor Red
    exit 2
}
# check-env 只負責這些欄位；其他欄位屬於其他工具（每個工具只寫自己的區塊）。
$OwnedFields = @('schemaVersion', 'createdUtc', 'sptRoot', 'sptVersion', 'clientBuild', 'clientVersionRaw',
                 'unityVersion', 'assemblyCSharpSha256', 'itemsJsonPath', 'itemsJsonSha256', 'tools')
# 檢查模式比對的欄位（schemaVersion、createdUtc 不比對；tools 另外逐項比對）。
$ComparedFields = @('sptRoot', 'sptVersion', 'clientBuild', 'clientVersionRaw', 'unityVersion',
                    'assemblyCSharpSha256', 'itemsJsonPath', 'itemsJsonSha256')
$existing = $null
if (Test-Path -LiteralPath $BaselinePath -PathType Leaf) {
    try { $existing = Get-Content -LiteralPath $BaselinePath -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { Write-Host "[FAIL] baseline: cannot parse $BaselinePath ($($_.Exception.Message))" -ForegroundColor Red; exit 2 }
    if ($null -eq $existing) { Write-Host "[FAIL] baseline: $BaselinePath is empty" -ForegroundColor Red; exit 2 }
} elseif (-not $WriteBaseline) {
    Write-Host "[FAIL] baseline: $BaselinePath not found; run with -WriteBaseline to create it" -ForegroundColor Red
    exit 2
}
if ([string]::IsNullOrEmpty($ToolManifestDir)) { $ToolManifestDir = $RepoRoot }

$script:ExitCode = 0
function Set-Exit([int]$Code) {
    if ($script:ExitCode -eq 0 -or $Code -lt $script:ExitCode) { $script:ExitCode = $Code }
}
function Ok([string]$Item, [string]$Value)   { Write-Host "[OK] ${Item}: $Value" }
function Fail([string]$Item, [string]$Value, [int]$Code) { Write-Host "[FAIL] ${Item}: $Value" -ForegroundColor Red; Set-Exit $Code }
function Missing([string]$Item, [string]$Hint) { Write-Host "[MISSING] ${Item}: $Hint" -ForegroundColor Yellow; Set-Exit 12 }
function Warn([string]$Item, [string]$Value) { Write-Host "[WARN] ${Item}: $Value" -ForegroundColor Yellow }

function Get-Sha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

# Runs a native command and returns its first stdout line, or $null if it fails.
function Get-FirstLine([string]$Exe, [string[]]$Arguments) {
    try {
        $out = & $Exe @Arguments 2>$null
        if ($LASTEXITCODE -ne 0 -or $null -eq $out) { return $null }
        return ([string](@($out)[0])).Trim()
    } catch { return $null }
}

$tools = [ordered]@{}

# ---------------------------------------------------------------- MK_SPT_ROOT (exit 10 stops early)
$sptRoot = $env:MK_SPT_ROOT
if ([string]::IsNullOrWhiteSpace($sptRoot)) {
    Fail 'MK_SPT_ROOT' 'not set' 10
    exit $script:ExitCode
}
$clientExe = Join-Path $sptRoot 'EscapeFromTarkov.exe'
$serverExe = Join-Path $sptRoot 'SPT_Runtime\SPT.Server.exe'
if (-not (Test-Path -LiteralPath $clientExe -PathType Leaf) -or -not (Test-Path -LiteralPath $serverExe -PathType Leaf)) {
    Fail 'MK_SPT_ROOT' "$sptRoot not an SPT install" 10
    exit $script:ExitCode
}
Ok 'MK_SPT_ROOT' $sptRoot

# 兩份開發用複製的根目錄不得有指向其他位置的捷徑或連結
. (Join-Path $PSScriptRoot 'SptRootLinks.ps1')
foreach ($linkRoot in @($sptRoot, $env:MK_SPT_ROOT_DAILY)) {
    if ([string]::IsNullOrWhiteSpace($linkRoot) -or -not (Test-Path -LiteralPath $linkRoot -PathType Container)) { continue }
    $linkProblems = Get-SptRootLinkProblems $linkRoot
    if ($linkProblems.Count -eq 0) { Ok 'root links' "$linkRoot has none pointing elsewhere" }
    else { foreach ($p in $linkProblems) { Fail 'root links' $p 16 } }
}

# ---------------------------------------------------------------- tools
if ($SkipTools) {
    Write-Host "[WARN] tools: skipped (-SkipTools, test only)"
} else {
Ok 'powershell' $PSVersionTable.PSVersion.ToString()
$tools['powershell'] = $PSVersionTable.PSVersion.ToString()

$gitV = $null
if (Get-Command git -ErrorAction SilentlyContinue) { $gitV = Get-FirstLine 'git' @('--version') }
if ($gitV) { $v = $gitV -replace '^git version\s+', ''; Ok 'git' $v; $tools['git'] = $v }
else { Missing 'git' "install Git for Windows (https://git-scm.com/download/win)" }

$sdkV = $null
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    $sdks = @(& dotnet --list-sdks 2>$null) | ForEach-Object { ([string]$_ -split '\s+')[0] } |
        Where-Object { $_ -match '^\d+\.' }
    $ok = @($sdks | Where-Object { [int](($_ -split '\.')[0]) -ge $MinDotnetMajor })
    if ($ok.Count -gt 0) { $sdkV = ($ok | Sort-Object { [version](($_ -split '-')[0]) } | Select-Object -Last 1) }
}
if ($sdkV) { Ok 'dotnet sdk' $sdkV; $tools['dotnet'] = $sdkV }
else { Missing 'dotnet sdk' "install .NET SDK $MinDotnetMajor or later (https://dotnet.microsoft.com/download)" }

$venvPy = Join-Path $RepoRoot '.venv\Scripts\python.exe'
$pyV = $null
if (Test-Path -LiteralPath $venvPy -PathType Leaf) { $pyV = Get-FirstLine $venvPy @('--version') }
if ($pyV -and ($pyV -replace '^Python\s+', '') -like "$RequiredPython.*") { $v = $pyV -replace '^Python\s+', ''; Ok 'python (.venv)' $v; $tools['python'] = $v }
elseif ($pyV) { Missing 'python (.venv)' "found $pyV, need $RequiredPython; delete .venv and run 'dev.cmd setup'" }
else { Missing 'python (.venv)' "run 'dev.cmd setup'" }

$uvV = $null
if (Get-Command uv -ErrorAction SilentlyContinue) { $uvV = Get-FirstLine 'uv' @('--version') }
if ($uvV) { $v = ($uvV -split '\s+')[1]; Ok 'uv' $v; $tools['uv'] = $v }
else { Missing 'uv' "install with 'winget install astral-sh.uv'" }

# ilspycmd 是 repo 內的 local tool（.config/dotnet-tools.json），套件在 NUGET_PACKAGES=<repo>\.nuget\packages。
# 刻意不 fallback 到 PATH 上的全域 ilspycmd：電腦上剛好有全域版本時不得誤判為通過。
$ilV = $null
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    Push-Location -LiteralPath $ToolManifestDir
    try { $ilV = Get-FirstLine 'dotnet' @('tool', 'run', 'ilspycmd', '--', '--version') } finally { Pop-Location }
}
if ($ilV) { $v = $ilV -replace '^ilspycmd:\s*', ''; Ok 'ilspycmd' $v; $tools['ilspycmd'] = $v }
else { Missing 'ilspycmd' "restore with 'dotnet tool restore' (repo root, in a dev.cmd session)" }

# Blender：只有建置模型時需要；沒設定時只提醒，設定了卻找不到才算缺少。
$blExe = $env:MK_BLENDER_EXE
if ([string]::IsNullOrWhiteSpace($blExe)) {
    Warn 'blender' "not set (required only to build the model; set 'blenderExe' in local.settings.json to Blender $MinBlender+)"
} elseif (-not (Test-Path -LiteralPath $blExe -PathType Leaf)) {
    Missing 'blender' "MK_BLENDER_EXE not found: $blExe"
} else {
    $blLine = Get-FirstLine $blExe @('--factory-startup', '--version')
    $blV = $null
    if ($blLine -match 'Blender\s+(\d+\.\d+(\.\d+)?)') { $blV = $Matches[1] }
    if ($null -eq $blV) { Missing 'blender' "could not read version from $blExe" }
    elseif ([version]$blV -lt $MinBlender) { Missing 'blender' "found $blV, need $MinBlender+" }
    else { Ok 'blender' $blV; $tools['blender'] = $blV }
}
}  # end if (-not $SkipTools)

# ---------------------------------------------------------------- client / SPT / Unity versions
$clientInfo = (Get-Item -LiteralPath $clientExe).VersionInfo
$clientRaw = [string]$clientInfo.FileVersion
$clientBuild = 0
if ($clientRaw -match '(\d+)\s*$') { $clientBuild = [int]$Matches[1] }
if ($ClientBuildOverride -ne 0) { $clientBuild = $ClientBuildOverride }   # tests only
if ($clientBuild -eq $ExpectedClientBuild) { Ok 'client build' "$clientBuild ($clientRaw)" }
else { Fail 'client build' "$clientBuild (expected $ExpectedClientBuild)" 11 }

$sptRaw = [string](Get-Item -LiteralPath $serverExe).VersionInfo.ProductVersion
$sptVersion = $null
if ($sptRaw -match '^(\d+\.\d+\.\d+)') { $sptVersion = $Matches[1] }
if ($sptVersion -and $sptVersion -eq $SupportedSptVersion) { Ok 'spt version' $sptVersion }
elseif ($sptVersion) { Fail 'spt version' "$sptVersion (expected $SupportedSptVersion)" 11 }
else { Fail 'spt version' "cannot parse '$sptRaw' from SPT.Server.exe" 10 }

$unityPlayer = Join-Path $sptRoot 'UnityPlayer.dll'
$unityVersion = $null
if (Test-Path -LiteralPath $unityPlayer -PathType Leaf) {
    $uRaw = [string](Get-Item -LiteralPath $unityPlayer).VersionInfo.ProductVersion
    if ($uRaw -match '^(\d+\.\d+\.\d+[abfp]\d+)') { $unityVersion = $Matches[1] }
}
if ($unityVersion) { Ok 'unity version (client)' $unityVersion }
else { Fail 'unity version (client)' "cannot read UnityPlayer.dll ProductVersion in $sptRoot" 10 }

# Unity editor: needed for the bundle build; recorded when present.
$unityExe = $env:MK_UNITY_EXE
if ([string]::IsNullOrWhiteSpace($unityExe)) {
    Warn 'unity editor' 'not set (required for the bundle build; set unityExe in local.settings.json)'
} elseif (-not (Test-Path -LiteralPath $unityExe -PathType Leaf)) {
    Missing 'unity editor' "MK_UNITY_EXE not found: $unityExe"
} else {
    $ueV = [string](Get-Item -LiteralPath $unityExe).VersionInfo.ProductVersion
    $tools['unityEditor'] = $ueV
    if ($unityVersion -and $ueV -like "$unityVersion*") { Ok 'unity editor' $ueV }
    else { Warn 'unity editor' "$ueV does not match client $unityVersion (must match for the bundle build)" }
}

$arDir = $env:MK_ASSETRIPPER_DIR
if ([string]::IsNullOrWhiteSpace($arDir)) { Warn 'assetripper' 'not set (needed for asset extraction; set assetRipperDir in local.settings.json)' }
else { Ok 'assetripper' $arDir; $tools['assetRipperDir'] = $arDir }

# ---------------------------------------------------------------- hashes
# 遊戲是 IL2CPP：client 外掛編譯參考的是 BepInEx 第一次啟動遊戲時產生的 interop 組件。
$asmPath = Join-Path $sptRoot 'BepInEx\interop\Assembly-CSharp.dll'
$asmSha = $null
if (Test-Path -LiteralPath $asmPath -PathType Leaf) { $asmSha = Get-Sha256 $asmPath; Ok 'Assembly-CSharp.dll sha256' $asmSha }
else { Fail 'Assembly-CSharp.dll' "not found: $asmPath (start the game once so BepInEx generates the interop assemblies)" 10 }

$itemsPath = Join-Path $sptRoot 'SPT_Runtime\SPT_Data\database\templates\items.json'
$itemsSha = $null
if (Test-Path -LiteralPath $itemsPath -PathType Leaf) { $itemsSha = Get-Sha256 $itemsPath; Ok 'items.json' "$itemsPath ($itemsSha)" }
else { Fail 'items.json' "not found: $itemsPath" 10 }

# ---------------------------------------------------------------- clean install
$foreign = New-Object System.Collections.Generic.List[string]
$checks = @(
    @{ Dir = 'BepInEx\plugins';        Allowed = $AllowedPlugins },
    @{ Dir = 'BepInEx\patchers';       Allowed = $AllowedPatchers },
    @{ Dir = 'SPT_Runtime\user\mods';  Allowed = $AllowedMods }
)
foreach ($c in $checks) {
    $dir = Join-Path $sptRoot $c.Dir
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
    foreach ($e in @(Get-ChildItem -LiteralPath $dir -Force)) {
        if ($c.Allowed -notcontains $e.Name) { $foreign.Add("$($c.Dir)\$($e.Name)") }
    }
}
if ($foreign.Count -eq 0) { Ok 'test install clean' 'no foreign mods' }
else { Warn 'test install not clean' ($foreign -join ', '); Set-Exit 13 }

# ---------------------------------------------------------------- baseline
$current = [ordered]@{
    schemaVersion        = 1
    createdUtc           = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    sptRoot              = $sptRoot
    sptVersion           = $sptVersion
    clientBuild          = $clientBuild
    clientVersionRaw     = $clientRaw
    unityVersion         = $unityVersion
    assemblyCSharpSha256 = $asmSha
    itemsJsonPath        = $itemsPath
    itemsJsonSha256      = $itemsSha
    tools                = $tools
}

function Get-Field($Obj, [string]$Name) {
    if ($null -eq $Obj) { return $null }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return $p.Value
}
function Format-Value($v) { if ($null -eq $v) { return '<absent>' } return [string]$v }

if (-not $WriteBaseline) {
    # 檢查模式：不寫入任何檔案
    $diffs = 0
    foreach ($f in $ComparedFields) {
        $old = Get-Field $existing $f
        $new = $current[$f]
        if ($f -eq 'sptRoot' -or $f -eq 'itemsJsonPath') {
            $same = ($null -ne $old -and $null -ne $new -and
                     [string]::Equals(([string]$old).TrimEnd('\'), ([string]$new).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase))
        } else {
            $same = (Format-Value $old) -ceq (Format-Value $new)
        }
        if (-not $same) { Write-Host "[DIFF] ${f}: baseline $(Format-Value $old) -> current $(Format-Value $new)" -ForegroundColor Yellow; $diffs++ }
    }
    if ($SkipTools) {
        Write-Host '[WARN] tools: not compared (-SkipTools, test only)'
    } else {
        $oldTools = Get-Field $existing 'tools'
        $names = New-Object System.Collections.Generic.List[string]
        if ($null -ne $oldTools) { foreach ($p in $oldTools.PSObject.Properties) { $names.Add($p.Name) } }
        foreach ($k in $tools.Keys) { if (-not $names.Contains($k)) { $names.Add($k) } }
        foreach ($k in $names) {
            $old = Get-Field $oldTools $k
            $new = $null
            if ($tools.Contains($k)) { $new = $tools[$k] }
            if ((Format-Value $old) -cne (Format-Value $new)) {
                Write-Host "[DIFF] tools.${k}: baseline $(Format-Value $old) -> current $(Format-Value $new)" -ForegroundColor Yellow; $diffs++
            }
        }
    }
    if ($diffs -eq 0) { Ok 'baseline' "matches $BaselinePath (not modified)" }
    else {
        Write-Host "[FAIL] baseline: $diffs difference(s) with $BaselinePath (not modified; re-run with -WriteBaseline to accept)" -ForegroundColor Red
        Set-Exit 14
    }
    exit $script:ExitCode
}

# 寫入模式
if ($script:ExitCode -ne 0) {
    Write-Host "baseline not written (exit $($script:ExitCode))"
    exit $script:ExitCode
}
# 寫入交給 repo .venv 的 Python（tools/baseline_io.py）：
# （indent 2、UTF-8 無 BOM、LF、Baseline 欄位順序），只替換 check-env 的欄位，其他區塊原樣保留；
# assetRipper 尚無人寫入時補 null（Baseline 結構）。
$writer = Join-Path $RepoRoot 'tools\baseline_io.py'
if (-not (Test-Path -LiteralPath $venvPy -PathType Leaf)) {
    Write-Host "[FAIL] baseline: .venv Python not found ($venvPy); run 'dev.cmd setup' (baseline not written)" -ForegroundColor Red
    exit 15
}
$payloadPath = [IO.Path]::GetTempFileName()
try {
    $payload = [ordered]@{}
    foreach ($k in $OwnedFields) { $payload[$k] = $current[$k] }
    [IO.File]::WriteAllText($payloadPath, ($payload | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding($false)))
    # PS 5.1：原生程式的 stderr 經 2>&1 會變成 ErrorRecord，在 'Stop' 下會中斷；呼叫期間改為 Continue
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $writerOut = & $venvPy $writer update --baseline $BaselinePath --payload $payloadPath --ensure-null assetRipper 2>&1 | Out-String
    $writerCode = $LASTEXITCODE
    $ErrorActionPreference = $prevEap
} finally {
    Remove-Item -LiteralPath $payloadPath -Force -ErrorAction SilentlyContinue
}
if ($writerCode -ne 0) {
    Write-Host "[FAIL] baseline: writer failed (exit $writerCode); baseline not written" -ForegroundColor Red
    Write-Host $writerOut.TrimEnd()
    exit 15
}
$keptText = ''
if ($writerOut -match 'kept: ([^\r\n]+)') { $keptText = "; kept: $($Matches[1].Trim())" }
Write-Host "[OK] baseline written: $BaselinePath$keptText"
exit 0
