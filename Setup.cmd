@echo off
rem Dynamo MCP setup (Created By TayZar). Opens the installer window; "Setup.cmd -Console" uses the text version.
if /i "%~1"=="-Console" goto console
if /i "%~1"=="-Uninstall" goto console
powershell -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File "%~dp0setup-gui.ps1"
if errorlevel 1 goto fallback
exit /b 0
:fallback
rem The window couldn't open: run the text version in its own visible console (this one may be hidden).
start "Dynamo MCP setup" cmd /c ""%~f0" -Console"
exit /b 0
:console
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1" %*
echo.
pause
