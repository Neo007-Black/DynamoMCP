<#
  Installs the portable Git for Windows and/or Node.js carried in the setup's tools\ folder (Created By TayZar).
  No admin rights, no downloads: they go to %LOCALAPPDATA%\DynamoMCP\tools and are added to your user PATH.
    .\install-tools.ps1 -Git      Git for Windows (Claude Code on Windows needs its bash)
    .\install-tools.ps1 -Node     Node.js (only for connecting Claude Desktop)
#>
param([switch]$Git, [switch]$Node)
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

if ($Node) {
    $zip = Join-Path $here "tools\node-win-x64.zip"
    $target = Join-Path $tools "node"
    if (-not (Test-Path (Join-Path $target "npx.cmd"))) {
        if (-not (Test-Path $zip)) { throw "This setup doesn't carry Node.js (tools\node-win-x64.zip is missing)." }
        Write-Host "Unpacking Node.js to $target ..."
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $tmp = Join-Path $tools ("_node_" + [guid]::NewGuid().ToString("N").Substring(0, 6))
        [System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $tmp)
        $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        Move-Item $inner.FullName $target
        Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
    Add-UserPath $target
    Write-Host "Node.js ready ($target)." -ForegroundColor Green
}
