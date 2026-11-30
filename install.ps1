<#
  Installs (or removes) the DynamoMCP package for every Dynamo 2.x / 3.x found for this Windows user:

    %APPDATA%\Dynamo\Dynamo Revit\<version>\packages\DynamoMCP
    %APPDATA%\Dynamo\Dynamo Core\<version>\packages\DynamoMCP     (Dynamo Sandbox)

  Dynamo 2.x gets the .NET Framework build, 3.x the .NET 8 build. Dynamo 4.x and later are skipped:
  they ship Autodesk's own Dynamo MCP.

  Usage (close Revit/Dynamo first):
    .\install.ps1                 # install from .\dist (run .\build.ps1 first) or from the folder this script is in
    .\install.ps1 -Uninstall
    .\install.ps1 -Only "2.19","3.3"
#>
param(
    [switch]$Uninstall,
    [string[]]$Only = @()
)
$ErrorActionPreference = "Stop"

$here = $PSScriptRoot
$sources = @{
    "2" = @((Join-Path $here "dist\Dynamo2\DynamoMCP"), (Join-Path $here "Dynamo2\DynamoMCP"))
    "3" = @((Join-Path $here "dist\Dynamo3\DynamoMCP"), (Join-Path $here "Dynamo3\DynamoMCP"))
}

function Find-Source([string]$major) {
    foreach ($s in $sources[$major]) { if (Test-Path (Join-Path $s "bin\DynamoMCP.dll")) { return $s } }
    return $null
}

$roots = @(
    (Join-Path $env:APPDATA "Dynamo\Dynamo Revit"),
    (Join-Path $env:APPDATA "Dynamo\Dynamo Core")
) | Where-Object { Test-Path $_ }

if ($roots.Count -eq 0) { Write-Warning "No Dynamo settings folders found under $env:APPDATA\Dynamo. Start Dynamo once, then run this again."; exit 1 }

$done = 0
foreach ($root in $roots) {
    foreach ($verDir in Get-ChildItem $root -Directory) {
        $ver = $verDir.Name
        if ($ver -notmatch '^(\d+)\.(\d+)') { continue }
        $major = $Matches[1]
        if ($Only.Count -gt 0 -and $Only -notcontains $ver) { continue }
        if ([int]$major -lt 2) {
            Write-Host "Skipping $($verDir.FullName): Dynamo $ver is too old (Dynamo MCP needs 2.0 or later)." -ForegroundColor DarkGray
            continue
        }
        if ([int]$major -gt 3) {
            Write-Host "Skipping $($verDir.FullName): this is Dynamo 4 or later (Revit 2027+), which has Autodesk's own Dynamo MCP." -ForegroundColor DarkGray
            continue
        }
        $target = Join-Path $verDir.FullName "packages\DynamoMCP"
        if ($Uninstall) {
            if (Test-Path $target) { Remove-Item $target -Recurse -Force; Write-Host "Removed $target"; $done++ }
            continue
        }
        $src = Find-Source $major
        if (-not $src) { Write-Warning "No Dynamo $major.x build found next to this script. Run .\build.ps1 first."; continue }
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item $src $target -Recurse
        # Files downloaded from the internet are blocked by Windows; .NET refuses to load blocked DLLs.
        Get-ChildItem $target -Recurse -File | Unblock-File
        Write-Host "Installed into $target" -ForegroundColor Green
        $done++
    }
}

if ($done -eq 0) { Write-Warning "Nothing was changed." }
elseif (-not $Uninstall) {
    Write-Host ""
    Write-Host "Start Revit, open Dynamo, and look for 'Dynamo MCP' in the menu bar."
    Write-Host "MCP endpoint: http://localhost:3963/mcp (3964, 3965... if several Dynamo windows are open)."
}
