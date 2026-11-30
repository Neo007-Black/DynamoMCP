<#
  Sends one build_graph request straight to Dynamo MCP so you can watch "watch it build" mode.
  Open Revit + Dynamo with an empty graph, then:   .\test-animation.ps1   (or -Speed slow / fast)
  Builds: inputs -> point grid -> circles, wired and grouped. Nothing is run or saved.
#>
param([ValidateSet("slow", "normal", "fast")][string]$Speed = "", [int]$Port = 3963)
$url = "http://localhost:$Port/mcp"
$tokenFile = Join-Path $env:APPDATA "DynamoMCP\token.txt"
$authHeaders = @{}
if (Test-Path $tokenFile) { $authHeaders["Authorization"] = "Bearer " + (Get-Content $tokenFile -Raw).Trim() }

function Call($name, $arguments) {
    $body = @{ jsonrpc = "2.0"; id = 1; method = "tools/call"; params = @{ name = $name; arguments = $arguments } } | ConvertTo-Json -Depth 20
    $r = Invoke-RestMethod -Uri $url -Method Post -ContentType "application/json" -Body $body -Headers $authHeaders
    if ($r.error) { throw $r.error.message }
    return $r.result
}

if ($Speed) {
    $rules = Join-Path $env:APPDATA "DynamoMCP\rules.json"
    $cfg = Get-Content $rules -Raw | ConvertFrom-Json
    $cfg | Add-Member -NotePropertyName animation_speed -NotePropertyValue $Speed -Force
    [IO.File]::WriteAllText($rules, ($cfg | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
    Write-Host "animation_speed = $Speed"
}

$graph = @{
    group = "Test: circles on a grid"
    nodes = @(
        @{ ref = "count";   name = "Integer Slider"; value = 5; title = "Count" }
        @{ ref = "spacing"; name = "Number";        value = 1000; title = "Spacing (mm)" }
        @{ ref = "radius";  name = "Number";        value = 200;  title = "Radius (mm)" }
        @{ ref = "range";   code = "r = 0..(n-1)*s..s;" }
        @{ ref = "points";  name = "Point.ByCoordinates"; input_count = 2 }
        @{ ref = "circles"; name = "Circle.ByCenterPointRadius" }
        @{ ref = "watch";   name = "Watch" }
    )
    connections = @(
        @{ from = "count";   to = "range";   to_port = "n" }
        @{ from = "spacing"; to = "range";   to_port = "s" }
        @{ from = "range";   to = "points";  to_port = 0 }
        @{ from = "range";   to = "points";  to_port = 1 }
        @{ from = "points";  to = "circles"; to_port = 0 }
        @{ from = "radius";  to = "circles"; to_port = 1 }
        @{ from = "circles"; to = "watch" }
    )
}

Write-Host "Building... watch the Dynamo window." -ForegroundColor Cyan
$sw = [Diagnostics.Stopwatch]::StartNew()
$result = Call "build_graph" $graph
$sw.Stop()
$data = $result.content[0].text | ConvertFrom-Json
Write-Host ("Done in {0:N1} s: {1} nodes, {2} wires" -f $sw.Elapsed.TotalSeconds, @($data.created.PSObject.Properties).Count, $data.connections_made) -ForegroundColor Green
if ($data.errors) { Write-Host "Problems:" -ForegroundColor Yellow; $data.errors | ForEach-Object { Write-Host "  $_" } }
if ($data.notes) { $data.notes | ForEach-Object { Write-Host "  note: $_" } }
