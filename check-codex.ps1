param([switch]$SignIn)

$cli = Get-Command codex.exe, codex.cmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $cli) {
    $locations = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\OpenAI\Codex\bin\codex.exe')
        (Join-Path $env:APPDATA 'npm\codex.cmd')
    )
    $cli = $locations | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}

$result = [pscustomobject]@{ Found = [bool]$cli; SignedIn = $null; Message = '' }
if (-not $cli) {
    $result.Message = 'Codex CLI: install it using the guide, then run codex login.'
} elseif ($SignIn) {
    $ErrorActionPreference = 'Continue'
    & $cli login status *> $null
    $result.SignedIn = $LASTEXITCODE -eq 0
    $result.Message = if ($result.SignedIn) { 'Codex CLI: signed in.' }
        else { 'Codex CLI: sign-in could not be verified. Run codex login.' }
} else {
    $result.Message = 'Codex CLI: found.'
}
$result
