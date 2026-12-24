<#
.SYNOPSIS
  建置 Masterkey bundle。只建 AssetBundle，不建 player。

.DESCRIPTION
  1. 確認 Unity 版本與 stub。
  2. 把 assets_src/built/masterkey.fbx 放進 Unity 專案，以 batchmode 建置。
  3. 以 relink_bundle.py 改寫，指向遊戲資產（比對 baseline）。
  4. 檢查輸出沒有 player 檔案、沒有 Texture2D，並在同版本 Unity 載入驗證。
  5. 寫 bundle-manifest.json。

  結束碼：0 OK；40 版本；41 節點；42 材質；43 大小；44 stub；45 動畫；
  46 輸出含 player 檔案；47 遊戲 bundle 與 baseline 不符；48 外部引用未登記；49 Unity 異常。
  相容 Windows PowerShell 5.1：
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/build-bundle.ps1
#>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$Project = Join-Path $RepoRoot 'unity\MasterkeyAssets'
$Output = Join-Path $RepoRoot 'build\bundles'
$Raw = Join-Path $Output 'raw'
$Logs = Join-Path $RepoRoot 'build\logs'
$Python = Join-Path $RepoRoot '.venv\Scripts\python.exe'
$Baseline = Join-Path $RepoRoot 'build\baseline.json'
$MaxBytes = 31457280
function Fail([int]$Code, [string]$Message) { Write-Host "[bundle] FAIL: $Message" -ForegroundColor Red; exit $Code }
function Sha([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Unity([string]$Method, [string]$Log, [string[]]$Extra) {
    $arguments = @('-batchmode', '-nographics', '-quit', '-projectPath', $Project, '-executeMethod', $Method, '-logFile', $Log) + $Extra
    $process = Start-Process -FilePath $env:MK_UNITY_EXE -ArgumentList ($arguments | ForEach-Object { '"' + $_ + '"' }) -Wait -PassThru -NoNewWindow
    return $process.ExitCode
}

if ([string]::IsNullOrEmpty($env:MK_UNITY_EXE) -or -not (Test-Path -LiteralPath $env:MK_UNITY_EXE)) { Fail 40 'MK_UNITY_EXE is not set' }
if ([string]::IsNullOrEmpty($env:MK_SPT_ROOT)) { Fail 2 'MK_SPT_ROOT is not set' }
$baselineData = Get-Content -LiteralPath $Baseline -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not (Test-Path -LiteralPath (Join-Path $Project 'Assets\SDK\WeaponPrefab.cs'))) { Fail 44 'run tools/unity/fetch-sdk.ps1 first' }
$fbx = Join-Path $RepoRoot 'assets_src\built\masterkey.fbx'
if (-not (Test-Path -LiteralPath $fbx)) { Fail 41 "build the model first: $fbx" }
$gameRoot = Join-Path $env:MK_SPT_ROOT 'EscapeFromTarkov_Data\StreamingAssets\Windows'

New-Item -ItemType Directory -Force -Path $Logs, (Join-Path $Project 'Assets\Masterkey\Models') | Out-Null
Copy-Item -LiteralPath $fbx -Destination (Join-Path $Project 'Assets\Masterkey\Models\masterkey.fbx') -Force

# 佔位 clip 需要遊戲 clip 的綁定。只含路徑與屬性種類，輸出在 build\（不提交）。
& $Python (Join-Path $RepoRoot 'tools\anim\clip_bindings.py') (Join-Path $RepoRoot 'assets_src\extracted\unity\ExportedProject\Assets\Content\Weapons\m203') --out (Join-Path $RepoRoot 'build\anim\m203_clip_bindings.json')
if ($LASTEXITCODE -ne 0) { Fail 41 'clip bindings could not be read from assets_src\extracted' }

# 自製動作（art/authored/anim/masterkey_actions.blend）取樣成 build\anim\clips.json，Unity 建成 clip。
$actions = Join-Path $RepoRoot 'art\authored\anim\masterkey_actions.blend'
$clips = Join-Path $RepoRoot 'build\anim\clips.json'
if (Test-Path -LiteralPath $actions) {
    if ([string]::IsNullOrEmpty($env:MK_BLENDER_EXE) -or -not (Test-Path -LiteralPath $env:MK_BLENDER_EXE)) { Fail 45 'MK_BLENDER_EXE is not set (needed to export the authored actions)' }
    $blend = Join-Path $RepoRoot 'assets_src\built\masterkey.blend'
    & $env:MK_BLENDER_EXE -b $blend -P (Join-Path $RepoRoot 'tools\anim\export_actions.py') -- --actions $actions --out $clips | Select-String '\[export-actions\]' | ForEach-Object { Write-Host $_.Line }
    if ($LASTEXITCODE -ne 0) { Fail 45 "export_actions failed ($LASTEXITCODE)" }
    & $Python (Join-Path $RepoRoot 'tools\anim\merge_weapon_motion.py') --clips $clips --states (Join-Path $RepoRoot 'tools\anim\masterkey_states.json') --m203 (Join-Path $RepoRoot 'assets_src\extracted\unity\ExportedProject\Assets\Content\Weapons\m203')
    if ($LASTEXITCODE -ne 0) { Fail 45 "merge_weapon_motion failed ($LASTEXITCODE)" }
} elseif (Test-Path -LiteralPath $clips) {
    Remove-Item -LiteralPath $clips
}
# Unity 的動畫檢查（exit 45）依它比對 clip 與狀態事件。
$exported = Join-Path $RepoRoot 'assets_src\extracted\unity\ExportedProject'
$stateEvents = Join-Path $RepoRoot 'build\anim\anim_state_events.json'
& $Python (Join-Path $RepoRoot 'tools\anim\anim_state_events.py') (Join-Path $exported 'Assets\Content\Weapons\m203\launcher_ar15_colt_m203_40x46.controller') (Join-Path $exported 'Assets\MonoBehaviour\launcher_ar15_colt_m203_40x46_StaticData.asset') $exported --out $stateEvents
if ($LASTEXITCODE -ne 0) { Fail 45 "anim_state_events failed ($LASTEXITCODE)" }
& $Python (Join-Path $RepoRoot 'tools\anim\anim_spec.py') --states (Join-Path $RepoRoot 'tools\anim\masterkey_states.json') --state-events $stateEvents --out (Join-Path $Project 'Assets\Masterkey\Editor\AnimSpec.json')
if ($LASTEXITCODE -ne 0) { Fail 45 "anim_spec failed ($LASTEXITCODE)" }

# 自製零件的貼圖由程式產生（不提交），Unity 建置時指定給 mk_ 材質。
& $Python (Join-Path $RepoRoot 'tools\unity\make_textures.py') --out (Join-Path $Project 'Assets\Masterkey\Textures')
if ($LASTEXITCODE -ne 0) { Fail 41 "make_textures failed ($LASTEXITCODE)" }

$log = Join-Path $Logs 'unity-build.log'
$code = Unity 'Masterkey.Build.CI.BuildAll' $log @()
$line = Select-String -LiteralPath $log -Pattern '\[MK-UNITY\] RESULT (\d+)' | Select-Object -Last 1
if ($null -eq $line) { Fail 49 "no result in $log" }
$result = [int]$line.Matches[0].Groups[1].Value
if ($result -ne 0) { Fail $result "Unity build failed, see $log" }

$bundleName = 'masterkey_underbarrel.bundle'
# 物品的 Prefab.path 是 bundle key；遊戲再從 bundle 取和檔名同名的資產（Diz.Resources/EasyBundle.cs:152、:254）。
$bundleKey = "assets/content/weapons/masterkey/$bundleName"
$bundle = Join-Path $Output $bundleName
& $Python (Join-Path $RepoRoot 'tools\unity\relink_bundle.py') --input (Join-Path $Raw $bundleName) --map (Join-Path $RepoRoot 'tools\unity\relink_map.json') --output $bundle --game-root $gameRoot --baseline $Baseline --dependencies-out (Join-Path $Output 'dependencies.txt')
$code = $LASTEXITCODE
if ($code -ne 0) { if ($code -in 47, 48) { exit $code } Fail 42 "relink failed ($code)" }

& $Python (Join-Path $RepoRoot 'tools\ci\check_bundle_only.py') --output $Output
if ($LASTEXITCODE -ne 0) { Fail 46 'player files in the output' }
# 只能有本專案產生的貼圖（mk_），遊戲貼圖以依賴引用。
& $Python (Join-Path $RepoRoot 'tools\unity\list_bundle.py') $bundle --own-textures mk_
if ($LASTEXITCODE -ne 0) { Fail 42 'the bundle contains textures not made by this project' }

$checkLog = Join-Path $Logs 'unity-check.log'
$check = Unity 'Masterkey.Build.BundleCheck.Run' $checkLog @('-gameRoot', $gameRoot, '-mkBundle', $bundle, '-dependencies', (Join-Path $Output 'dependencies.txt'))
if ($check -ne 0) { Fail 42 "bundle check failed, see $checkLog" }

$size = (Get-Item -LiteralPath $bundle).Length
if ($size -gt $MaxBytes) { Fail 43 "bundle is $size bytes" }
$manifest = [ordered]@{
    schemaVersion = 1
    bundleFile = $bundleName
    prefabPath = $bundleKey
    dependencies = [string[]]@([IO.File]::ReadAllLines((Join-Path $Output 'dependencies.txt')) | Where-Object { $_ })
    sha256 = Sha $bundle
    sizeBytes = $size
    unityVersion = $baselineData.unityVersion
    sourceFbxSha256 = Sha $fbx
    builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $Output 'bundle-manifest.json'), ($manifest | ConvertTo-Json -Depth 4), $utf8)
$sptManifest = @{ manifest = @(@{ key = $bundleKey; dependencyKeys = $manifest.dependencies }) }
[IO.File]::WriteAllText((Join-Path $Output 'bundles.json'), ($sptManifest | ConvertTo-Json -Depth 5), $utf8)
Write-Host "[bundle] OK $bundleName $size bytes"
exit 0
