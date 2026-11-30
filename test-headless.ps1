<#
  Dynamo MCP chat panel - step 2: headless Claude test.      Created By TayZar
  Checks that the Claude CLI (signed in with your own Claude account) can be driven by a program:
    1. claude is installed
    2. the Dynamo MCP server answers
    3. one-shot JSON call that reads your Dynamo rules through MCP
    4. --resume keeps the conversation going
    5. stream-json gives live events (text arrives piece by piece)
  Open Revit + Dynamo first, then run:   .\test-headless.ps1      (options: -Model haiku  -Port 3963)
  Nothing in Dynamo is changed (only read tools are allowed). The report is saved next to this
  script and copied to the clipboard - paste it into the chat.
  Note: these calls count against your plan's usage (claude -p), about 3 short requests.
#>
param([string]$Model = "sonnet", [int]$Port = 3963, [int]$TimeoutSec = 180)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$work = Join-Path $env:TEMP ("dynamo-chat-test-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $work | Out-Null
$report = New-Object System.Collections.Generic.List[string]

function Say($text, $color = "Gray") { Write-Host $text -ForegroundColor $color; $report.Add([string]$text) }
function Utf8($path, $text) { [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding $false)) }

function Finish {
    $path = Join-Path $here "test-headless-result.txt"
    try { Utf8 $path (($report -join "`r`n") + "`r`n") } catch { }
    try { Set-Clipboard -Value ($report -join "`r`n") } catch { }
    Write-Host ""
    Write-Host "Report saved to $path and copied to the clipboard. Paste it into the chat." -ForegroundColor Cyan
    exit 0
}

function Find-Claude {
    $c = Get-Command claude -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($c) {
        $p = $c.Source
        if ($p -like "*.ps1") { $cmd = [IO.Path]::ChangeExtension($p, ".cmd"); if (Test-Path $cmd) { $p = $cmd } }
        return $p
    }
    $d = Join-Path $env:USERPROFILE ".local\bin\claude.exe"
    if (Test-Path $d) { return $d }
    return $null
}

function Hint($text) {
    if ($text -match "login|logged in|authenticat|expired|sign in|credential") { return "Hint: run  claude  then  /login  and sign in with your Claude account (see the login guide)." }
    if ($text -match "limit|quota|credit") { return "Hint: a usage limit message - wait, or try -Model haiku." }
    if ($text -match "upgrade|plan") { return "Hint: Claude Code needs a paid plan (Pro, Max, Team or Enterprise)." }
    return ""
}

# Reads whole new lines from a growing file; each line is a JSON event (stream-json).
function Read-NewLines($file, $pos, $sw, $events) {
    $fs = [IO.File]::Open($file, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        if ($fs.Length -le $pos) { return $pos }
        $fs.Seek($pos, [IO.SeekOrigin]::Begin) | Out-Null
        $buf = New-Object byte[] ($fs.Length - $pos)
        $n = $fs.Read($buf, 0, $buf.Length)
        $last = [Array]::LastIndexOf($buf, [byte]10, $n - 1)
        if ($last -lt 0) { return $pos }
        $text = [Text.Encoding]::UTF8.GetString($buf, 0, $last + 1)
        foreach ($line in ($text -split "`n")) {
            if ($line.Trim() -eq "") { continue }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            $events.Add(@{ t = $sw.Elapsed.TotalSeconds; o = $o })
        }
        return ($pos + $last + 1)
    } finally { $fs.Dispose() }
}

# Runs claude with the prompt on stdin (UTF-8 file), output to files, with a timeout.
function Run-Claude([string]$name, [string]$cliArgs, [string]$prompt, [bool]$live = $false) {
    $pf = Join-Path $work "$name-prompt.txt"
    $of = Join-Path $work "$name-out.txt"
    $ef = Join-Path $work "$name-err.txt"
    $bf = Join-Path $work "$name.cmd"
    Utf8 $pf $prompt
    Utf8 $of ""
    Utf8 $ef ""
    Utf8 $bf ("@echo off`r`nchcp 65001 >nul`r`ncall `"$script:claude`" $cliArgs < `"$pf`" > `"$of`" 2> `"$ef`"`r`n")
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = Start-Process -FilePath $bf -WindowStyle Hidden -PassThru
    $null = $proc.Handle
    $events = New-Object System.Collections.Generic.List[object]
    $pos = 0
    $timedOut = $false
    while (-not $proc.HasExited) {
        if ($sw.Elapsed.TotalSeconds -gt $TimeoutSec) { & taskkill /PID $proc.Id /T /F | Out-Null; $timedOut = $true; break }
        if ($live) { $pos = Read-NewLines $of $pos $sw $events }
        Start-Sleep -Milliseconds 100
    }
    $sw.Stop()
    if ($live) { $pos = Read-NewLines $of $pos $sw $events }
    [pscustomobject]@{
        Out      = [IO.File]::ReadAllText($of, [Text.Encoding]::UTF8)
        Err      = [IO.File]::ReadAllText($ef, [Text.Encoding]::UTF8)
        Seconds  = $sw.Elapsed.TotalSeconds
        Exit     = $(if ($timedOut) { -1 } else { $proc.ExitCode })
        TimedOut = $timedOut
        Events   = $events
    }
}

function Parse-Result($text) {
    $o = $text | ConvertFrom-Json
    if ($o -is [array]) {
        $r = @($o | Where-Object { $_.type -eq "result" })
        if ($r.Count -eq 0) { return $null }
        return $r[$r.Count - 1]
    }
    return $o
}

function Show-Call($title, $run) {
    if ($run.TimedOut) { Say "  FAIL: timed out after $TimeoutSec s" "Red"; return $null }
    $res = $null
    try { $res = Parse-Result $run.Out } catch { }
    if (-not $res) {
        Say "  FAIL: no JSON result (exit $($run.Exit))" "Red"
        if ($run.Err.Trim()) { Say ("  stderr: " + $run.Err.Trim()) "Yellow" }
        if ($run.Out.Trim()) { Say ("  stdout: " + $run.Out.Trim().Substring(0, [Math]::Min(400, $run.Out.Trim().Length))) "Yellow" }
        $h = Hint ($run.Err + $run.Out); if ($h) { Say "  $h" "Yellow" }
        return $null
    }
    if ($res.is_error) {
        Say ("  FAIL: Claude returned an error: " + $res.result) "Red"
        $h = Hint ([string]$res.result); if ($h) { Say "  $h" "Yellow" }
        return $null
    }
    Say ("  OK in {0:N1} s | turns: {1} | cost: {2} | session: {3}" -f $run.Seconds, $res.num_turns, $res.total_cost_usd, $res.session_id) "Green"
    Say "  Claude said:"
    foreach ($l in ([string]$res.result -split "`n")) { Say ("    " + $l.TrimEnd()) }
    return $res
}

Say "Dynamo MCP - headless Claude test  ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))   model: $Model   port: $Port" "Cyan"
Say ""

# 1 --- claude installed
Say "1. Claude CLI" "Cyan"
$script:claude = Find-Claude
if (-not $script:claude) {
    Say "  FAIL: 'claude' was not found." "Red"
    Say "  Install (PowerShell):  irm https://claude.ai/install.ps1 | iex   (needs Git for Windows), then open a new terminal," "Yellow"
    Say "  run  claude  once and sign in with your Claude account." "Yellow"
    Finish
}
Say "  found: $script:claude"
try { $ver = (& $script:claude --version 2>&1 | Out-String).Trim(); Say "  version: $ver" "Green" } catch { Say "  could not read the version: $($_.Exception.Message)" "Yellow" }

$tokenFile = Join-Path $env:APPDATA "DynamoMCP\token.txt"
$authHeaders = @{}
if (Test-Path $tokenFile) { $authHeaders["Authorization"] = "Bearer " + (Get-Content $tokenFile -Raw).Trim() }
# 2 --- MCP server
Say ""
Say "2. Dynamo MCP server (http://localhost:$Port/mcp)" "Cyan"
$url = "http://localhost:$Port/mcp"
try {
    $body = @{ jsonrpc = "2.0"; id = 1; method = "tools/list" } | ConvertTo-Json
    $r = Invoke-RestMethod -Uri $url -Method Post -ContentType "application/json" -Body $body -TimeoutSec 10 -Headers $authHeaders
    $names = @($r.result.tools | ForEach-Object { $_.name })
    Say ("  OK: {0} tools offered (get_rules: {1}, get_status: {2})" -f $names.Count, ($names -contains "get_rules"), ($names -contains "get_status")) "Green"
} catch {
    Say "  FAIL: the server did not answer ($($_.Exception.Message))." "Red"
    Say "  Open Revit + Dynamo first (the Dynamo MCP extension starts the server), then run this again." "Yellow"
    Finish
}

$cfgFile = Join-Path $work "mcp.json"
Utf8 $cfgFile ('{"mcpServers":{"dynamo":{"type":"http","url":"' + $url + '","headers":{"Authorization":"' + $authHeaders["Authorization"] + '"}}}}')
$common = "--model $Model --strict-mcp-config --mcp-config `"$cfgFile`""

# 3 --- one-shot JSON call through MCP
Say ""
Say "3. One-shot call: claude -p --output-format json (reads your Dynamo rules)" "Cyan"
$p3 = "Use the dynamo tools get_status and get_rules. Then answer in at most 4 short lines: (1) the Dynamo version, (2) which tools are ask-first, (3) the order for choosing nodes. Do not change anything."
$run3 = Run-Claude "t3" "-p --output-format json $common --allowedTools `"mcp__dynamo__get_status,mcp__dynamo__get_rules`" --max-turns 8" $p3
$res3 = Show-Call "t3" $run3
if ($res3) {
    $mentions = ([string]$res3.result) -match "run_graph|install_package|delete_nodes|ask"
    Say ("  rules reached Claude: " + $(if ($mentions) { "yes" } else { "not clear - check the answer above" })) $(if ($mentions) { "Green" } else { "Yellow" })
}

# 4 --- resume
Say ""
Say "4. Conversation memory: --resume" "Cyan"
if ($res3 -and $res3.session_id) {
    $run4 = Run-Claude "t4" "-p --output-format json $common --resume $($res3.session_id) --max-turns 3" "What was the first thing I asked you to do in this chat? Answer in one short line."
    $res4 = Show-Call "t4" $run4
    if ($res4) {
        $remembers = ([string]$res4.result) -match "status|rules|Dynamo|version|tool"
        Say ("  remembered the earlier request: " + $(if ($remembers) { "yes" } else { "not clear - check the answer above" })) $(if ($remembers) { "Green" } else { "Yellow" })
    }
} else {
    Say "  skipped (step 3 gave no session id)" "Yellow"
}

# 5 --- streaming
Say ""
Say "5. Live streaming: --output-format stream-json" "Cyan"
$run5 = Run-Claude "t5" "-p --output-format stream-json --verbose --include-partial-messages $common --max-turns 3" "Count from 1 to 10, one number per line, with a short comment after each. Do not use any tools." $true
if ($run5.TimedOut) {
    Say "  FAIL: timed out after $TimeoutSec s" "Red"
} elseif ($run5.Events.Count -eq 0) {
    Say "  FAIL: no events (exit $($run5.Exit))" "Red"
    if ($run5.Err.Trim()) { Say ("  stderr: " + $run5.Err.Trim()) "Yellow" }
} else {
    $deltas = @($run5.Events | Where-Object { $_.o.type -eq "stream_event" -and $_.o.event.type -eq "content_block_delta" })
    $final = @($run5.Events | Where-Object { $_.o.type -eq "result" })
    $types = $run5.Events | Group-Object { $_.o.type } | ForEach-Object { "$($_.Name) x$($_.Count)" }
    Say ("  events: {0}  ({1})" -f $run5.Events.Count, ($types -join ", "))
    Say ("  first event at {0:N1} s; total {1:N1} s" -f $run5.Events[0].t, $run5.Seconds)
    if ($deltas.Count -gt 0 -and $final.Count -gt 0) {
        $spread = $final[0].t - $deltas[0].t
        $ok = ($deltas.Count -ge 3 -and $spread -gt 0.3)
        Say ("  text pieces: {0}; first at {1:N1} s; final result {2:N1} s later" -f $deltas.Count, $deltas[0].t, $spread) $(if ($ok) { "Green" } else { "Yellow" })
        Say ("  live streaming: " + $(if ($ok) { "works" } else { "text arrived all at once - check" })) $(if ($ok) { "Green" } else { "Yellow" })
    } else {
        Say "  no text pieces seen - streaming not confirmed" "Yellow"
    }
}

Say ""
Say "Done." "Cyan"
Finish
