<#
  Dynamo MCP installer window (Windows Forms, runs in Windows PowerShell 5.1).
  Started by Setup.cmd / DynamoMCP-Setup.exe. Created By TayZar.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$here    = $PSScriptRoot
$version = "1.0.0"
$credit  = "Created By TayZar"

# ------------------------------------------------------------------ what's on this PC
function Get-DynamoTargets {
    $list = @()
    foreach ($kind in @(@{ Root = "Dynamo Revit"; Label = "Dynamo for Revit" }, @{ Root = "Dynamo Core"; Label = "Dynamo Sandbox" })) {
        $root = Join-Path $env:APPDATA ("Dynamo\" + $kind.Root)
        if (-not (Test-Path $root)) { continue }
        foreach ($d in Get-ChildItem $root -Directory) {
            if ($d.Name -notmatch '^(\d+)\.(\d+)') { continue }
            $major = [int]$Matches[1]
            $list += [pscustomobject]@{
                Version   = $d.Name
                Label     = "$($kind.Label) $($d.Name)"
                Supported = ($major -eq 2 -or $major -eq 3)
                Installed = Test-Path (Join-Path $d.FullName "packages\DynamoMCP\bin\DynamoMCP.dll")
                Why       = if ($major -lt 2) { "too old (needs 2.0+)" } elseif ($major -gt 3) { "has Autodesk's own Dynamo MCP" } else { "" }
            }
        }
    }
    return $list
}

$claudeDirs = @(Join-Path $env:APPDATA "Claude") + @(Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages") -Directory -Filter "Claude_*" -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName "LocalCache\Roaming\Claude" })
$hasClaude  = @($claudeDirs | Where-Object { Test-Path $_ }).Count -gt 0
$hasNode    = [bool](Get-Command npx -ErrorAction SilentlyContinue)
$bundled    = Join-Path $here "knowledge"
$libCount   = if (Test-Path $bundled) { @(Get-ChildItem $bundled -Recurse -Filter *.md).Count } else { 0 }

# ------------------------------------------------------------------ look
$blue   = [System.Drawing.Color]::FromArgb(47, 111, 214)
$navy   = [System.Drawing.Color]::FromArgb(24, 33, 52)
$muted  = [System.Drawing.Color]::FromArgb(91, 100, 117)
$fontUI = New-Object System.Drawing.Font("Segoe UI", 9.5)
$fontB  = New-Object System.Drawing.Font("Segoe UI Semibold", 10)

$form = New-Object System.Windows.Forms.Form
$form.Text = "Dynamo MCP $version Setup - $credit"
$form.ClientSize = New-Object System.Drawing.Size(600, 746)
$form.StartPosition = "CenterScreen"
$form.FormBorderStyle = "FixedDialog"
$form.MaximizeBox = $false
$form.Font = $fontUI
$form.BackColor = [System.Drawing.Color]::White

# Header band
$header = New-Object System.Windows.Forms.Panel
$header.SetBounds(0, 0, 600, 92)
$header.BackColor = $navy
$form.Controls.Add($header)

$badge = New-Object System.Windows.Forms.Label
$badge.Text = "D"
$badge.SetBounds(24, 22, 48, 48)
$badge.BackColor = $blue
$badge.ForeColor = [System.Drawing.Color]::White
$badge.Font = New-Object System.Drawing.Font("Segoe UI", 20, [System.Drawing.FontStyle]::Bold)
$badge.TextAlign = "MiddleCenter"
$header.Controls.Add($badge)

$title = New-Object System.Windows.Forms.Label
$title.Text = "Dynamo MCP"
$title.SetBounds(86, 18, 400, 32)
$title.ForeColor = [System.Drawing.Color]::White
$title.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 17)
$header.Controls.Add($title)

$subtitle = New-Object System.Windows.Forms.Label
$subtitle.Text = "Let AI assistants read and edit your Dynamo graphs  ·  Revit 2020-2026"
$subtitle.SetBounds(88, 52, 490, 22)
$subtitle.ForeColor = [System.Drawing.Color]::FromArgb(190, 202, 222)
$header.Controls.Add($subtitle)

function New-Heading([string]$text, [int]$y) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $text
    $l.Font = $fontB
    $l.ForeColor = $navy
    $l.SetBounds(24, $y, 550, 22)
    $form.Controls.Add($l)
}

# 1. Dynamo versions
New-Heading "1   Install into these Dynamo versions" 108
$versions = New-Object System.Windows.Forms.CheckedListBox
$versions.SetBounds(24, 134, 552, 96)
$versions.CheckOnClick = $true
$versions.BorderStyle = "FixedSingle"
$form.Controls.Add($versions)
$skipNote = New-Object System.Windows.Forms.Label
$skipNote.SetBounds(24, 232, 552, 34)
$skipNote.ForeColor = $muted
$form.Controls.Add($skipNote)

function Refresh-Versions {
    $versions.Items.Clear()
    $script:targets = @(Get-DynamoTargets)
    foreach ($t in $script:targets | Where-Object Supported) {
        $suffix = if ($t.Installed) { "   (installed - will update)" } else { "" }
        [void]$versions.Items.Add($t.Label + $suffix, $true)
    }
    $skipped = @($script:targets | Where-Object { -not $_.Supported } | ForEach-Object { "$($_.Label): $($_.Why)" })
    if (@($script:targets | Where-Object Supported).Count -eq 0) {
        $skipNote.Text = "No Dynamo 2.x or 3.x found for this Windows user. Open Dynamo once, then click Refresh."
        $skipNote.ForeColor = [System.Drawing.Color]::FromArgb(168, 100, 0)
    } elseif ($skipped.Count) { $skipNote.Text = "Skipped: " + ($skipped -join ";  ") }
    else { $skipNote.Text = "" }
}

# 2. AI app
New-Heading "2   Connect an AI app" 274
$chkClaude = New-Object System.Windows.Forms.CheckBox
$chkClaude.SetBounds(24, 300, 552, 24)
if (-not $hasClaude) { $chkClaude.Text = "Connect Claude Desktop  (not installed for this user)"; $chkClaude.Enabled = $false }
elseif (-not $hasNode) { $chkClaude.Text = "Connect Claude Desktop  (needs Node.js from nodejs.org first)"; $chkClaude.Enabled = $false }
else { $chkClaude.Text = "Connect Claude Desktop  (Claude Desktop must be closed)"; $chkClaude.Checked = $true }
$form.Controls.Add($chkClaude)
$otherApps = New-Object System.Windows.Forms.Label
$otherApps.Text = "Claude Code, Cursor, VS Code: see the guide (one line each)."
$otherApps.SetBounds(42, 324, 534, 20)
$otherApps.ForeColor = $muted
$form.Controls.Add($otherApps)

# 3. Script library
New-Heading "3   Script library the AI learns from" 354
$chkLib = New-Object System.Windows.Forms.CheckBox
$chkLib.SetBounds(24, 380, 552, 24)
if ($libCount -gt 0) { $chkLib.Text = "Install the included guidance library ($libCount guides)"; $chkLib.Checked = $true }
else { $chkLib.Text = "Included library (not in this package)"; $chkLib.Enabled = $false }
$form.Controls.Add($chkLib)

$lblOwn = New-Object System.Windows.Forms.Label
$lblOwn.Text = "Also learn from my own .dyn folder (optional):"
$lblOwn.SetBounds(24, 410, 552, 20)
$form.Controls.Add($lblOwn)
$txtOwn = New-Object System.Windows.Forms.TextBox
$txtOwn.SetBounds(24, 432, 452, 24)
$form.Controls.Add($txtOwn)
$btnBrowse = New-Object System.Windows.Forms.Button
$btnBrowse.Text = "Browse..."
$btnBrowse.SetBounds(484, 431, 92, 26)
$btnBrowse.Add_Click({
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = "Choose a folder with your Dynamo .dyn scripts"
    if ($dlg.ShowDialog($form) -eq "OK") { $txtOwn.Text = $dlg.SelectedPath }
})
$form.Controls.Add($btnBrowse)

# 4. Claude chat in Dynamo
New-Heading "4   Claude chat inside Dynamo (optional)" 466
$lblChat = New-Object System.Windows.Forms.Label
$lblChat.SetBounds(24, 492, 452, 56)
$lblChat.ForeColor = $muted
$form.Controls.Add($lblChat)
$btnSignIn = New-Object System.Windows.Forms.Button
$btnSignIn.Text = "Test sign-in"
$btnSignIn.SetBounds(484, 492, 92, 28)
$form.Controls.Add($btnSignIn)
function Refresh-Chat([switch]$SignIn) {
    $c = & (Join-Path $here "check-claude.ps1") -SignIn:$SignIn
    $lines = @($c.Messages)
    if ($c.Claude -and $c.Git -and -not $SignIn) { $lines += "Uses your own Claude login (paid plan). Click Test sign-in to check it." }
    $lblChat.Text = ($lines -join "`r`n")
    $lblChat.ForeColor = if ($c.Claude -and $c.Git -and $c.SignedIn -ne $false) { [System.Drawing.Color]::FromArgb(30, 120, 60) } else { [System.Drawing.Color]::FromArgb(170, 90, 20) }
    $btnSignIn.Enabled = [bool]$c.Claude
    return $c
}
$btnSignIn.Add_Click({
    $btnSignIn.Enabled = $false
    $lblChat.Text = "Asking Claude one tiny question..."
    $form.Cursor = [System.Windows.Forms.Cursors]::WaitCursor
    try { $c = Refresh-Chat -SignIn; foreach ($m in $c.Messages) { Log $m } }
    catch { $lblChat.Text = "Check failed: " + $_.Exception.Message }
    finally { $form.Cursor = [System.Windows.Forms.Cursors]::Default; $btnSignIn.Enabled = $true }
})

# Log
$log = New-Object System.Windows.Forms.TextBox
$log.Multiline = $true
$log.ScrollBars = "Vertical"
$log.ReadOnly = $true
$log.BackColor = [System.Drawing.Color]::FromArgb(245, 247, 250)
$log.Font = New-Object System.Drawing.Font("Consolas", 9)
$log.SetBounds(24, 556, 552, 110)
$form.Controls.Add($log)
function Log([string]$s) { $log.AppendText($s + "`r`n"); [System.Windows.Forms.Application]::DoEvents() }

# Buttons and footer
$btnInstall = New-Object System.Windows.Forms.Button
$btnInstall.Text = "Install"
$btnInstall.SetBounds(384, 682, 92, 32)
$btnInstall.BackColor = $blue
$btnInstall.ForeColor = [System.Drawing.Color]::White
$btnInstall.FlatStyle = "Flat"
$btnInstall.FlatAppearance.BorderSize = 0
$btnInstall.Font = $fontB
$form.Controls.Add($btnInstall)
$form.AcceptButton = $btnInstall

$btnClose = New-Object System.Windows.Forms.Button
$btnClose.Text = "Close"
$btnClose.SetBounds(484, 682, 92, 32)
$btnClose.Add_Click({ $form.Close() })
$form.Controls.Add($btnClose)

$btnUninstall = New-Object System.Windows.Forms.Button
$btnUninstall.Text = "Uninstall"
$btnUninstall.SetBounds(24, 682, 92, 32)
$form.Controls.Add($btnUninstall)

$btnGuide = New-Object System.Windows.Forms.Button
$btnGuide.Text = "Open guide"
$btnGuide.SetBounds(124, 682, 100, 32)
$btnGuide.Add_Click({ $g = Join-Path $here "guide.html"; if (Test-Path $g) { Start-Process $g } })
$form.Controls.Add($btnGuide)

$btnRefresh = New-Object System.Windows.Forms.Button
$btnRefresh.Text = "Refresh"
$btnRefresh.SetBounds(232, 682, 80, 32)
$btnRefresh.Add_Click({ Refresh-Versions })
$form.Controls.Add($btnRefresh)

$footer = New-Object System.Windows.Forms.Label
$footer.Text = $credit
$footer.SetBounds(24, 722, 552, 20)
$footer.TextAlign = "MiddleRight"
$footer.ForeColor = $blue
$footer.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 9, [System.Drawing.FontStyle]::Italic)
$form.Controls.Add($footer)

$ver = New-Object System.Windows.Forms.Label
$ver.Text = "Version $version  ·  MIT licence"
$ver.SetBounds(24, 722, 300, 20)
$ver.ForeColor = $muted
$ver.Font = New-Object System.Drawing.Font("Segoe UI", 8.5)
$form.Controls.Add($ver)
$ver.BringToFront(); $footer.BringToFront()

# ------------------------------------------------------------------ actions
function Wait-Closed([string[]]$names, [string]$what) {
    while (@(Get-Process -Name $names -ErrorAction SilentlyContinue).Count -gt 0) {
        $r = [System.Windows.Forms.MessageBox]::Show($form, "$what is running.`n`nSave your work and close it, then click Retry.`nIgnore continues anyway.", "Dynamo MCP", "AbortRetryIgnore", "Warning")
        if ($r -eq "Abort") { return $false }
        if ($r -eq "Ignore") { return $true }
    }
    return $true
}

function Run-Script([string]$name, [hashtable]$arguments) {
    # Run one of the setup scripts and copy everything it prints into the log.
    & (Join-Path $here $name) @arguments *>&1 | ForEach-Object { Log ("  " + $_.ToString()) }
}

function Set-Busy([bool]$busy) {
    foreach ($b in $btnInstall, $btnUninstall, $btnClose, $btnRefresh) { $b.Enabled = -not $busy }
    $form.Cursor = if ($busy) { [System.Windows.Forms.Cursors]::WaitCursor } else { [System.Windows.Forms.Cursors]::Default }
}

$btnInstall.Add_Click({
    $chosen = @()
    $supported = @($script:targets | Where-Object Supported)
    for ($i = 0; $i -lt $versions.Items.Count; $i++) { if ($versions.GetItemChecked($i)) { $chosen += $supported[$i].Version } }
    if ($chosen.Count -eq 0 -and -not $chkClaude.Checked -and -not $chkLib.Checked -and -not $txtOwn.Text.Trim()) {
        [void][System.Windows.Forms.MessageBox]::Show($form, "Nothing is selected.", "Dynamo MCP"); return
    }
    Set-Busy $true
    $log.Clear()
    try {
        if ($chosen.Count -gt 0) {
            if (-not (Wait-Closed @("Revit", "DynamoSandbox") "Revit or Dynamo")) { return }
            Log "Installing into Dynamo $($chosen -join ', ')..."
            Run-Script "install.ps1" @{ Only = [string[]]$chosen }
        }
        if ($chkClaude.Checked) {
            if (Wait-Closed @("claude") "Claude Desktop") {
                Log "Connecting Claude Desktop..."
                Run-Script "connect-claude-desktop.ps1" @{}
            }
        }
        if ($chkLib.Checked -and $libCount -gt 0) {
            Log "Installing the script library..."
            $library = Join-Path $env:LOCALAPPDATA "DynamoMCP\knowledge"
            if (Test-Path $library) { Remove-Item $library -Recurse -Force }
            New-Item -ItemType Directory -Force -Path (Split-Path $library) | Out-Null
            Copy-Item $bundled $library -Recurse
            Run-Script "set-knowledge-folder.ps1" @{ Folder = $library }
        }
        Log "Updating your rules with the latest guidelines..."
        try { Run-Script "update-rules.ps1" @{} } catch { Log ("  " + $_.Exception.Message) }
        $own = $txtOwn.Text.Trim().Trim('"')
        if ($own) {
            if (Test-Path $own -PathType Container) { Log "Adding your folder..."; Run-Script "set-knowledge-folder.ps1" @{ Folder = $own } }
            else { Log "Folder not found: $own" }
        }
        Log ""
        Log "All done. Open Revit, start Dynamo, then start your AI app."
        Log "In Dynamo look for the 'Dynamo MCP' menu (Extensions, or View in older versions)."
        Log "Claude chat: Dynamo MCP > Open Claude chat... (needs Claude Code signed in, see section 4)."
        Refresh-Versions
        [void][System.Windows.Forms.MessageBox]::Show($form, "Dynamo MCP is installed.`n`nOpen Revit and Dynamo first, then your AI app, and ask:`n`"Use the dynamo tools: get_status`"`n`n$credit", "Dynamo MCP", "OK", "Information")
    } catch {
        Log ("ERROR: " + $_.Exception.Message)
        [void][System.Windows.Forms.MessageBox]::Show($form, $_.Exception.Message, "Dynamo MCP - error", "OK", "Error")
    } finally { Set-Busy $false }
})

$btnUninstall.Add_Click({
    $r = [System.Windows.Forms.MessageBox]::Show($form, "Remove Dynamo MCP from all Dynamo versions and from Claude Desktop?`n`nYour rules and script library stay in %APPDATA%\DynamoMCP and %LOCALAPPDATA%\DynamoMCP.", "Dynamo MCP", "YesNo", "Question")
    if ($r -ne "Yes") { return }
    Set-Busy $true
    $log.Clear()
    try {
        if (Wait-Closed @("Revit", "DynamoSandbox") "Revit or Dynamo") { Log "Removing from Dynamo..."; Run-Script "install.ps1" @{ Uninstall = $true } }
        if ($hasClaude -and (Wait-Closed @("claude") "Claude Desktop")) { Log "Removing from Claude Desktop..."; try { Run-Script "connect-claude-desktop.ps1" @{ Remove = $true } } catch { Log $_.Exception.Message } }
        Log "Uninstalled."
        Refresh-Versions
    } catch { Log ("ERROR: " + $_.Exception.Message) }
    finally { Set-Busy $false }
})

Refresh-Versions
try { [void](Refresh-Chat) } catch { $lblChat.Text = "Couldn't check Claude Code: " + $_.Exception.Message }
Log "Ready. Choose what to install and click Install."
[void]$form.ShowDialog()
