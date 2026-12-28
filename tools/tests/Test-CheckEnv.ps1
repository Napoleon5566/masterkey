<#
.SYNOPSIS
  check-env.ps1 的 fixture 測試，以及 baseline 結構檢查。

.DESCRIPTION
  規則：測試不得在 MK_SPT_ROOT 或任何 SPT 安裝中建立、修改、刪除檔案。
  因此本腳本在 -WorkDir（預設 <repo>\build\test-fixtures\check-env，已被 .gitignore 排除）
  建立假的 SPT 目錄：以 Add-Type 編譯帶版本資源的空 exe/dll，其他檔案為小型假檔。
  對真實環境的檢查不在本腳本內（直接執行 tools/check-env.ps1）。

  執行（dev.cmd 工作階段，repo 根目錄）：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-CheckEnv.ps1
  結束碼：0 全過；1 有失敗；2 WorkDir 不安全。
#>
param([string]$WorkDir = $null)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$CheckEnv = Join-Path $RepoRoot 'tools\check-env.ps1'
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $RepoRoot 'build\test-fixtures\check-env' }
$WorkDir = [IO.Path]::GetFullPath($WorkDir)

# ---------------------------------------------------------------- safety: never inside a real SPT install
foreach ($root in @($env:MK_SPT_ROOT, $env:MK_SPT_ROOT_DAILY)) {
    if ([string]::IsNullOrWhiteSpace($root)) { continue }
    $r = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
    if (($WorkDir.TrimEnd('\') + '\').StartsWith($r, [StringComparison]::OrdinalIgnoreCase)) {
        Write-Host "[test] refusing: WorkDir $WorkDir is inside SPT install $root" -ForegroundColor Red
        exit 2
    }
}
$marker = Join-Path $WorkDir '.mk-fixture'
if (Test-Path -LiteralPath $WorkDir) {
    if (-not (Test-Path -LiteralPath $marker)) {
        Write-Host "[test] refusing: $WorkDir exists and is not a fixture dir (no .mk-fixture)" -ForegroundColor Red
        exit 2
    }
    Remove-Item -LiteralPath $WorkDir -Recurse -Force
}

# ---------------------------------------------------------------- build fixture
$spt = Join-Path $WorkDir 'SPT'
$sptOther = @("$spt-412", "$spt-417", "$spt-418")
$emptyToolDir = Join-Path $WorkDir 'empty-manifest'
foreach ($d in @(
    $WorkDir, $spt, $emptyToolDir, "$spt-412\SPT_Runtime", "$spt-417\SPT_Runtime", "$spt-418\SPT_Runtime",
    "$spt\EscapeFromTarkov_Data\Managed",
    "$spt\SPT_Runtime\SPT_Data\database\templates",
    "$spt\SPT_Runtime\user\mods",
    "$spt\BepInEx\plugins\spt",
    "$spt\BepInEx\patchers")) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
Set-Content -LiteralPath $marker -Value 'check-env fixture' -Encoding ascii
# dotnet 會往上層目錄找 manifest，而 fixture 位於 repo 內：放一個 isRoot、沒有工具的 manifest 阻斷向上搜尋，
# 否則會找到 repo 的 .config/dotnet-tools.json 而誤判 ilspycmd 存在。
New-Item -ItemType Directory -Force -Path "$emptyToolDir\.config" | Out-Null
Set-Content -LiteralPath "$emptyToolDir\.config\dotnet-tools.json" -Value '{ "version": 1, "isRoot": true, "tools": {} }' -Encoding ascii

# Compile in a child process so the generated assemblies are not loaded/locked here.
$compile = @'
param($Spt)
$ErrorActionPreference = 'Stop'
function Build([string]$Out, [string]$Type, [string]$FileVer, [string]$InfoVer) {
    $src = "using System.Reflection;`n[assembly: AssemblyFileVersion(`"$FileVer`")]`n[assembly: AssemblyInformationalVersion(`"$InfoVer`")]`npublic static class MkFixture { public static void Main() {} }"
    Add-Type -TypeDefinition $src -OutputAssembly $Out -OutputType $Type
}
Build "$Spt\EscapeFromTarkov.exe"         ConsoleApplication '0.16.9.40743' '0.16.9.5-40743-fixture'
Build "$Spt\SPT_Runtime\SPT.Server.exe"   ConsoleApplication '4.1.3.0'      '4.1.3-RELEASE+fixture'
Build "$Spt\UnityPlayer.dll"              Library            '2022.3.43.0'  '2022.3.43f1 (fixture)'
# 另外三份 fixture：支援範圍的上限，與上下限之外的第一個版本
Build "$Spt-412\SPT_Runtime\SPT.Server.exe" ConsoleApplication '4.1.2.0'    '4.1.2-RELEASE+fixture'
Build "$Spt-417\SPT_Runtime\SPT.Server.exe" ConsoleApplication '4.1.7.0'    '4.1.7-RELEASE+fixture'
Build "$Spt-418\SPT_Runtime\SPT.Server.exe" ConsoleApplication '4.1.8.0'    '4.1.8-RELEASE+fixture'
'@
$compileScript = Join-Path $WorkDir 'build-fixture.ps1'
[IO.File]::WriteAllText($compileScript, $compile, (New-Object Text.UTF8Encoding($true)))
& powershell -NoProfile -ExecutionPolicy Bypass -File $compileScript -Spt $spt
if ($LASTEXITCODE -ne 0) { Write-Host "[test] fixture build failed" -ForegroundColor Red; exit 1 }
Set-Content -LiteralPath "$spt\EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll" -Value 'fixture' -Encoding ascii
Set-Content -LiteralPath "$spt\SPT_Runtime\SPT_Data\database\templates\items.json" -Value '{}' -Encoding ascii
Set-Content -LiteralPath "$spt\BepInEx\patchers\spt-prepatch.dll" -Value 'fixture' -Encoding ascii
# 其他版本的 fixture：與 SPT 相同，只有 SPT.Server.exe 版本不同（上面已編譯）
foreach ($other in $sptOther) {
    foreach ($item in @(Get-ChildItem -LiteralPath $spt -Force)) {
        if ($item.Name -ne 'SPT_Runtime') { Copy-Item -LiteralPath $item.FullName -Destination $other -Recurse -Force }
    }
    foreach ($item in @(Get-ChildItem -LiteralPath "$spt\SPT_Runtime" -Force)) {
        if ($item.Name -ne 'SPT.Server.exe') { Copy-Item -LiteralPath $item.FullName -Destination "$other\SPT_Runtime" -Recurse -Force }
    }
}

# ---------------------------------------------------------------- runner
$script:Failures = 0
function Invoke-CheckEnv([string[]]$ExtraArgs, [string]$SptRoot) {
    $saved = $env:MK_SPT_ROOT
    $env:MK_SPT_ROOT = $SptRoot
    try {
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $CheckEnv @ExtraArgs | Out-String
        $code = $LASTEXITCODE
    } finally { $env:MK_SPT_ROOT = $saved }
    return @{ Out = $out; Code = $code }
}
function Assert-Case([string]$Name, $Result, [int]$ExpectedCode, [string[]]$MustContain, [string]$Baseline, [bool]$BaselineExpected) {
    $errs = @()
    if ($Result.Code -ne $ExpectedCode) { $errs += "exit $($Result.Code), expected $ExpectedCode" }
    foreach ($s in $MustContain) { if (-not $Result.Out.Contains($s)) { $errs += "output missing '$s'" } }
    $exists = Test-Path -LiteralPath $Baseline
    if ($exists -ne $BaselineExpected) { $errs += "baseline exists=$exists, expected $BaselineExpected" }
    if ($errs.Count -eq 0) { Write-Host "[PASS] $Name" -ForegroundColor Green }
    else {
        $script:Failures++
        Write-Host "[FAIL] $Name : $($errs -join '; ')" -ForegroundColor Red
        Write-Host $Result.Out
    }
}
function New-BaselinePath([string]$Tag) { return (Join-Path $WorkDir "baseline-$Tag.json") }

# MK_SPT_ROOT 未設定 → exit 10
$b = New-BaselinePath 'b'
Assert-Case 'no SPT root' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $b) $null) 10 @('[FAIL] MK_SPT_ROOT: not set') $b $false

# 乾淨 fixture → exit 0，baseline 符合 02 Baseline
$ok = New-BaselinePath 'ok'
Assert-Case 'fixture clean -> baseline' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $ok) $spt) 0 @('[OK] client build: 40743', '[OK] test install clean') $ok $true
if (Test-Path -LiteralPath $ok) {
    $j = Get-Content -LiteralPath $ok -Raw -Encoding UTF8 | ConvertFrom-Json
    $schemaErrs = @()
    foreach ($f in 'schemaVersion','createdUtc','sptRoot','sptVersion','clientBuild','clientVersionRaw','unityVersion','assemblyCSharpSha256','itemsJsonPath','itemsJsonSha256','tools','assetRipper') {
        if (-not ($j.PSObject.Properties.Name -contains $f)) { $schemaErrs += "missing $f" }
    }
    if ($schemaErrs.Count -eq 0) {
        if ($j.schemaVersion -ne 1) { $schemaErrs += 'schemaVersion != 1' }
        if ($j.clientBuild -ne 40743) { $schemaErrs += 'clientBuild != 40743' }
        if ($j.sptVersion -ne '4.1.3') { $schemaErrs += "sptVersion=$($j.sptVersion)" }
        if ($j.unityVersion -ne '2022.3.43f1') { $schemaErrs += "unityVersion=$($j.unityVersion)" }
        if ($j.assemblyCSharpSha256 -notmatch '^[0-9a-f]{64}$') { $schemaErrs += 'assemblyCSharpSha256 not lowercase hex64' }
        if ($j.itemsJsonSha256 -notmatch '^[0-9a-f]{64}$') { $schemaErrs += 'itemsJsonSha256 not lowercase hex64' }
        if ($j.createdUtc -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$') { $schemaErrs += 'createdUtc not ISO 8601' }
        if (-not [IO.Path]::IsPathRooted([string]$j.sptRoot)) { $schemaErrs += 'sptRoot not absolute' }
    }
    if ($schemaErrs.Count -eq 0) { Write-Host '[PASS] baseline schema (ENT-Baseline)' -ForegroundColor Green }
    else { $script:Failures++; Write-Host "[FAIL] baseline schema: $($schemaErrs -join '; ')" -ForegroundColor Red }
}

# ---------------------------------------------------------------- baseline modes
function Get-Sha([string]$Path) { if (Test-Path -LiteralPath $Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash } return '<absent>' }
function Write-Json([string]$Path, $Obj) { [IO.File]::WriteAllText($Path, ($Obj | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding($false))) }
function Assert-Mode([string]$Name, $Result, [int]$ExpectedCode, [string[]]$MustContain, [string[]]$Errs) {
    $all = @($Errs)
    if ($Result.Code -ne $ExpectedCode) { $all += "exit $($Result.Code), expected $ExpectedCode" }
    foreach ($s in $MustContain) { if (-not $Result.Out.Contains($s)) { $all += "output missing '$s'" } }
    if ($all.Count -eq 0) { Write-Host "[PASS] $Name" -ForegroundColor Green }
    else { $script:Failures++; Write-Host "[FAIL] $Name : $($all -join '; ')" -ForegroundColor Red; Write-Host $Result.Out }
}

# 預設檢查模式、與 baseline 相同 → exit 0，baseline 前後 SHA256 相同
if (Test-Path -LiteralPath $ok) {
    $g = New-BaselinePath 'g'
    Copy-Item -LiteralPath $ok -Destination $g
    $before = Get-Sha $g
    $r = Invoke-CheckEnv @('-SkipTools', '-BaselinePath', $g) $spt
    $errs = @(); if ((Get-Sha $g) -ne $before) { $errs += 'baseline modified in check mode' }
    Assert-Mode 'check mode matches' $r 0 @('[OK] baseline: matches', '(not modified)') $errs
}

# 版本與 SHA256 不同 → exit 14，逐項列出 [DIFF]，baseline 不變
if (Test-Path -LiteralPath $ok) {
    $h = New-BaselinePath 'h'
    $j = Get-Content -LiteralPath $ok -Raw -Encoding UTF8 | ConvertFrom-Json
    $realItemsSha = $j.itemsJsonSha256
    $j.itemsJsonSha256 = ('0' * 64)
    $j.sptVersion = '4.1.2'
    Write-Json $h $j
    $before = Get-Sha $h
    $r = Invoke-CheckEnv @('-SkipTools', '-BaselinePath', $h) $spt
    $errs = @(); if ((Get-Sha $h) -ne $before) { $errs += 'baseline modified in check mode' }
    Assert-Mode 'check mode reports differences' $r 14 @("[DIFF] itemsJsonSha256: baseline $('0' * 64) -> current $realItemsSha", '[DIFF] sptVersion: baseline 4.1.2 -> current 4.1.3', '2 difference(s)') $errs
}

# 工具版本不同 → exit 14，[DIFF] tools.git（不用 -SkipTools；先以 -WriteBaseline 寫入暫存 baseline）
$h2 = New-BaselinePath 'h2'
$w = Invoke-CheckEnv @('-WriteBaseline', '-BaselinePath', $h2) $spt
if ($w.Code -ne 0 -or -not (Test-Path -LiteralPath $h2)) {
    $script:Failures++; Write-Host "[FAIL] tool version difference setup: -WriteBaseline exit $($w.Code)" -ForegroundColor Red; Write-Host $w.Out
} else {
    $j = Get-Content -LiteralPath $h2 -Raw -Encoding UTF8 | ConvertFrom-Json
    $realGit = $j.tools.git
    $j.tools.git = '0.0.0'
    Write-Json $h2 $j
    $before = Get-Sha $h2
    $r = Invoke-CheckEnv @('-BaselinePath', $h2) $spt
    $errs = @(); if ((Get-Sha $h2) -ne $before) { $errs += 'baseline modified in check mode' }
    Assert-Mode 'tool version difference' $r 14 @("[DIFF] tools.git: baseline 0.0.0 -> current $realGit", '1 difference(s)') $errs
}

# -WriteBaseline 只更新 check-env 的欄位，保留 dailyInstall、assetRipper 與其他欄位
if (Test-Path -LiteralPath $ok) {
    $i = New-BaselinePath 'i'
    $j = Get-Content -LiteralPath $ok -Raw -Encoding UTF8 | ConvertFrom-Json
    $j.itemsJsonSha256 = ('0' * 64)
    $j.assetRipper = [pscustomobject][ordered]@{ version = '1.2.3'; settings = [pscustomobject]@{ exportFormat = 'fbx' } }
    $daily = [pscustomobject][ordered]@{
        root = 'X:\daily'; inventoriedUtc = '2026-11-03T23:56:17Z'; sptVersion = '4.1.3'; clientBuild = 40743
        clientVersionRaw = '0.16.9.40743'; serverModCount = 9; pluginCount = 8; patcherCount = 1
        coreFiles = [pscustomobject][ordered]@{ status = 'match'; compared = 64; onlyInDaily = @(); onlyInTest = @('a.dll'); different = @('b.dll', 'c.dll') }
    }
    $j | Add-Member -NotePropertyName dailyInstall -NotePropertyValue $daily
    $j | Add-Member -NotePropertyName otherToolBlock -NotePropertyValue ([pscustomobject]@{ k = 'v' })
    Write-Json $i $j
    $before = Get-Content -LiteralPath $i -Raw -Encoding UTF8 | ConvertFrom-Json
    $r = Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $i) $spt
    $after = Get-Content -LiteralPath $i -Raw -Encoding UTF8 | ConvertFrom-Json
    $errs = @()
    foreach ($k in 'dailyInstall', 'assetRipper', 'otherToolBlock') {
        $a = ($before.$k | ConvertTo-Json -Depth 20 -Compress); $b2 = ($after.$k | ConvertTo-Json -Depth 20 -Compress)
        if ($a -ne $b2) { $errs += "$k changed: $a -> $b2" }
    }
    if ($after.itemsJsonSha256 -eq ('0' * 64)) { $errs += 'itemsJsonSha256 not updated' }
    if (@($after.dailyInstall.coreFiles.onlyInDaily).Count -ne 0 -or @($after.dailyInstall.coreFiles.different).Count -ne 2) { $errs += 'dailyInstall arrays changed shape' }
    Assert-Mode 'write keeps other blocks' $r 0 @('[OK] baseline written', 'kept: assetRipper, dailyInstall, otherToolBlock') $errs
}

# 統一格式。check-env 寫 → 模擬 inventory_daily 寫 dailyInstall → check-env 再寫，
# 第二次 check-env 前後只有 createdUtc 那一行可能不同；檔案為 indent 2、UTF-8 無 BOM、LF、已正規化。
if (Test-Path -LiteralPath $ok) {
    $k = New-BaselinePath 'k'
    $venvPy = Join-Path $RepoRoot '.venv\Scripts\python.exe'
    $writer = Join-Path $RepoRoot 'tools\baseline_io.py'
    $errs = @()
    $r1 = Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $k) $spt
    if ($r1.Code -ne 0) { $errs += "first write exit $($r1.Code)" }
    $payload = Join-Path $WorkDir 'k-daily.json'
    $dailyJson = '{"dailyInstall": {"root": "X:\\daily", "inventoriedUtc": "2026-11-06T00:00:00Z", "sptVersion": "4.1.3", "clientBuild": 40743, "clientVersionRaw": "0.16.9.40743", "serverModCount": 9, "pluginCount": 8, "patcherCount": 1, "coreFiles": {"status": "match", "compared": 64, "onlyInDaily": [], "onlyInTest": ["a.dll"], "different": []}}}'
    [IO.File]::WriteAllText($payload, $dailyJson, (New-Object Text.UTF8Encoding($false)))
    & $venvPy $writer update --baseline $k --payload $payload | Out-Null
    if ($LASTEXITCODE -ne 0) { $errs += "inventory-style write exit $LASTEXITCODE" }
    $mid = [IO.File]::ReadAllText($k)
    Start-Sleep -Seconds 1   # 讓 createdUtc 一定不同，確認它是唯一變動的行
    $r2 = Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $k) $spt
    if ($r2.Code -ne 0) { $errs += "second write exit $($r2.Code)" }
    $bytes = [IO.File]::ReadAllBytes($k)
    $end = [IO.File]::ReadAllText($k)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { $errs += 'has BOM' }
    if ($end.Contains("`r`n")) { $errs += 'has CRLF' }
    if (-not $end.Contains("`n  `"schemaVersion`": 1,")) { $errs += 'not indent 2' }
    $a = $mid -split "`n"; $b3 = $end -split "`n"
    if ($a.Count -ne $b3.Count) { $errs += "line count $($a.Count) -> $($b3.Count)" }
    else {
        $changed = @(for ($n = 0; $n -lt $a.Count; $n++) { if ($a[$n] -cne $b3[$n]) { $b3[$n] } })
        if ($changed.Count -ne 1 -or $changed[0] -notmatch '^  "createdUtc": ') { $errs += "changed lines: $($changed -join ' | ')" }
    }
    $norm = & $venvPy $writer reformat --baseline $k | Out-String
    if (-not $norm.Contains('already normalized')) { $errs += "not normalized: $norm" }
    Assert-Mode 'write keeps other blocks (second run)' $r2 0 @('[OK] baseline written', 'kept: assetRipper, dailyInstall') $errs
}

# baseline 不存在且未加 -WriteBaseline → exit 2，提示 -WriteBaseline，不建立檔案
$jPath = New-BaselinePath 'j'
$r = Invoke-CheckEnv @('-SkipTools', '-BaselinePath', $jPath) $spt
$errs = @(); if (Test-Path -LiteralPath $jPath) { $errs += 'baseline created without -WriteBaseline' }
Assert-Mode 'missing baseline' $r 2 @('not found; run with -WriteBaseline to create it') $errs

# client build 不符 → exit 11
$c = New-BaselinePath 'c'
Assert-Case 'client build mismatch' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-ClientBuildOverride', '40000', '-BaselinePath', $c) $spt) 11 @('[FAIL] client build: 40000 (expected 40743)') $c $false

# SPT 版本不在 4.1.3～4.1.7 → exit 11；上限 4.1.7 通過
foreach ($v in '4.1.2', '4.1.8') {
    $short = $v.Replace('.', '')
    $f = New-BaselinePath "f$short"
    Assert-Case "SPT $v rejected" (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $f) "$spt-$short") 11 @("[FAIL] spt version: $v (expected 4.1.3-4.1.7)") $f $false
}
$f = New-BaselinePath 'f417'
Assert-Case 'SPT 4.1.7 accepted' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $f) "$spt-417") 0 @('[OK] spt version: 4.1.7') $f $true

# 根目錄有指向其他位置的捷徑 → exit 16
$f = Join-Path $WorkDir 'links.json'
$lnkPath = Join-Path $spt 'SPT.Server.lnk'
$lnk = (New-Object -ComObject WScript.Shell).CreateShortcut($lnkPath)
$lnk.TargetPath = 'X:\elsewhere\SPT_Runtime\SPT.Server.exe'
$lnk.Save()
Assert-Case 'root links' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $f) $spt) 16 @('[FAIL] root links') $f $false
Remove-Item -LiteralPath $lnkPath

# manifest 中沒有 ilspycmd → ilspycmd MISSING、exit 12（其餘工具照常檢查）
$d = New-BaselinePath 'd'
Assert-Case 'ilspycmd missing' (Invoke-CheckEnv @('-ToolManifestDir', $emptyToolDir, '-WriteBaseline', '-BaselinePath', $d) $spt) 12 @("[MISSING] ilspycmd: restore with 'dotnet tool restore'", '[OK] git') $d $false

# fixture 的 plugins 內有 Dummy → exit 13，清單含 Dummy
New-Item -ItemType Directory -Path "$spt\BepInEx\plugins\Dummy" | Out-Null
$e = New-BaselinePath 'e'
Assert-Case 'test install not clean' (Invoke-CheckEnv @('-SkipTools', '-WriteBaseline', '-BaselinePath', $e) $spt) 13 @('[WARN] test install not clean: BepInEx\plugins\Dummy') $e $false

# -SkipTools 不得寫正式 baseline：未給 -BaselineOut，以及明確給預設路徑，都要 exit 2 且正式 baseline 不變
$official = Join-Path $RepoRoot 'build\baseline.json'
function Get-OfficialState { if (Test-Path -LiteralPath $official) { return (Get-FileHash -LiteralPath $official -Algorithm SHA256).Hash } return '<absent>' }
foreach ($case in @(@{ Name = 'SkipTools default baseline'; Args = @('-SkipTools') },
                    @{ Name = 'SkipTools explicit official baseline'; Args = @('-SkipTools', '-WriteBaseline', '-BaselinePath', $official) })) {
    $before = Get-OfficialState
    $r = Invoke-CheckEnv $case.Args $spt
    $after = Get-OfficialState
    $errs = @()
    if ($r.Code -ne 2) { $errs += "exit $($r.Code), expected 2" }
    if (-not $r.Out.Contains('refusing to write the official baseline')) { $errs += 'missing refusal message' }
    if ($before -ne $after) { $errs += 'official baseline changed' }
    if ($errs.Count -eq 0) { Write-Host "[PASS] $($case.Name) -> exit 2" -ForegroundColor Green }
    else { $script:Failures++; Write-Host "[FAIL] $($case.Name): $($errs -join '; ')" -ForegroundColor Red; Write-Host $r.Out }
}

if ($script:Failures -eq 0) { Write-Host '[test] all passed'; exit 0 }
Write-Host "[test] $($script:Failures) failed" -ForegroundColor Red
exit 1
