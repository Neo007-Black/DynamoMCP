@echo off
rem Runs hidden inside DynamoMCP-Setup.exe (Created By TayZar): unpack quietly to a lasting folder, then open the installer window.
set "DEST=%LOCALAPPDATA%\DynamoMCP\setup"
powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; if (Test-Path '%DEST%') { Remove-Item '%DEST%' -Recurse -Force }; Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::ExtractToDirectory('%~dp0DynamoMCP.zip', '%DEST%'); Get-ChildItem '%DEST%' -Recurse -File | Unblock-File"
if errorlevel 1 (
  powershell -NoProfile -WindowStyle Hidden -Command "Add-Type -AssemblyName PresentationFramework; [void][System.Windows.MessageBox]::Show('Dynamo MCP setup could not unpack its files to %DEST%. Close Revit and any open setup windows, then run the setup again.', 'Dynamo MCP setup', 'OK', 'Error')"
  exit /b 1
)
call "%DEST%\Setup.cmd"
