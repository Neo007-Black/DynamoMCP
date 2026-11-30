<#
  Collects what's needed to see why Dynamo MCP didn't load, into diagnose.txt next to this script.
  Run it while Dynamo is OPEN in Revit:   .\diagnose.ps1
#>
$out = Join-Path $PSScriptRoot "diagnose.txt"
$lines = New-Object System.Collections.Generic.List[string]
function Add([string]$s) { $lines.Add($s) }

Add "== Dynamo settings folders and DynamoMCP installs"
foreach ($root in @("$env:APPDATA\Dynamo\Dynamo Revit", "$env:APPDATA\Dynamo\Dynamo Core")) {
    if (-not (Test-Path $root)) { Add "missing: $root"; continue }
    foreach ($v in Get-ChildItem $root -Directory) {
        $pkg = Join-Path $v.FullName "packages\DynamoMCP"
        Add ("{0}  installed={1}" -f $v.FullName, (Test-Path (Join-Path $pkg "bin\DynamoMCP.dll")))
        if (Test-Path $pkg) { Get-ChildItem $pkg -Recurse -File | ForEach-Object { Add ("    " + $_.FullName.Substring($pkg.Length) + "  " + $_.Length) } }
    }
}

Add ""
Add "== Dynamo 2.0 settings (package folders)"
$settings = "$env:APPDATA\Dynamo\Dynamo Revit\2.0\DynamoSettings.xml"
if (Test-Path $settings) { Select-String -Path $settings -Pattern "CustomPackageFolders","<string>","PackageDirectoriesToUninstall","DisableBuiltin" | ForEach-Object { Add $_.Line.Trim() } } else { Add "no $settings" }

Add ""
Add "== Dynamo program folders"
foreach ($p in @("C:\Program Files\Dynamo\Dynamo Core", "C:\Program Files\Dynamo\Dynamo Revit", "C:\Program Files\Autodesk\Revit 2019\AddIns\DynamoForRevit")) {
    if (Test-Path $p) {
        Add "exists: $p"
        Get-ChildItem $p -Directory -ErrorAction SilentlyContinue | ForEach-Object { Add "    $($_.Name)" }
        Get-ChildItem $p -Recurse -Filter "DynamoCore.dll" -ErrorAction SilentlyContinue | Select-Object -First 5 | ForEach-Object { Add ("    DynamoCore.dll: " + $_.FullName + "  v" + $_.VersionInfo.FileVersion) }
        Get-ChildItem $p -Recurse -Directory -Filter "viewExtensions" -ErrorAction SilentlyContinue | Select-Object -First 5 | ForEach-Object { Add ("    viewExtensions: " + $_.FullName) }
    }
}

Add ""
Add "== Latest Dynamo logs (lines about packages, extensions, MCP, errors)"
foreach ($root in @("$env:APPDATA\Dynamo\Dynamo Revit", "$env:APPDATA\Dynamo\Dynamo Core")) {
    if (-not (Test-Path $root)) { continue }
    $logs = Get-ChildItem $root -Recurse -Filter "*.txt" -ErrorAction SilentlyContinue | Where-Object { $_.DirectoryName -like "*Logs*" } | Sort-Object LastWriteTime -Descending | Select-Object -First 2
    foreach ($log in $logs) {
        Add "--- $($log.FullName)  ($($log.LastWriteTime))"
        Get-Content $log.FullName -ErrorAction SilentlyContinue | Select-String -Pattern "MCP","xtension","DynamoMCP","ackage","rror","xception","Dynamo Core Version","version" | Select-Object -First 120 | ForEach-Object { Add $_.Line }
    }
}

Add ""
Add "== Is the server answering?"
foreach ($port in 3963..3966) {
    try { $r = Invoke-WebRequest "http://localhost:$port/" -UseBasicParsing -TimeoutSec 2; Add "port ${port}: $($r.StatusCode) $($r.Content)" }
    catch { Add "port ${port}: no answer" }
}

$lines | Set-Content $out -Encoding UTF8
Write-Host "Saved $out - tell Claude it's ready."
