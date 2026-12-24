<#
.SYNOPSIS
  tools/install-masterkey.ps1 的測試（fixture，只寫 %TEMP%，不碰任何 SPT 安裝）。
  執行：powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-InstallMasterkey.ps1
#>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$script = Join-Path (Split-Path -Parent $PSScriptRoot) 'install-masterkey.ps1'
$tmp = Join-Path $env:TEMP ("mk-install-" + [Guid]::NewGuid().ToString('N'))
$root = Join-Path $tmp 'spt'
$out = Join-Path $tmp 'out'
$clientOut = Join-Path $tmp 'client_out'
$removed = Join-Path $tmp 'removed'
New-Item -ItemType Directory -Force -Path (Join-Path $root 'SPT_Runtime\user\mods'), (Join-Path $root 'BepInEx\plugins'), $out, $clientOut | Out-Null
'c' | Set-Content (Join-Path $clientOut 'Masterkey.Client.dll')
'l' | Set-Content (Join-Path $clientOut 'Masterkey.Logic.dll')
'a' | Set-Content (Join-Path $out 'Masterkey.Server.dll')
'b' | Set-Content (Join-Path $out 'Masterkey.Core.dll')
$bundles = Join-Path $tmp 'bundles'
New-Item -ItemType Directory -Force -Path $bundles | Out-Null
'{"prefabPath":"assets/content/weapons/masterkey/x.bundle"}' | Set-Content (Join-Path $bundles 'bundle-manifest.json')
'{"manifest":[]}' | Set-Content (Join-Path $bundles 'bundles.json')
'bundle' | Set-Content (Join-Path $bundles 'x.bundle')

$failed = 0
function Run([string[]]$Extra) {
    $null = & powershell -NoProfile -ExecutionPolicy Bypass -File $script @Extra
    return $LASTEXITCODE
}
function Check([string]$Name, [bool]$Ok) {
    if ($Ok) { Write-Host "PASS $Name" } else { Write-Host "FAIL $Name" -ForegroundColor Red; $script:failed++ }
}

try {
    # 每次都指定備份位置，測試不寫入 repo 的 build\。
    $cacheBackups = Join-Path $tmp 'icon_backups'
    $base = @('-Target', 'test', '-NoBuild', '-SptRootOverride', $root, '-OutputDir', $out, '-ClientOutputDir', $clientOut, '-BundleDir', $bundles, '-RemovedRoot', $removed, '-IconCacheBackupRoot', $cacheBackups)
    $dest = Join-Path $root 'SPT_Runtime\user\mods\Masterkey'
    $clientDest = Join-Path $root 'BepInEx\plugins\Masterkey'

    Check 'install exits 0' ((Run $base) -eq 0)
    Check 'bundle is under its key' (Test-Path (Join-Path $dest 'bundles\assets\content\weapons\masterkey\x.bundle'))
    Check 'manifest and bundles.json copied' ((Test-Path (Join-Path $dest 'bundles\bundle-manifest.json')) -and (Test-Path (Join-Path $dest 'bundles.json')))
    Check 'both dlls copied' ((Test-Path (Join-Path $dest 'Masterkey.Server.dll')) -and (Test-Path (Join-Path $dest 'Masterkey.Core.dll')))
    Check 'client plugin copied' ((Test-Path (Join-Path $clientDest 'Masterkey.Client.dll')) -and (Test-Path (Join-Path $clientDest 'Masterkey.Logic.dll')))

    New-Item -ItemType Directory -Force -Path (Join-Path $dest 'config') | Out-Null
    'cfg' | Set-Content (Join-Path $dest 'config\config.jsonc')
    Check 'reinstall exits 0' ((Run $base) -eq 0)
    Check 'reinstall keeps config' (Test-Path (Join-Path $dest 'config\config.jsonc'))

    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path $root 'SPT.Server.lnk'))
    $link.TargetPath = 'X:\elsewhere\SPT_Runtime\SPT.Server.exe'
    $link.Save()
    Check 'shortcut to another install is refused' ((Run $base) -eq 64)
    $link2 = $shell.CreateShortcut((Join-Path $root 'SPT.Server.lnk'))
    $link2.TargetPath = (Join-Path $root 'SPT_Runtime\SPT.Server.exe')
    $link2.Save()
    Check 'shortcut inside the install is fine' ((Run $base) -eq 0)
    Remove-Item (Join-Path $root 'SPT.Server.lnk')

    # bundle 不同時移走圖示快取，相同時保留，-ResetIconCache 強制移走，遊戲執行中 exit 65。
    $cache = Join-Path $root 'SPT_Runtime\user\sptappdata\live'
    $withCache = $base
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    'old icon' | Set-Content (Join-Path $cache '1.png')
    Check 'same bundle keeps the icon cache' (((Run $withCache) -eq 0) -and (Test-Path (Join-Path $cache '1.png')))
    'new bundle' | Set-Content (Join-Path $bundles 'x.bundle')
    Check 'new bundle exits 0' ((Run $withCache) -eq 0)
    $saved = @(Get-ChildItem $cacheBackups -Directory -ErrorAction SilentlyContinue)
    Check 'new bundle moves the icon cache aside' ((-not (Test-Path $cache)) -and ($saved.Count -eq 1) -and (Test-Path (Join-Path $saved[0].FullName '1.png')))
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    'old icon' | Set-Content (Join-Path $cache '2.png')
    Check 'reset moves it even for the same bundle' (((Run ($withCache + '-ResetIconCache')) -eq 0) -and (-not (Test-Path $cache)))
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    'old icon' | Set-Content (Join-Path $cache '3.png')
    'newer bundle' | Set-Content (Join-Path $bundles 'x.bundle')
    $before = Get-Content (Join-Path $dest 'bundles\assets\content\weapons\masterkey\x.bundle')
    Check 'game running exits 65' ((Run ($withCache + '-AssumeGameRunning')) -eq 65)
    Check 'game running changes nothing' ((Test-Path (Join-Path $cache '3.png')) -and ((Get-Content (Join-Path $dest 'bundles\assets\content\weapons\masterkey\x.bundle')) -eq $before))

    Check 'remove exits 0' ((Run ($base + '-Remove')) -eq 0)
    Check 'mod folder is gone' (-not (Test-Path $dest))
    Check 'client folder is gone' (-not (Test-Path $clientDest))
    $moved = @(Get-ChildItem $removed -Directory)
    Check 'removed folder is kept' (($moved.Count -eq 1) -and (Test-Path (Join-Path $moved[0].FullName 'server\config\config.jsonc')))
    Check 'removed client is kept' (($moved.Count -eq 1) -and (Test-Path (Join-Path $moved[0].FullName 'client\Masterkey.Client.dll')))
    Check 'remove twice is fine' ((Run ($base + '-Remove')) -eq 0)

    # -ClientOnly 只裝 client；server 模組在時 exit 2，什麼都不寫入。
    $cacheBefore = @(Get-ChildItem $cacheBackups -Directory -ErrorAction SilentlyContinue).Count
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    'o' | Set-Content (Join-Path $cache 'o.png')
    Check 'client only exits 0' ((Run ($base + '-ClientOnly')) -eq 0)
    Check 'client only copies the client' ((Test-Path (Join-Path $clientDest 'Masterkey.Client.dll')) -and (Test-Path (Join-Path $clientDest 'Masterkey.Logic.dll')))
    Check 'client only leaves the server mod absent' (-not (Test-Path $dest))
    Check 'client only keeps the icon cache' ((Test-Path (Join-Path $cache 'o.png')) -and (@(Get-ChildItem $cacheBackups -Directory -ErrorAction SilentlyContinue).Count -eq $cacheBefore))
    Remove-Item -Recurse -Force $clientDest
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Check 'client only with the server mod present exits 2' ((Run ($base + '-ClientOnly')) -eq 2)
    Check 'client only refused writes nothing' (-not (Test-Path $clientDest))
    Remove-Item -Recurse -Force $dest

    # -ServerOnly 只裝 server 與 bundle；client plugin 在時 exit 2，什麼都不寫入。
    $serverOnly = @('-Target', 'test', '-NoBuild', '-SptRootOverride', $root, '-OutputDir', $out, '-ClientOutputDir', (Join-Path $tmp 'empty'), '-BundleDir', $bundles, '-RemovedRoot', $removed, '-IconCacheBackupRoot', $cacheBackups)
    Check 'server only exits 0 without client output' ((Run ($serverOnly + '-ServerOnly')) -eq 0)
    Check 'server only copies the server and the bundle' ((Test-Path (Join-Path $dest 'Masterkey.Server.dll')) -and (Test-Path (Join-Path $dest 'bundles\assets\content\weapons\masterkey\x.bundle')))
    Check 'server only leaves the client absent' (-not (Test-Path $clientDest))
    Remove-Item -Recurse -Force $dest
    New-Item -ItemType Directory -Force -Path $clientDest | Out-Null
    Check 'server only with the client present exits 2' ((Run ($serverOnly + '-ServerOnly')) -eq 2)
    Check 'server only refused writes nothing' (-not (Test-Path $dest))
    Remove-Item -Recurse -Force $clientDest
    Check 'client only and server only together exit 2' ((Run ($base + '-ClientOnly' + '-ServerOnly')) -eq 2)
    # 新的 bundle 安裝會移走圖示快取；放回給後面的失敗案例檢查。
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    'old icon' | Set-Content (Join-Path $cache '3.png')

    $bad = @('-Target', 'test', '-NoBuild', '-SptRootOverride', (Join-Path $tmp 'nowhere'), '-OutputDir', $out, '-ClientOutputDir', $clientOut, '-BundleDir', $bundles, '-IconCacheBackupRoot', $cacheBackups)
    Check 'not an SPT install exits 2' ((Run $bad) -eq 2)
    $noOut = @('-Target', 'test', '-NoBuild', '-SptRootOverride', $root, '-OutputDir', (Join-Path $tmp 'empty'), '-ClientOutputDir', $clientOut, '-BundleDir', $bundles, '-IconCacheBackupRoot', $cacheBackups)
    Check 'missing build output exits 2' ((Run $noOut) -eq 2)
    $noClient = @('-Target', 'test', '-NoBuild', '-SptRootOverride', $root, '-OutputDir', $out, '-ClientOutputDir', (Join-Path $tmp 'empty'), '-BundleDir', $bundles, '-IconCacheBackupRoot', $cacheBackups)
    Check 'missing client output exits 2' ((Run $noClient) -eq 2)
    Check 'missing client output installs nothing' (-not (Test-Path $clientDest))
    Check 'a failed install leaves the icon cache alone' (Test-Path (Join-Path $cache '3.png'))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failed -gt 0) { Write-Host "$failed failed" -ForegroundColor Red; exit 1 }
Write-Host 'all passed'
exit 0
