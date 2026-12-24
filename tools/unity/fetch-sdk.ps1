<#
.SYNOPSIS
  在本機產生或驗證 Unity stub。

.DESCRIPTION
  stub 由 MK_SPT_ROOT 的 Assembly-CSharp.dll 產生，只含型別與序列化欄位，不含方法，一律不提交。
    fetch-sdk.ps1          產生到 unity/MasterkeyAssets/Assets/SDK/
    fetch-sdk.ps1 -Verify  比對 Unity 編譯出的 Assembly-CSharp.dll 與遊戲組件

  結束碼：0 OK；1 驗證不符；44 無法產生或缺少檔案。
  相容 Windows PowerShell 5.1。
#>
param([switch]$Verify)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
function Fail([string]$Message) { Write-Host "[stub] FAIL: $Message" -ForegroundColor Red; exit 44 }

if ([string]::IsNullOrEmpty($env:MK_SPT_ROOT)) { Fail 'MK_SPT_ROOT is not set (start the session with dev.cmd)' }
$gameDll = Join-Path $env:MK_SPT_ROOT 'EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $gameDll -PathType Leaf)) { Fail "game assembly not found: $gameDll" }

$project = Join-Path $PSScriptRoot 'StubGen\StubGen.csproj'
$tool = Join-Path $RepoRoot 'build\stubgen\bin\Release\net10.0\StubGen.dll'
$sdk = Join-Path $RepoRoot 'build\sdk'
$report = Join-Path $sdk 'stub_report.json'
New-Item -ItemType Directory -Force -Path $sdk | Out-Null

& dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { Fail 'StubGen build failed' }

if ($Verify) {
    $compiled = Join-Path $RepoRoot 'unity\MasterkeyAssets\Library\ScriptAssemblies\Assembly-CSharp.dll'
    if (-not (Test-Path -LiteralPath $compiled -PathType Leaf)) { Fail "compile the Unity project first: $compiled" }
    if (-not (Test-Path -LiteralPath $report -PathType Leaf)) { Fail "generate the stubs first: $report" }
    & dotnet $tool verify $gameDll $compiled $report (Join-Path $sdk 'stub_verify.json')
    exit $LASTEXITCODE
}

$output = Join-Path $RepoRoot 'unity\MasterkeyAssets\Assets\SDK'
& dotnet $tool generate $gameDll (Join-Path $PSScriptRoot 'stub_roots.txt') $output $report
exit $LASTEXITCODE
