<#
  Checks what the Claude chat in Dynamo needs (Created By TayZar):
    Claude Code installed, Git for Windows installed, and (with -SignIn) that you're signed in.
  It never reads your login; -SignIn just asks Claude Code one tiny question (a little plan usage).
    .\check-claude.ps1            quick check
    .\check-claude.ps1 -SignIn    also test the sign-in
  Returns an object with Claude, Git, SignedIn, Messages.
#>
param([switch]$SignIn, [int]$TimeoutSec = 90)

function Find-ClaudeExe {
    foreach ($name in "claude.exe", "claude.cmd") {
        $c = Get-Command $name -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($c) { return $c.Source }
    }
    foreach ($p in (Join-Path $env:USERPROFILE ".local\bin\claude.exe"), (Join-Path $env:APPDATA "npm\claude.cmd")) {
        if (Test-Path $p) { return $p }
    }
    return $null
}

$r = [pscustomobject]@{ Claude = $null; Version = $null; Git = $false; SignedIn = $null; Messages = New-Object System.Collections.Generic.List[string] }

$r.Claude = Find-ClaudeExe
if ($r.Claude) {
    try { $r.Version = ((& $r.Claude --version 2>&1) | Out-String).Trim() } catch { }
    $r.Messages.Add("Claude Code: found " + $(if ($r.Version) { "($($r.Version))" } else { "" }))
} else {
    $r.Messages.Add("Claude Code: not found. Install it in PowerShell:  irm https://claude.ai/install.ps1 | iex   then open a new terminal and run  claude  once to sign in.")
}

$bundledBash = Join-Path $env:LOCALAPPDATA "DynamoMCP\tools\git\bin\bash.exe"
$userBash = [Environment]::GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH", "User")
$r.Git = [bool](Get-Command git -ErrorAction SilentlyContinue) -or (Test-Path "$env:ProgramFiles\Git\cmd\git.exe") -or (Test-Path $bundledBash) -or ($userBash -and (Test-Path $userBash))
$r.Messages.Add($(if ($r.Git) { "Git for Windows: found" } else { "Git for Windows: not found. Claude Code on Windows needs it: https://git-scm.com/download/win (default options)." }))

if ($SignIn -and $r.Claude) {
    $tmp = Join-Path $env:TEMP ("dmcp-signin-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $in = Join-Path $tmp "in.txt"; $out = Join-Path $tmp "out.txt"; $err = Join-Path $tmp "err.txt"; $bat = Join-Path $tmp "run.cmd"
    [IO.File]::WriteAllText($in, "Reply with the single word OK.", (New-Object Text.UTF8Encoding $false))
    [IO.File]::WriteAllText($bat, "@echo off`r`ncall `"$($r.Claude)`" -p --output-format json --model haiku --max-turns 1 < `"$in`" > `"$out`" 2> `"$err`"`r`n", (New-Object Text.ASCIIEncoding))
    $p = Start-Process -FilePath $bat -WindowStyle Hidden -PassThru
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not $p.HasExited -and $sw.Elapsed.TotalSeconds -lt $TimeoutSec) {
        Start-Sleep -Milliseconds 200
        try { [System.Windows.Forms.Application]::DoEvents() } catch { }
    }
    if (-not $p.HasExited) { & taskkill /PID $p.Id /T /F | Out-Null; $r.SignedIn = $false; $r.Messages.Add("Sign-in: no answer in $TimeoutSec s. Run  claude  in a terminal to check.") }
    else {
        $text = (Get-Content $out -Raw -ErrorAction SilentlyContinue) + ""
        $errText = (Get-Content $err -Raw -ErrorAction SilentlyContinue) + ""
        $res = $null
        try { $o = $text | ConvertFrom-Json; $res = if ($o -is [array]) { @($o | Where-Object { $_.type -eq "result" })[-1] } else { $o } } catch { }
        if ($res -and -not $res.is_error) { $r.SignedIn = $true; $r.Messages.Add("Sign-in: OK, Claude answered.") }
        else {
            $r.SignedIn = $false
            $why = if ($res) { [string]$res.result } else { ($errText + $text).Trim() }
            if ($why.Length -gt 300) { $why = $why.Substring(0, 300) + "..." }
            $r.Messages.Add("Sign-in: not working. " + $why)
            $r.Messages.Add("Fix: open a terminal, run  claude  then  /login  and sign in with your own Claude account (Pro, Max, Team or Enterprise).")
        }
    }
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
return $r
