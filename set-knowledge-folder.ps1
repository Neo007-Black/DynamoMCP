<#
  Tells Dynamo MCP where your .dyn scripts are, so the AI can learn from them (knowledge_* tools).
  Adds the folder to "knowledge_folders" in %APPDATA%\DynamoMCP\rules.json. No restart needed.

    .\set-knowledge-folder.ps1 "D:\My Dynamo Scripts"
    .\set-knowledge-folder.ps1 -Remove "E:\old folder"
#>
param([Parameter(Mandatory = $true)][string]$Folder, [switch]$Remove)
$ErrorActionPreference = "Stop"
$rules = Join-Path $env:APPDATA "DynamoMCP\rules.json"
if (-not $Remove -and -not (Test-Path $Folder -PathType Container)) { throw "Folder not found: $Folder" }

if (Test-Path $rules) {
    Copy-Item $rules "$rules.bak" -Force
    $cfg = Get-Content $rules -Raw | ConvertFrom-Json
} else {
    # Dynamo MCP fills every other setting with its defaults.
    New-Item -ItemType Directory -Force -Path (Split-Path $rules) | Out-Null
    $cfg = [pscustomobject]@{}
}
$list = @()
if ($cfg.PSObject.Properties["knowledge_folders"]) { $list = @($cfg.knowledge_folders | Where-Object { $_ }) }
if ($Remove) { $list = @($list | Where-Object { $_ -ne $Folder }) }
elseif ($list -notcontains $Folder) { $list += $Folder }
$cfg | Add-Member -NotePropertyName knowledge_folders -NotePropertyValue ([string[]]$list) -Force
[System.IO.File]::WriteAllText($rules, ($cfg | ConvertTo-Json -Depth 10), (New-Object System.Text.UTF8Encoding $false))
Write-Host "knowledge_folders is now:" -ForegroundColor Green
$list | ForEach-Object { Write-Host "  $_" }
