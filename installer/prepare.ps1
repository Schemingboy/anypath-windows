param(
    [string]$RuntimeInstaller = "windowsdesktop-runtime-8.0.28-win-x64.exe"
)

$ErrorActionPreference = "Stop"
$payload = Join-Path $PSScriptRoot "payload"
$target = Join-Path $payload $RuntimeInstaller
$expectedSha256 = "8819B8680A7A7668097BB031A856A5469159C8D6A8CFB2A6B2C0BE44E74CB0C1"
$url = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.28/windowsdesktop-runtime-8.0.28-win-x64.exe"

New-Item -ItemType Directory -Force -Path $payload | Out-Null

if (-not (Test-Path -LiteralPath $target)) {
    Write-Host "下载 .NET 8 Desktop Runtime 8.0.28..."
    Invoke-WebRequest -Uri $url -OutFile $target -UseBasicParsing
}

$hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
if ($hash -ne $expectedSha256) {
    Remove-Item -LiteralPath $target -Force
    throw "运行时安装器 SHA256 不匹配：$hash"
}

Write-Host "运行时安装器就绪：$target"
