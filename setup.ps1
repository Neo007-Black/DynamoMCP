<#
  Dynamo MCP setup for Revit 2020-2026 (Dynamo 2.x and 3.x).
  Run through Setup.cmd (double-click) or DynamoMCP-Setup.exe.

    Setup.cmd              install / update, then optional Claude Desktop connection and script folder
    Setup.cmd -Uninstall   remove it again
#>
param([switch]$Uninstall)
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$Host.UI.RawUI.WindowTitle = "Dynamo MCP setup"

function Say([string]$text, [string]$color = "Gray") { Write-Host $text -ForegroundColor $color }
function Ask([string]$question, [bool]$default = $true) {
    $hint = if ($default) { "[Y/n]" } else { "[y/N]" }
    $a = Read-Host "$question $hint"
    if ([string]::IsNullOrWhiteSpace($a)) { return $default }
    return $a.Trim().ToLower().StartsWith("y")
}
function Wait-Closed([string[]]$names, [string]$what) {
    while ($true) {
        $running = @(Get-Process -Name $names -ErrorAction SilentlyContinue)
        if ($running.Count -eq 0) { return }
        Say "$what is running. Please close it (save your work first), then press Enter. Type S to skip." "Yellow"
        if ((Read-Host).Trim().ToUpper() -eq "S") { return }
    }
}

Say ""
Say "  Dynamo MCP 1.0.0" "Cyan"
Say "  Lets AI assistants (Claude, Cursor, VS Code) read and edit your Dynamo graphs." "Cyan"
Say "  For Dynamo 2.x / 3.x = Revit 2020-2026 (and Revit 2019 with Dynamo 2.0)." "Cyan"
Say "  Created By TayZar" "DarkCyan"
Say ""

if ($Uninstall) {
    Wait-Closed @("Revit", "DynamoSandbox") "Revit or Dynamo"
    & (Join-Path $here "install.ps1") -Uninstall
    if (Ask "Also remove Dynamo MCP from Claude Desktop?") {
        Wait-Closed @("claude") "Claude Desktop"
        try { & (Join-Path $here "connect-claude-desktop.ps1") -Remove } catch { Say $_.Exception.Message "Yellow" }
    }
    Say ""
    Say "Done. Your rules file (%APPDATA%\DynamoMCP\rules.json) was kept; delete that folder too if you like." "Green"
    return
}

# ---------------------------------------------------------------- 1. install into Dynamo
Say "Step 1 of 3: install into Dynamo" "White"
Wait-Closed @("Revit", "DynamoSandbox") "Revit or Dynamo"
& (Join-Path $here "install.ps1")
Say ""

# ---------------------------------------------------------------- 2. Claude Desktop
Say "Step 2 of 3: connect Claude Desktop (optional)" "White"
$claudeDirs = @(Join-Path $env:APPDATA "Claude") + @(Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages") -Directory -Filter "Claude_*" -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName "LocalCache\Roaming\Claude" })
$hasClaude = @($claudeDirs | Where-Object { Test-Path $_ }).Count -gt 0
if (-not $hasClaude) {
    Say "Claude Desktop isn't installed for this user; skipping. (Other AI apps: see the guide.)" "DarkGray"
} elseif (Ask "Add Dynamo MCP to Claude Desktop?") {
    if (-not (Get-Command npx -ErrorAction SilentlyContinue)) {
        if (Test-Path (Join-Path $here "tools\node-win-x64.zip")) { & (Join-Path $here "install-tools.ps1") -Node }
        else { Say "Claude Desktop needs Node.js: install the LTS from https://nodejs.org, then run Setup again." "Yellow" }
    }
    if (Get-Command npx -ErrorAction SilentlyContinue) {
        Wait-Closed @("claude") "Claude Desktop"
        & (Join-Path $here "connect-claude-desktop.ps1")
    }
}
Say ""

# ---------------------------------------------------------------- 3. knowledge folder
Say "Step 3 of 3: script library" "White"
$bundled = Join-Path $here "knowledge"
if (Test-Path $bundled) {
    # The example library that ships with this setup: copied to a lasting place and indexed automatically.
    $library = Join-Path $env:LOCALAPPDATA "DynamoMCP\knowledge"
    if (Test-Path $library) { Remove-Item $library -Recurse -Force }
    New-Item -ItemType Directory -Force -Path (Split-Path $library) | Out-Null
    Copy-Item $bundled $library -Recurse
    $count = @(Get-ChildItem $library -Recurse -Filter *.md).Count
    & (Join-Path $here "set-knowledge-folder.ps1") $library | Out-Null
    Say "Added the included library of $count guides; the AI checks them before building." "Green"
}
Say "If you keep .dyn scripts in a folder, the AI can learn from them before building new ones." "DarkGray"
$folder = Read-Host "Folder with your .dyn scripts (press Enter to skip)"
$folder = $folder.Trim().Trim('"')
if ($folder) {
    if (Test-Path $folder -PathType Container) { & (Join-Path $here "set-knowledge-folder.ps1") $folder }
    else { Say "Folder not found: $folder (you can add it later with set-knowledge-folder.ps1)" "Yellow" }
}

# ---------------------------------------------------------------- rules + Claude chat
Say ""
try { & (Join-Path $here "update-rules.ps1") } catch { Say $_.Exception.Message "Yellow" }
Say ""
Say "Claude chat inside Dynamo (optional)" "White"
try {
    $c = & (Join-Path $here "check-claude.ps1")
    foreach ($m in $c.Messages) { Say "  $m" $(if ($m -match "not found") { "Yellow" } else { "Gray" }) }
    if ((-not $c.Git -or -not $c.Claude) -and (Ask "Install what's missing for the Claude chat now?")) {
        if (-not $c.Git) {
            if (Test-Path (Join-Path $here "tools\PortableGit-64-bit.7z.exe")) { & (Join-Path $here "install-tools.ps1") -Git }
            elseif (Get-Command winget -ErrorAction SilentlyContinue) { winget install --id Git.Git -e --source winget --silent --accept-package-agreements --accept-source-agreements }
            else { Say "  winget isn't available: install Git from https://git-scm.com/download/win" "Yellow" }
        }
        if (-not $c.Claude) { powershell -NoProfile -ExecutionPolicy Bypass -Command "irm https://claude.ai/install.ps1 | iex" }
        $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User") + ";" + (Join-Path $env:USERPROFILE ".local\bin")
        $c = & (Join-Path $here "check-claude.ps1")
        foreach ($m in $c.Messages) { Say "  $m" }
        if ($c.Claude -and (Ask "Sign in to Claude now? (a Claude window opens; choose 'Claude account with subscription', then /exit)")) {
            Start-Process -FilePath "cmd.exe" -ArgumentList "/k title Sign in to Claude && `"$($c.Claude)`""
        }
    }
    if ($c.Claude -and (Ask "Test that Claude Code is signed in? (one tiny request on your plan)" $false)) {
        $c = & (Join-Path $here "check-claude.ps1") -SignIn
        foreach ($m in $c.Messages) { if ($m -like "Sign-in*" -or $m -like "Fix*") { Say "  $m" $(if ($c.SignedIn) { "Green" } else { "Yellow" }) } }
    }
} catch { Say $_.Exception.Message "Yellow" }

# ---------------------------------------------------------------- done
Say ""
Say "All done." "Green"
Say "  1. Open Revit and start Dynamo. Look for 'Dynamo MCP' under Extensions (or View in older Dynamo)."
Say "  2. Start Claude Desktop (or your AI app) and try: 'Use the dynamo tools: get_status'."
Say "     Or chat inside Dynamo: Dynamo MCP > Open Claude chat..."
Say "  Claude Code users:  claude mcp add --transport http dynamo http://localhost:3963/mcp"
Say ""
$guide = Join-Path $here "guide.html"
if ((Test-Path $guide) -and (Ask "Open the step-by-step guide?")) { Start-Process $guide }
