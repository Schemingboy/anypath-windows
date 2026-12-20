# Build and verify a local release. Run installer/package.ps1 -OutputRoot <dir> -Makensis <exe>.
# Use a fresh staging directory so a failed build cannot replace a known release.
param(
    [Parameter(Mandatory)][string]$OutputRoot,
    [string]$Makensis,
    [string]$Dotnet = 'dotnet',
    [switch]$PortableOnly
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$v = (Select-Xml -Path "$repo/AnyPath.csproj" -XPath '//Version').Node.InnerText
if ($v -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid version $v" }
$dest = Join-Path $root $v
if (Test-Path -LiteralPath $dest) { throw "Version already exists: $dest" }
if (!$PortableOnly -and (!$Makensis -or !(Test-Path -LiteralPath $Makensis -PathType Leaf))) { throw 'Missing makensis.exe' }
$notes = Get-Content -LiteralPath "$repo/RELEASE_NOTES.md" -Encoding UTF8
if ($notes[0] -ne "## AnyPath for Windows v$v") { throw "Update RELEASE_NOTES.md for $v" }
if (!$PortableOnly -and (Test-Path "$root/README.md")) { & "$PSScriptRoot/catalog.ps1" -Root $root }
$stage = Join-Path $root ('.staging-' + [guid]::NewGuid().ToString('N'))
$dist = "$stage/dist"
$out = "$stage/$v"
$null = New-Item -ItemType Directory -Path $dist,$out
$oldTmp = $env:TMP
$oldTemp = $env:TEMP
Push-Location $repo
try {
    $env:TEMP = $env:TMP = $stage
    & $Dotnet build AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false
    if ($LASTEXITCODE) { throw 'Build failed' }
    & $Dotnet run --project tests/AnyPath.SelfTest/AnyPath.SelfTest.csproj -c Release
    if ($LASTEXITCODE) { throw 'SelfTest failed' }
    & $Dotnet publish AnyPath.csproj -c Release --no-build -p:SelfContained=false -p:PublishSingleFile=false -o $dist
    if ($LASTEXITCODE) { throw 'Publish failed' }
    Copy-Item -LiteralPath LICENSE,THIRD_PARTY_NOTICES.md -Destination $dist
    if ((Get-Item "$dist/AnyPath.dll").VersionInfo.FileVersion -ne "$v.0") { throw 'FileVersion mismatch' }
    $zip = "AnyPath-Portable-$v.zip"
    Compress-Archive -Path "$dist/*" -DestinationPath "$out/$zip"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead("$out/$zip")
    try {
        $expected = 'AnyPath.exe','AnyPath.dll','AnyPath.deps.json','AnyPath.runtimeconfig.json','LICENSE','THIRD_PARTY_NOTICES.md'
        if (Compare-Object $expected @($archive.Entries.FullName)) { throw 'Unexpected package contents' }
        foreach ($entry in $archive.Entries) {
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash "$dist/$($entry.Name)").Hash) { throw "ZIP mismatch: $($entry.Name)" }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    if (!$PortableOnly) {
        & "$PSScriptRoot/prepare.ps1"
        $setup = "AnyPath-Setup-$v.exe"
        & $Makensis /V2 "/DAPP_VERSION=$v" "/DAPP_DIR=$dist" "/DOUTPUT_FILE=$out/$setup" "$PSScriptRoot/AnyPath.nsi"
        if ($LASTEXITCODE -or (Get-Item "$out/$setup").VersionInfo.FileVersion -ne $v) { throw 'NSIS failed or version mismatch' }
        @($setup,$zip) | ForEach-Object { "$((Get-FileHash "$out/$_").Hash)  $_" } | Set-Content -Encoding ASCII "$out/SHA256SUMS.txt"
        $notes[0] = "# AnyPath $v · 本地试用"
        $notes | Set-Content -Encoding UTF8 "$out/CHANGELOG.md"
        & "$PSScriptRoot/catalog.ps1" -Root $stage -Update
    }
    [IO.Directory]::Move($out,$dest)
    if (!$PortableOnly) { & "$PSScriptRoot/catalog.ps1" -Root $root -Update }
    Write-Host "Built $dest"
} finally {
    $env:TMP = $oldTmp
    $env:TEMP = $oldTemp
    Pop-Location
    if ([IO.Path]::GetDirectoryName($stage) -eq $root.TrimEnd('\') -and [IO.Path]::GetFileName($stage) -match '^\.staging-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
