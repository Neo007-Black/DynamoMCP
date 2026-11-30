<#
  Downloads the portable Git for Windows and Node.js that the Setup.exe carries (Created By TayZar).
  Used by make-release.ps1; files are cached in tools-cache\ (not committed).
    tools-cache\PortableGit-64-bit.7z.exe   Git for Windows, portable (Claude Code on Windows needs its bash)
    tools-cache\node-win-x64.zip            Node.js LTS (only for connecting Claude Desktop through mcp-remote)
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

$node = Join-Path $cache "node-win-x64.zip"
if ($Force -or -not (Test-Path $node)) {
    $index = Invoke-RestMethod -Uri "https://nodejs.org/dist/index.json" -Headers $headers
    $lts = $index | Where-Object { $_.lts -and ($_.files -contains "win-x64-zip") } | Select-Object -First 1
    if (-not $lts) { throw "Couldn't find the current Node.js LTS." }
    $url = "https://nodejs.org/dist/$($lts.version)/node-$($lts.version)-win-x64.zip"
    Write-Host "Downloading Node.js $($lts.version)..."
    Invoke-WebRequest -Uri $url -OutFile $node -Headers $headers
    Set-Content -Path (Join-Path $cache "node-version.txt") -Value $lts.version
}

Write-Host "Tools ready in $cache" -ForegroundColor Green
