# Version computation and file stamping helpers for release.ps1. Kept separate so tests can
# exercise behavior directly instead of matching command strings inside release.ps1.

function Resolve-ReleaseVersion {
    param(
        [Parameter(Mandatory)][string]$CurrentVersion,
        [string]$VersionBump = 'patch'
    )

    $semVerPattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$'
    if ($VersionBump -match $semVerPattern) {
        return $VersionBump
    }

    if ($VersionBump -notin @('major', 'minor', 'patch')) {
        throw "Unknown bump type '$VersionBump'. Use major, minor, patch, or an exact SemVer value."
    }
    if ($CurrentVersion -notmatch $semVerPattern) {
        throw "Could not parse current version '$CurrentVersion' as major.minor.patch."
    }

    $major = [int]$Matches[1]
    $minor = [int]$Matches[2]
    $patch = [int]$Matches[3]
    switch ($VersionBump) {
        'major' { $major++; $minor = 0; $patch = 0 }
        'minor' { $minor++; $patch = 0 }
        'patch' { $patch++ }
    }
    return "$major.$minor.$patch"
}

# Mirrors LauncherVersionParser: alpha/beta/rc hyphen suffixes are test pre-releases,
# while other hyphen labels (for example -nexon) are release codenames on stable.
function Test-ReleasePrereleaseVersion {
    param(
        [Parameter(Mandatory)][string]$Version
    )

    $bare = $Version -replace '^v', ''
    return $bare -match '^[0-9]+\.[0-9]+\.[0-9]+-(?:alpha|beta|rc)(?:[^a-zA-Z]|$)'
}

function Assert-ReleaseChangelog {
    param(
        [Parameter(Mandatory)][string]$ChangelogPath,
        [Parameter(Mandatory)][string]$NewVersion
    )

    $expectedHeading = "## v$NewVersion"
    $content = if (Test-Path -LiteralPath $ChangelogPath -PathType Leaf) {
        Get-Content -LiteralPath $ChangelogPath -Raw
    } else {
        $null
    }
    if ([string]::IsNullOrWhiteSpace($content)) {
        throw "$ChangelogPath is empty"
    }
    if ($content -notmatch "(?m)^\s*$([regex]::Escape($expectedHeading))\s*$") {
        throw "$ChangelogPath does not contain the expected heading '$expectedHeading'. Update the release notes."
    }
    return $content
}

function ConvertTo-ArchPackageVersion {
    param([Parameter(Mandatory)][string]$Version)

    $match = [regex]::Match(
        $Version,
        '^(?<core>[0-9]+\.[0-9]+\.[0-9]+)(?:-(?<prerelease>[0-9A-Za-z.-]+))?(?<metadata>\+[0-9A-Za-z.-]+)?$')
    if (-not $match.Success) {
        throw "Cannot convert non-SemVer version '$Version' to an Arch pkgver."
    }

    $result = $match.Groups['core'].Value
    if ($match.Groups['prerelease'].Success) {
        $result += $match.Groups['prerelease'].Value.Replace('-', '.')
    }
    if ($match.Groups['metadata'].Success) {
        $result += $match.Groups['metadata'].Value.Replace('-', '.')
    }
    return $result
}

function Set-ArchPackageVersion {
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$PkgbuildPath,
        [Parameter(Mandatory)][string]$SrcinfoPath
    )

    $archPackageVersion = ConvertTo-ArchPackageVersion $Version
    $pkgbuildContent = Get-Content $PkgbuildPath -Raw
    $archVersionChanged = $pkgbuildContent -notmatch "(?m)^_realver=$([regex]::Escape($Version))$"
    $pkgbuildContent = $pkgbuildContent -replace '(?m)^_realver=\S+$', "_realver=$Version"
    $pkgbuildContent = $pkgbuildContent -replace '(?m)^pkgver=\S+$', "pkgver=$archPackageVersion"
    if ($archVersionChanged) {
        $pkgbuildContent = $pkgbuildContent -replace '(?m)^pkgrel=\S+$', 'pkgrel=1'
    }
    if ($pkgbuildContent -notmatch "(?m)^_realver=$([regex]::Escape($Version))$" -or
        $pkgbuildContent -notmatch "(?m)^pkgver=$([regex]::Escape($archPackageVersion))$") {
        throw "Could not stamp the Arch version in $PkgbuildPath."
    }
    Set-Content $PkgbuildPath -Value $pkgbuildContent -NoNewline

    $srcinfoContent = Get-Content $SrcinfoPath -Raw
    $srcinfoContent = $srcinfoContent -replace '(?m)^\tpkgver = \S+$', "`tpkgver = $archPackageVersion"
    if ($archVersionChanged) {
        $srcinfoContent = $srcinfoContent -replace '(?m)^\tpkgrel = \S+$', "`tpkgrel = 1"
    }
    $srcinfoContent = $srcinfoContent -replace '(?m)^\tsource = cafe-launcher-source::git\+.+#tag=v\S+$', "`tsource = cafe-launcher-source::git+https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia.git#tag=v$Version"
    if ($srcinfoContent -notmatch "(?m)^`tpkgver = $([regex]::Escape($archPackageVersion))$" -or
        $srcinfoContent -notmatch "(?m)^`tsource = cafe-launcher-source::git\+https://github\.com/bluearchive-cafe/Cafe\.Launcher\.Avalonia\.git#tag=v$([regex]::Escape($Version))$") {
        throw "Could not stamp the Arch metadata in $SrcinfoPath."
    }
    Set-Content $SrcinfoPath -Value $srcinfoContent -NoNewline
}

function Commit-ReleaseVersionFiles {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$CommitMessage,
        [Parameter(Mandatory)][string[]]$RelativePaths
    )

    & git -C $Repository add -- @RelativePaths | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "git add release version files failed (exit code: $LASTEXITCODE)" }

    & git -C $Repository diff --cached --quiet -- @RelativePaths | Out-Null
    $stagedDiffExitCode = $LASTEXITCODE
    if ($stagedDiffExitCode -eq 1) {
        & git -C $Repository commit --only -m $CommitMessage -- @RelativePaths | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "git commit release version files failed (exit code: $LASTEXITCODE)" }
        return 'committed'
    }
    if ($stagedDiffExitCode -eq 0) {
        & git -C $Repository rev-parse --verify HEAD *> $null
        if ($LASTEXITCODE -ne 0) { throw 'Could not resolve current HEAD' }
        return 'already-committed'
    }
    throw "Could not inspect staged version changes (exit code: $stagedDiffExitCode)"
}
