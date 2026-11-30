<#
  Adds Dynamo MCP to Claude Desktop (or removes it with -Remove).
  Keeps every other setting, and saves a backup of the old file first.

    .\connect-claude-desktop.ps1             # port 3963
    .\connect-claude-desktop.ps1 -Port 3964  # e.g. a second Revit version
    .\connect-claude-desktop.ps1 -Remove

  Claude Desktop talks to local servers over stdio, so the entry runs the small 'mcp-remote' bridge
  (via npx, needs Node.js) that forwards to http://localhost:<port>/mcp.
#>
param([int]$Port = 3963, [string]$Name = "dynamo", [switch]$Remove)
$ErrorActionPreference = "Stop"

$bundledNode = Join-Path $env:LOCALAPPDATA "DynamoMCP\tools\node"
if (-not $Remove -and -not (Get-Command npx -ErrorAction SilentlyContinue) -and (Test-Path (Join-Path $bundledNode "npx.cmd"))) {
    $env:Path = "$bundledNode;$env:Path"   # the copy the Dynamo MCP setup installed
}
if (-not $Remove -and -not (Get-Command npx -ErrorAction SilentlyContinue)) {
    throw "npx wasn't found. Install Node.js LTS from https://nodejs.org and run this again."
}

# Classic installer and Microsoft Store (MSIX) installs keep the file in different places.
$candidates = @(Join-Path $env:APPDATA "Claude\claude_desktop_config.json")
$candidates += Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages") -Directory -Filter "Claude_*" -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName "LocalCache\Roaming\Claude\claude_desktop_config.json" }
$targets = @($candidates | Where-Object { Test-Path (Split-Path $_) })
if ($targets.Count -eq 0) {
    $targets = @($candidates[0])
    New-Item -ItemType Directory -Force -Path (Split-Path $targets[0]) | Out-Null
}

$utf8 = New-Object System.Text.UTF8Encoding $false   # no BOM: Claude Desktop's JSON reader rejects it

foreach ($path in $targets) {
    if (Test-Path $path) {
        $backup = "$path.bak-" + (Get-Date -Format "yyyyMMdd-HHmmss")
        Copy-Item $path $backup
        $raw = [System.IO.File]::ReadAllText($path)
        $cfg = if ($raw.Trim()) { $raw | ConvertFrom-Json } else { [pscustomobject]@{} }
    } else {
        $backup = $null
        $cfg = [pscustomobject]@{}
    }

    if (-not $cfg.PSObject.Properties["mcpServers"]) {
        $cfg | Add-Member -NotePropertyName mcpServers -NotePropertyValue ([pscustomobject]@{})
    }

    if ($Remove) {
        $cfg.mcpServers.PSObject.Properties.Remove($Name)
        $what = "Removed '$Name' from"
    } else {
        # Dynamo MCP's access token (made here if Dynamo hasn't made it yet). mcp-remote sends it as a header;
        # it goes through an env value because Windows mangles spaces inside args.
        $tokenFile = Join-Path $env:APPDATA "DynamoMCP\token.txt"
        $token = if (Test-Path $tokenFile) { (Get-Content $tokenFile -Raw).Trim() } else { "" }
        if ($token.Length -lt 32) {
            $bytes = New-Object byte[] 32
            [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
            $token = -join ($bytes | ForEach-Object { $_.ToString("x2") })
            New-Item -ItemType Directory -Force -Path (Split-Path $tokenFile) | Out-Null
            [System.IO.File]::WriteAllText($tokenFile, $token, (New-Object System.Text.UTF8Encoding $false))
        }
        $entry = [pscustomobject]@{
            command = "cmd"
            args    = @("/c", "npx", "-y", "mcp-remote", "http://localhost:$Port/mcp", "--header", "Authorization:`${AUTH_HEADER}")
            env     = [pscustomobject]@{ AUTH_HEADER = "Bearer $token" }
        }
        $cfg.mcpServers | Add-Member -NotePropertyName $Name -NotePropertyValue $entry -Force
        $what = "Added '$Name' (http://localhost:$Port/mcp) to"
    }

    [System.IO.File]::WriteAllText($path, ($cfg | ConvertTo-Json -Depth 32), $utf8)
    Write-Host "$what $path" -ForegroundColor Green
    if ($backup) { Write-Host "  backup: $backup" -ForegroundColor DarkGray }
}

Write-Host ""
Write-Host "Now quit Claude Desktop completely (right-click its tray icon > Quit) and start it again."
Write-Host "Open Dynamo first; then 'dynamo' appears under the tools/connectors button in a new chat."
