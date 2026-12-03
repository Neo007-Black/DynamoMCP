<#
  Builds a release you can share:

    release\DynamoMCP-<ver>-win.zip    unzip, double-click Setup.cmd
    release\DynamoMCP-<ver>-Setup.exe  one file: unpacks itself and runs the same setup

  The .exe is made with IExpress, which ships with Windows. It isn't code-signed, so Windows
  SmartScreen may say "Windows protected your PC" (More info > Run anyway); the guide explains this.
  Run from the repository root:  .\make-release.ps1
#>
param([switch]$SkipBuild, [switch]$NoTools)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root "src\DynamoMCP\DynamoMCP.csproj"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { $version = "0.0.0" }

if (-not $SkipBuild) { & (Join-Path $root "build.ps1"); if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne $null) { throw "Build failed." } }
foreach ($line in "Dynamo2", "Dynamo3") {
    if (-not (Test-Path (Join-Path $root "dist\$line\DynamoMCP\bin\DynamoMCP.dll"))) { throw "dist\$line is missing. Run .\build.ps1 first." }
}

$out = Join-Path $root "release"
$name = "DynamoMCP-$version"
$stage = Join-Path $out $name
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

# What a user gets.
Copy-Item (Join-Path $root "dist\Dynamo2") $stage -Recurse
Copy-Item (Join-Path $root "dist\Dynamo3") $stage -Recurse
foreach ($f in "Setup.cmd", "Uninstall.cmd", "setup.ps1", "setup-gui.ps1", "install.ps1", "set-knowledge-folder.ps1", "update-rules.ps1", "check-claude.ps1", "check-codex.ps1", "install-tools.ps1", "install-tyro.ps1", "Claude-Code-Login-Guide.md", "guide.html", "README.md", "LICENSE") {
    $src = Join-Path $root $f
    if (Test-Path $src) { Copy-Item $src $stage } else { Write-Warning "Missing $f" }
}

$tyro = Join-Path $root "skills\tyro\SKILL.md"
if (-not (Test-Path -LiteralPath $tyro -PathType Leaf)) { throw "The bundled TYRO skill is missing: $tyro" }
$tyroStage = Join-Path $stage "skills\tyro"
New-Item -ItemType Directory -Force -Path $tyroStage | Out-Null
Copy-Item -LiteralPath $tyro -Destination $tyroStage

# Portable Git for Windows (Claude Code on Windows needs it), so the setup doesn't have to download or winget-install it.
if (-not $NoTools) {
    & (Join-Path $root "fetch-tools.ps1")
    $toolsDest = Join-Path $stage "tools"
    New-Item -ItemType Directory -Force -Path $toolsDest | Out-Null
    Copy-Item (Join-Path $root "tools-cache\PortableGit-64-bit.7z.exe") $toolsDest
    Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.txt") $toolsDest
}

# The guidance library the AI learns from (knowledge\*.md). The original .dyn scripts stay private and are not shipped.
$knowledge = Join-Path $root "knowledge"
if (Test-Path $knowledge) {
    $dest = Join-Path $stage "knowledge"
    Get-ChildItem $knowledge -Recurse -Filter *.md | ForEach-Object {
        $rel = $_.FullName.Substring($knowledge.Length).TrimStart('\')
        $to = Join-Path $dest $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $to) | Out-Null
        Copy-Item $_.FullName $to
    }
    Write-Host ("Library: " + @(Get-ChildItem $dest -Recurse -Filter *.md).Count + " guides included")
}

# cmd.exe wants Windows line endings.
Get-ChildItem $stage -Filter *.cmd | ForEach-Object {
    $t = [IO.File]::ReadAllText($_.FullName) -replace "`r?`n", "`r`n"
    [IO.File]::WriteAllText($_.FullName, $t, (New-Object Text.UTF8Encoding $false))
}

$zip = Join-Path $out "$name-win.zip"
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip
Write-Host "Zip:   $zip" -ForegroundColor Green

# Single-file Setup.exe with IExpress: the payload is the zip plus a small bootstrap.
$iexpress = Join-Path $env:WINDIR "System32\iexpress.exe"
if (-not (Test-Path $iexpress)) { Write-Warning "IExpress not found; only the zip was made."; return }
# IExpress fails on paths with spaces (like "D:\Dynamo MCP"), so it works in a short temporary folder.
$work = Join-Path ([IO.Path]::GetTempPath()) "DynamoMCPexe"
if ($work.Contains(" ")) { $work = Join-Path $env:SystemDrive "DynamoMCPexe" }
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$payload = Join-Path $work "payload"
New-Item -ItemType Directory -Force -Path $payload | Out-Null
Copy-Item $zip (Join-Path $payload "DynamoMCP.zip")
$boot = [IO.File]::ReadAllText((Join-Path $root "setup\bootstrap.cmd")) -replace "`r?`n", "`r`n"
[IO.File]::WriteAllText((Join-Path $payload "bootstrap.cmd"), $boot, (New-Object Text.ASCIIEncoding))

$exe = Join-Path $out "$name-Setup.exe"
$tempExe = Join-Path $work "Setup.exe"
$sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=1
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=%InstallPrompt%
DisplayLicense=%DisplayLicense%
FinishMessage=%FinishMessage%
TargetName=%TargetName%
FriendlyName=%FriendlyName%
AppLaunched=%AppLaunched%
PostInstallCmd=%PostInstallCmd%
AdminQuietInstCmd=%AdminQuietInstCmd%
UserQuietInstCmd=%UserQuietInstCmd%
SourceFiles=SourceFiles
[Strings]
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$tempExe
FriendlyName=Dynamo MCP $version Setup - Created By TayZar
AppLaunched=cmd /c bootstrap.cmd
PostInstallCmd=<None>
AdminQuietInstCmd=
UserQuietInstCmd=
FILE0="bootstrap.cmd"
FILE1="DynamoMCP.zip"
[SourceFiles]
SourceFiles0=$payload\
[SourceFiles0]
%FILE0%=
%FILE1%=
"@
$sedPath = Join-Path $work "setup.sed"
[IO.File]::WriteAllText($sedPath, $sed, (New-Object Text.ASCIIEncoding))
$p = Start-Process $iexpress -ArgumentList "/N", "/Q", $sedPath -Wait -PassThru
if (-not (Test-Path $tempExe)) { Write-Warning "IExpress didn't produce the .exe (exit $($p.ExitCode)). Files kept in $work for checking; share the zip instead."; return }
Move-Item $tempExe $exe -Force
Remove-Item $work -Recurse -Force
Write-Host "Setup: $exe" -ForegroundColor Green
Write-Host ""
Write-Host "Share either file together with guide.html (also inside both)."
