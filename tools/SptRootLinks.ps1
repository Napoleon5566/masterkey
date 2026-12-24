<#
.SYNOPSIS
  檢查 SPT 安裝根目錄與 SPT_Runtime 有沒有指向其他位置的捷徑或連結。

.DESCRIPTION
  由 check-env、install-masterkey dot-source。
  只讀捷徑與連結本身記錄的路徑字串，不開啟目標，所以不會碰到其他安裝。
  相容 Windows PowerShell 5.1。
#>

function Test-PathUnderRoot([string]$Path, [string]$Root) {
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $base = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    return ($full -ieq $base) -or $full.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Get-SptRootLinkProblems([string]$Root) {
    $problems = New-Object System.Collections.ArrayList
    $folders = @($Root, (Join-Path $Root 'SPT_Runtime')) | Where-Object { Test-Path -LiteralPath $_ -PathType Container }
    $shell = $null
    foreach ($folder in $folders) {
        foreach ($item in Get-ChildItem -LiteralPath $folder -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                $target = @($item.Target) | Select-Object -First 1
                if ([string]::IsNullOrEmpty($target) -or -not (Test-PathUnderRoot $target $Root)) {
                    [void]$problems.Add("$($item.FullName) -> link to $target")
                }
                continue
            }
            if ($item.PSIsContainer -or $item.Extension -ine '.lnk') { continue }
            if ($null -eq $shell) { $shell = New-Object -ComObject WScript.Shell }
            $target = $shell.CreateShortcut($item.FullName).TargetPath
            if ([string]::IsNullOrEmpty($target) -or -not (Test-PathUnderRoot $target $Root)) {
                [void]$problems.Add("$($item.FullName) -> shortcut to $target")
            }
        }
    }
    return , $problems.ToArray()
}
