<#
.SYNOPSIS
    Prepare a release: bump version, validate changelog, create tag, and push.
    The actual build and GitHub Release creation in both the source and
    distribution repositories is handled by CI (release.yml).

.DESCRIPTION
    This script automates the local portion of the release workflow:
    1. Reads the current version from src/Cafe.Launcher/Cafe.Launcher.csproj (<VersionPrefix>)
    2. Computes the new version based on the bump type
    3. Checks the version heading in CHANGELOG_RELEASE.md
    4. Writes the new version back to the .csproj
    5. Commits the version bump
    6. Creates an annotated tag
    7. Pushes the commit and tag to origin

    Once the tag is pushed, .github/workflows/release.yml triggers automatically
    to build the project and create matching GitHub Releases with the artifact in
    the source repository and bluearchive-cafe/Cafe.Launcher.Avalonia_Release.

.PARAMETER VersionBump
    How to bump the version:
      "patch"   → 1.0.0 → 1.0.1  (default)
      "minor"   → 1.0.0 → 1.1.0
      "major"   → 1.0.0 → 2.0.0
      "1.2.3"   → explicit version number
      Codename releases use a non-test hyphen label (e.g. "2.0.0-nexon"); alpha/beta/rc
      labels (e.g. "2.0.0-beta.1") are test pre-releases.

.PARAMETER DryRun
    Preview changes without modifying any files or creating commits/tags.

.PARAMETER SkipPush
    Commit and tag locally but do not push to origin.

.PARAMETER Force
    Allow a dirty working tree and tag replacement. Never force the branch.
    A remote tag may only be replaced if it still matches the preflight check.

.EXAMPLE
    .\release.ps1 patch
    Bump from 1.0.0 to 1.0.1, validate changelog, commit, tag, and push.

.EXAMPLE
    .\release.ps1 minor -DryRun
    Preview what would happen when bumping to the next minor version.

.EXAMPLE
    .\release.ps1 2.0.0-beta.1
    Set an explicit prerelease version.

.EXAMPLE
    .\release.ps1 2.0.0-nexon
    Set an explicit version-codename release on the stable update channel.

.EXAMPLE
    .\release.ps1 patch -SkipPush
    Bump, commit, and tag locally without pushing to the remote.
#>

[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$VersionBump = "patch",

    [switch]$DryRun,

    [switch]$SkipPush,

    [switch]$Force
)

. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript

# ── Paths ──────────────────────────────────────────────────────────────────
$ScriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path
$CsprojRelativePath = "src/Cafe.Launcher/Cafe.Launcher.csproj"
$CsprojPath  = Join-Path $ScriptDir $CsprojRelativePath
$CsprojName  = "Cafe.Launcher.csproj"
$ArchPkgbuildRelativePath = "installer/linux/arch/PKGBUILD"
$ArchPkgbuildPath = Join-Path $ScriptDir $ArchPkgbuildRelativePath
$ArchSrcinfoRelativePath = "installer/linux/arch/.SRCINFO"
$ArchSrcinfoPath = Join-Path $ScriptDir $ArchSrcinfoRelativePath
$ChangelogFile = Join-Path $ScriptDir "CHANGELOG_RELEASE.md"

# ── Helpers ─────────────────────────────────────────────────────────────────
function Write-Step([string]$message) {
    Write-Host ":: " -NoNewline -ForegroundColor Cyan
    Write-Host $message -ForegroundColor White
}

function Write-OK([string]$message) {
    Write-Host "   [$message]" -ForegroundColor Green
}

function Write-Warn([string]$message) {
    Write-Host "   [!] $message" -ForegroundColor Yellow
}

function Write-Fail([string]$message) {
    Write-Host "   [X] $message" -ForegroundColor Red
}

function Invoke-External(
    [string]$filePath,
    [string[]]$arguments,
    [string]$description
) {
    if ($DryRun) {
        Write-Host "   [dry-run] $description" -ForegroundColor DarkGray
        return
    }
    Write-Host "   $description" -ForegroundColor DarkGray
    $global:LASTEXITCODE = 0
    & $filePath @arguments *>&1 | ForEach-Object { Write-Host "   $_" }
    if ($LASTEXITCODE -ne 0) {
        throw "$description failed (exit code: $LASTEXITCODE)"
    }
}

. (Join-Path $ScriptDir "scripts/ReleaseVersion.ps1")

# ── Prerequisites ───────────────────────────────────────────────────────────
Write-Step "Checking prerequisites"

if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Fail "git is not available. Install from https://git-scm.com/"
    exit 1
}
Write-OK "git found"

if (-not (Test-Path $CsprojPath)) {
    Write-Fail "$CsprojName not found at $CsprojPath"
    exit 1
}
Write-OK "$CsprojName found"

# Working tree check — only flag modifications to tracked files, not untracked (??) or ignored (!!)
if (-not $Force) {
    $dirty = git -C $ScriptDir status --porcelain 2>&1 | Where-Object { $_ -match '^\s*[MADRC]' }
    if ($dirty) {
        Write-Fail "Working tree has uncommitted changes to tracked files:"
        Write-Host ($dirty -join "`n")
        Write-Host ""
        Write-Host "  Use -Force to skip this check, or commit/stash your changes first."
        exit 1
    }
}
Write-OK "Working tree clean (no pending changes to tracked files)"

# ── Read current version ─────────────────────────────────────────────────────
Write-Step "Reading current version"

try {
    $currentVersion = (& (Join-Path $ScriptDir "scripts/Read-LauncherVersion.ps1")).VersionPrefix
}
catch {
    Write-Fail $_.Exception.Message
    exit 1
}
Write-OK "Current version: $currentVersion"

# ── Compute new version ─────────────────────────────────────────────────────
Write-Step "Computing new version"

try {
    $newVersion = Resolve-ReleaseVersion -CurrentVersion $currentVersion -VersionBump $VersionBump
}
catch {
    Write-Fail $_.Exception.Message
    exit 1
}
if ($VersionBump -eq $newVersion) {
    Write-OK "Explicit version: $newVersion"
}
else {
    Write-OK "Bump $VersionBump : $currentVersion → $newVersion"
}

# ── Check existing tag ──────────────────────────────────────────────────────
$tagName = "v$newVersion"

if (-not $Force) {
    $existingTag = git -C $ScriptDir rev-parse --verify "refs/tags/$tagName" 2>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Fail "Tag $tagName already exists (points to $existingTag)"
        Write-Host "  Use -Force to overwrite, or choose a different version."
        exit 1
    }
}

if (-not $SkipPush -and -not $DryRun) {
    . (Join-Path $ScriptDir "scripts/ReleasePush.ps1")
    $pushArguments = Get-ReleasePushArguments -Repository $ScriptDir -TagName $tagName -Force:$Force
}

Write-Step "Checking release notes"
$isPrerelease = Test-ReleasePrereleaseVersion -Version $tagName

$changelog = Assert-ReleaseChangelog -ChangelogPath $ChangelogFile -NewVersion $newVersion

if ($DryRun) {
    Write-Host $changelog
    Write-Host ""
    Write-Step "Dry run summary"
    Write-Host "  Version:       $currentVersion → $newVersion"
    Write-Host "  Tag:           $tagName"
    Write-Host "  Prerelease:    $isPrerelease"
    Write-Host "  Changelog:     preview above"
    Write-Host "  Would modify:  $CsprojName, PKGBUILD, .SRCINFO"
    Write-Host "  Would commit:  chore: bump version to $tagName"
    exit 0
}

# ── Write new version to .csproj ────────────────────────────────────────────
Write-Step "Writing new version to $CsprojName"

$csprojContent = Get-Content $CsprojPath -Raw
$csprojContent = $csprojContent -replace '<VersionPrefix>[^<]+</VersionPrefix>', "<VersionPrefix>$newVersion</VersionPrefix>"

# Also update AssemblyVersion and FileVersion (numeric major.minor.patch.0)
$numericCore = ($newVersion -split '[-+]')[0]
$assemblyVersion = "$numericCore.0"
if ($csprojContent -match '<AssemblyVersion>[^<]+</AssemblyVersion>') {
    $csprojContent = $csprojContent -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$assemblyVersion</AssemblyVersion>"
}
if ($csprojContent -match '<FileVersion>[^<]+</FileVersion>') {
    $csprojContent = $csprojContent -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$assemblyVersion</FileVersion>"
}

Set-Content $CsprojPath -Value $csprojContent -NoNewline
Write-OK "VersionPrefix updated: $currentVersion → $newVersion"

Set-ArchPackageVersion -Version $newVersion -PkgbuildPath $ArchPkgbuildPath -SrcinfoPath $ArchSrcinfoPath
Write-OK "Arch package pin updated: $newVersion"

# ── Commit ──────────────────────────────────────────────────────────────────
Write-Step "Committing version bump"

$commitMsg = "chore: bump version to $tagName"
$releaseVersionFiles = @($CsprojRelativePath, $ArchPkgbuildRelativePath, $ArchSrcinfoRelativePath)
$commitResult = Commit-ReleaseVersionFiles -Repository $ScriptDir -CommitMessage $commitMsg -RelativePaths $releaseVersionFiles
if ($commitResult -eq 'committed') {
    Write-OK "Committed: $commitMsg"
}
else {
    $currentCommit = git -C $ScriptDir rev-parse --short HEAD
    Write-OK "Version already committed; using HEAD $currentCommit"
}

# ── Tag ─────────────────────────────────────────────────────────────────────
Write-Step "Creating tag $tagName"

$tagMsg = "$tagName"
if ($isPrerelease) {
    $tagMsg = "$tagName (prerelease)"
}
$tagArgs = @("-C", $ScriptDir, "tag")
if ($Force) {
    $tagArgs += "-f"
}
$tagArgs += @("-a", $tagName, "-m", $tagMsg)
Invoke-External "git" $tagArgs "git tag $tagName"
Write-OK "Tagged: $tagName"

# ── Push ────────────────────────────────────────────────────────────────────
if ($SkipPush) {
    Write-Warn "Skipping push (-SkipPush). Commit and tag are local only."
    Write-Host "  To push manually: git push --atomic origin HEAD refs/tags/$tagName"
} else {
    Write-Step "Pushing to origin"
    Invoke-External "git" $pushArguments "git push --atomic origin HEAD refs/tags/$tagName"
    Write-OK "Pushed commit and tag to origin"
}

# ── Summary ─────────────────────────────────────────────────────────────────
Write-Host ""
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
Write-Host "  Release prepared: $tagName"            -ForegroundColor Green
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
Write-Host "  Version:    $currentVersion → $newVersion"
Write-Host "  Tag:        $tagName"
Write-Host "  Prerelease: $isPrerelease"
Write-Host "  Changelog:  $ChangelogFile"
if ($SkipPush) {
    Write-Host "  Push:       SKIPPED (commit + tag are local)"
} else {
    Write-Host "  Push:       done"
}
Write-Host ""
Write-Host "  Next: CI (release.yml) will build and create both GitHub Releases."
$remoteUrl = git -C $ScriptDir remote get-url origin 2>$null
if ($remoteUrl -match 'github\.com[:/](.+?)(?:\.git)?$') {
    $repoSlug = $Matches[1] -replace '\.git$', ''
    Write-Host "  Watch:   https://github.com/$repoSlug/actions"
}
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
exit 0
