param([switch]$Install)

$ErrorActionPreference = 'Stop'
$profileDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
$destination = Join-Path $profileDirectory '.agents\skills\tyro'
$legacyHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $profileDirectory '.codex' }
$existingLocations = @($destination, (Join-Path $legacyHome 'skills\tyro'), (Join-Path $profileDirectory '.codex\skills\tyro'))
$existing = $existingLocations | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'SKILL.md') -PathType Leaf } | Select-Object -First 1
$source = Join-Path $PSScriptRoot 'skills\tyro\SKILL.md'
$available = Test-Path -LiteralPath $source -PathType Leaf

$result = [pscustomobject]@{ CanInstall = $false; Message = '' }
if ($existing) {
    $result.Message = 'TYRO for Codex is already installed.'
} elseif (-not $available) {
    $result.Message = 'TYRO is unavailable in this setup package.'
} elseif (-not $Install) {
    $result.CanInstall = $true
    $result.Message = 'Install the TYRO skill for Codex (optional)'
} else {
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    $target = Join-Path $destination 'SKILL.md'
    $temporaryFile = Join-Path $destination ('.tyro-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::Copy($source, $temporaryFile)
        try {
            [IO.File]::Move($temporaryFile, $target)
            $result.Message = 'TYRO is installed. In Codex, use $tyro.'
        } catch {
            if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { throw }
            $result.Message = 'TYRO for Codex is already installed.'
        }
    } finally {
        if (Test-Path -LiteralPath $temporaryFile -PathType Leaf) { Remove-Item -LiteralPath $temporaryFile -Force }
    }
}
$result
