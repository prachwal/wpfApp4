<#
.SYNOPSIS
    Computes the application SemVer version with automatic +0.0.1 patch increment based on git tags (vX.Y.Z).
.EXAMPLE
    pwsh -File scripts/version.ps1
    pwsh -File scripts/version.ps1 -PrereleaseSuffix "pr.42"
    pwsh -File scripts/version.ps1 -OverrideVersion "0.0.5"
#>
param(
    [string]$InitialVersion = '0.0.1',
    [string]$PrereleaseSuffix = '',
    [string]$OverrideVersion = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not [string]::IsNullOrWhiteSpace($OverrideVersion)) {
    Write-Output ($OverrideVersion.Trim() -replace '^v', '')
    exit 0
}

# If HEAD already has an exact stable semver tag (e.g., v0.0.1) and we are not building a prerelease, reuse it.
$headTags = @(git tag --points-at HEAD 2>$null | Where-Object { $_ -match '^v(\d+)\.(\d+)\.(\d+)$' })
if ([string]::IsNullOrWhiteSpace($PrereleaseSuffix) -and $headTags.Count -gt 0) {
    $exactVersion = ($headTags | Select-Object -First 1) -replace '^v', ''
    Write-Output $exactVersion
    exit 0
}

# Find the highest stable vMAJOR.MINOR.PATCH tag in repository history and increment patch by +0.0.1.
$stableTags = @(git tag --list 'v*.*.*' --sort=-v:refname 2>$null | Where-Object { $_ -match '^v(\d+)\.(\d+)\.(\d+)$' })
if ($stableTags.Count -eq 0) {
    $nextVersion = $InitialVersion
}
else {
    $latestTag = $stableTags[0]
    if ($latestTag -match '^v(\d+)\.(\d+)\.(\d+)$') {
        $major = [int]$Matches[1]
        $minor = [int]$Matches[2]
        $patch = [int]$Matches[3] + 1
        $nextVersion = "$major.$minor.$patch"
    }
    else {
        $nextVersion = $InitialVersion
    }
}

if (-not [string]::IsNullOrWhiteSpace($PrereleaseSuffix)) {
    Write-Output "$nextVersion-$PrereleaseSuffix"
}
else {
    Write-Output $nextVersion
}
