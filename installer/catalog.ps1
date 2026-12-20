# 核对版本目录并生成索引。用 catalog.ps1 -Root <目录> -Update 重建，默认只检查。
# 每行只引用同一个版本目录，防止按修改时间配错包。
param([Parameter(Mandatory)][string]$Root, [switch]$Update)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).Path
$versions = @(Get-ChildItem -LiteralPath $Root -Directory | Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending)
if (!$versions.Count) { throw "No version directories in $Root" }
$lines = @('# AnyPath 版本索引', '', '按版本号降序排列。点击版本号查看改动。免安装版解压后运行 AnyPath.exe，需要 .NET 8 Desktop Runtime。', '',
    '| 版本 | 状态 | 安装版 | 免安装版 | 校验 |', '|---|---|---|---|---|')
foreach ($folder in $versions) {
    $v = $folder.Name
    $dir = $folder.FullName
    $setup = "AnyPath-Setup-$v.exe"
    $zip = "AnyPath-Portable-$v.zip"
    $notes = Get-Content -Encoding UTF8 -LiteralPath "$dir/CHANGELOG.md" -TotalCount 1
    if (!$notes.Contains(" $v ") -or $notes -notmatch ' · (.+)$') { throw "Invalid notes for $v" }
    $status = $Matches[1]
    $hashes = @(Get-Content -Encoding UTF8 -LiteralPath "$dir/SHA256SUMS.txt" | Where-Object { $_.Trim() })
    if ($hashes.Count -ne 2) { throw "Expected two checksums for $v" }
    foreach ($name in $setup,$zip) {
        $hash = (Get-FileHash -LiteralPath "$dir/$name" -Algorithm SHA256).Hash
        if ($hashes -notcontains "$hash  $name") { throw "SHA256 mismatch: $dir/$name" }
        Write-Host "OK  $name  $hash"
    }
    if ((Get-Item -LiteralPath "$dir/$setup").Length -lt 50MB) { throw "Missing embedded runtime: $setup" }
    $lines += "| [$v]($v/CHANGELOG.md) | $status | [EXE]($v/$setup) | [ZIP]($v/$zip) | [SHA256]($v/SHA256SUMS.txt) |"
}
if ($versions.Name -contains '1.1.0') {
    $lines += @('', '旧版 1.1.0 卸载时会递归清理安装目录。卸载前请先检查目录里有没有个人文件。')
}
$lines += @('', '本页由 installer/catalog.ps1 生成，版本状态来自各目录的 CHANGELOG.md 首行。')
$index = Join-Path $Root README.md
$content = ($lines -join "`n") + "`n"
if ($Update) {
    $tmp = "$index.$([guid]::NewGuid()).tmp"
    [IO.File]::WriteAllText($tmp, $content, [Text.UTF8Encoding]::new($false))
    if (Test-Path -LiteralPath $index) { [IO.File]::Replace($tmp, $index, [System.Management.Automation.Language.NullString]::Value) }
    else { [IO.File]::Move($tmp, $index) }
}
if ([IO.File]::ReadAllText($index).Replace("`r`n","`n") -cne $content) { throw "Index out of date: $index" }
Write-Host "Verified $($versions.Count) versions in $Root"
