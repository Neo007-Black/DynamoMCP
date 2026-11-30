<#
  Adds new standard guidelines to your existing %APPDATA%\DynamoMCP\rules.json (Created By TayZar).
  Lines you already have are left alone, and nothing else in the file changes. A backup is kept as rules.json.bak.
  If the file doesn't exist, or has no "guidelines" list, Dynamo MCP already uses the new defaults.
    .\update-rules.ps1
#>
$ErrorActionPreference = "Stop"
$rules = Join-Path $env:APPDATA "DynamoMCP\rules.json"
if (-not (Test-Path $rules)) { Write-Host "No rules.json yet; the defaults (with the new guidelines) apply."; return }

$cfg = Get-Content $rules -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $cfg.PSObject.Properties["guidelines"]) { Write-Host "rules.json has no guidelines list; the defaults (with the new guidelines) apply."; return }

# Each new line, with words that show it (or the person's own version of it) is already there.
$new = @(
    @{ Match = "explicitly asks for Python"; Text = "Exception to the rules above: if the person explicitly asks for Python code or a Python script, write it as a Python Script node straight away (add_python_node), without trying built-in nodes or packages first. Rule 3 only applies when they did not ask for Python." },
    @{ Match = "one short question"; Text = "If the request is unclear in a way that changes what you would build, or a wrong guess could remove or overwrite existing work, ask the person one short question with two to four options before editing. Do not ask about small details: choose sensible defaults and say what you assumed." },
    @{ Match = "fewest nodes"; Text = "Use the fewest nodes that give a correct, robust result: prefer one node that does the job over a chain of several, combine short maths into one Code Block, and don't add nodes that aren't needed (extra Watch nodes, duplicate inputs, unused outputs)." }
)

$list = @($cfg.guidelines | Where-Object { $_ } | ForEach-Object { [string]$_ })
$added = 0
foreach ($n in $new) {
    if (@($list | Where-Object { $_ -like ("*" + $n.Match + "*") }).Count -eq 0) { $list += $n.Text; $added++ }
}
if ($added -eq 0) { Write-Host "Your rules already have the latest guidelines."; return }

Copy-Item $rules "$rules.bak" -Force
$cfg | Add-Member -NotePropertyName guidelines -NotePropertyValue ([string[]]$list) -Force
[IO.File]::WriteAllText($rules, ($cfg | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
Write-Host "Added $added new guideline(s) to rules.json (backup: rules.json.bak)."
