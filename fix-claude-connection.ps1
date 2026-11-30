<#
  Finds the Claude Desktop settings file that holds your local connectors (the one with "Revit Connector")
  and adds the Dynamo MCP entry to that same file. Writes a report to claude-connection.txt (names and
  paths only, no account details). Run it with Claude Desktop quit:   .\fix-claude-connection.ps1
#>
param([int]$Port = 3963)
$ErrorActionPreference = "Stop"
$report = Join-Path $PSScriptRoot "claude-connection.txt"
$lines = New-Object System.Collections.Generic.List[string]

# Every place Claude Desktop versions have kept claude_desktop_config.json.
$candidates = @(
    (Join-Path $env:APPDATA "Claude\claude_desktop_config.json"),
    (Join-Path $env:LOCALAPPDATA "Claude\claude_desktop_config.json"),
    (Join-Path $env:LOCALAPPDATA "AnthropicClaude\claude_desktop_config.json")
)
$candidates += Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages") -Directory -Filter "*Claude*" -ErrorAction SilentlyContinue |
    ForEach-Object { Get-ChildItem $_.FullName -Recurse -Filter "claude_desktop_config.json" -ErrorAction SilentlyContinue } |
    ForEach-Object { $_.FullName }
$candidates = $candidates | Select-Object -Unique

$running = @(Get-Process -Name "claude" -ErrorAction SilentlyContinue).Count -gt 0
$lines.Add("Claude Desktop running: $running")
$target = $null
foreach ($c in $candidates) {
    if (-not (Test-Path $c)) { $lines.Add("missing: $c"); continue }
    $names = @()
    try {
        $cfg = Get-Content $c -Raw | ConvertFrom-Json
        if ($cfg.PSObject.Properties["mcpServers"]) { $names = @($cfg.mcpServers.PSObject.Properties.Name) }
    } catch { $lines.Add("unreadable: $c ($($_.Exception.Message))"); continue }
    $lines.Add(("found:   {0}  (modified {1})  servers: {2}" -f $c, (Get-Item $c).LastWriteTime, ($names -join ", ")))
    if ($names -contains "Revit Connector" -and -not $target) { $target = $c }
}
if (-not $target) { $target = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1 }

if ($running) {
    $lines.Add("NOT CHANGED: quit Claude Desktop first (tray icon > Quit), then run this again.")
} elseif ($target) {
    Copy-Item $target "$target.bak-$(Get-Date -Format yyyyMMdd-HHmmss)"
    $cfg = Get-Content $target -Raw | ConvertFrom-Json
    if (-not $cfg.PSObject.Properties["mcpServers"]) { $cfg | Add-Member -NotePropertyName mcpServers -NotePropertyValue ([pscustomobject]@{}) }
    $entry = [pscustomobject]@{ command = "cmd"; args = @("/c", "npx", "-y", "mcp-remote", "http://localhost:$Port/mcp") }
    $cfg.mcpServers | Add-Member -NotePropertyName "dynamo" -NotePropertyValue $entry -Force
    [IO.File]::WriteAllText($target, ($cfg | ConvertTo-Json -Depth 32), (New-Object Text.UTF8Encoding $false))
    $lines.Add("ADDED 'dynamo' to: $target")
} else {
    $lines.Add("No Claude Desktop settings file found.")
}
$lines.Add("npx available: " + [bool](Get-Command npx -ErrorAction SilentlyContinue))
$lines | Set-Content $report -Encoding UTF8
$lines | ForEach-Object { Write-Host $_ }
Write-Host ""
Write-Host "Now start Claude Desktop; 'dynamo' should appear under Settings > Connectors."
