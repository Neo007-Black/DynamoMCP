<#
  Builds DynamoMCP for both Dynamo lines and lays out ready-to-install Dynamo packages:

    dist\Dynamo2\DynamoMCP\   (net48, Dynamo 2.x = Revit 2019-2024)
    dist\Dynamo3\DynamoMCP\   (net8.0-windows, Dynamo 3.x = Revit 2025-2026)

  Needs the .NET 8 SDK (or newer). Run from the repository root:  .\build.ps1
#>
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "src\DynamoMCP\DynamoMCP.csproj"

# Some VPNs leave IPv6 half-working: Windows PowerShell (IPv4) reaches NuGet but dotnet (IPv6 first)
# fails with "The requested address is not valid in its context". Make dotnet use IPv4.
if (-not $env:DOTNET_SYSTEM_NET_DISABLEIPV6) { $env:DOTNET_SYSTEM_NET_DISABLEIPV6 = "1" }

dotnet build $proj -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$dist = Join-Path $root "dist"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

$lines = @{ "Dynamo2" = "net48"; "Dynamo3" = "net8.0-windows" }
foreach ($line in $lines.Keys) {
    $tfm = $lines[$line]
    $pkg = Join-Path $dist "$line\DynamoMCP"
    New-Item -ItemType Directory -Force -Path (Join-Path $pkg "bin"), (Join-Path $pkg "extra") | Out-Null
    Copy-Item (Join-Path $root "package\pkg.json") $pkg
    Copy-Item (Join-Path $root "package\extra\*") (Join-Path $pkg "extra")
    Copy-Item (Join-Path $root "src\DynamoMCP\bin\$Configuration\$tfm\DynamoMCP.dll") (Join-Path $pkg "bin")
    if ($line -eq "Dynamo3") {
        # The .NET 8 build only loads in Dynamo 3.x, so say so in its package header.
        $json = Get-Content (Join-Path $pkg "pkg.json") -Raw | ConvertFrom-Json
        $json.engine_version = "3.0.0"
        $json | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $pkg "pkg.json") -Encoding UTF8
    }
    Write-Host "Package ready: $pkg"
}
