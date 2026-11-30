<#
  Downloads the portable Git for Windows that the Setup.exe carries (Created By TayZar).
  Used by make-release.ps1; files are cached in tools-cache\ (not committed).
    tools-cache\PortableGit-64-bit.7z.exe   Git for Windows, portable (Claude Code on Windows needs its bash)
#>
param([switch]$Force)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$cache = Join-Path $PSScriptRoot "tools-cache"
New-Item -ItemType Directory -Force -Path $cache | Out-Null
$headers = @{ "User-Agent" = "DynamoMCP-build" }

$git = Join-Path $cache "PortableGit-64-bit.7z.exe"
if ($Force -or -not (Test-Path $git)) {
    $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/git-for-windows/git/releases/latest" -Headers $headers
    $asset = $rel.assets | Where-Object { $_.name -match '^PortableGit-.*-64-bit\.7z\.exe$' } | Select-Object -First 1
    if (-not $asset) { throw "No PortableGit 64-bit asset in the latest Git for Windows release." }
    Write-Host "Downloading $($asset.name)..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $git -Headers $headers
    Set-Content -Path (Join-Path $cache "git-version.txt") -Value $rel.tag_name
}

Write-Host "Tools ready in $cache" -ForegroundColor Green
