<#
  Installs the portable Git for Windows carried in the setup's tools\ folder (Created By TayZar).
  No admin rights, no downloads: they go to %LOCALAPPDATA%\DynamoMCP\tools and are added to your user PATH.
    .\install-tools.ps1 -Git      Git for Windows (Claude Code on Windows needs its bash)
#>
param([switch]$Git)
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$tools = Join-Path $env:LOCALAPPDATA "DynamoMCP\tools"
New-Item -ItemType Directory -Force -Path $tools | Out-Null

function Add-UserPath([string]$dir) {
    $user = [Environment]::GetEnvironmentVariable("Path", "User")
    $parts = @(($user -split ';') | Where-Object { $_ })
    if ($parts -notcontains $dir) { [Environment]::SetEnvironmentVariable("Path", (($parts + $dir) -join ';'), "User") }
    if (($env:Path -split ';') -notcontains $dir) { $env:Path = "$dir;$env:Path" }
}

if ($Git) {
    $sfx = Join-Path $here "tools\PortableGit-64-bit.7z.exe"
    $target = Join-Path $tools "git"
    $bash = Join-Path $target "bin\bash.exe"
    if (-not (Test-Path $bash)) {
        if (-not (Test-Path $sfx)) { throw "This setup doesn't carry Git for Windows (tools\PortableGit-64-bit.7z.exe is missing)." }
        Write-Host "Unpacking Git for Windows to $target ..."
        $p = Start-Process -FilePath $sfx -ArgumentList "-o`"$target`"", "-y" -PassThru -Wait -WindowStyle Hidden
        if (-not (Test-Path $bash)) { throw "Git for Windows didn't unpack (exit $($p.ExitCode))." }
    }
    [Environment]::SetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH", $bash, "User")
    $env:CLAUDE_CODE_GIT_BASH_PATH = $bash
    Add-UserPath (Join-Path $target "cmd")
    Write-Host "Git for Windows ready ($bash)." -ForegroundColor Green
}
