[CmdletBinding()]
param(
    [string]$Tag,
    [string[]]$Rids = @("win-x64"),
    [switch]$SkipPublish,
    [string]$AppImageToolPath,
    [string]$AppImageRuntimePath
)

. "$PSScriptRoot/ScriptCommon.ps1"
. "$PSScriptRoot/Distribution/DistributionHelpers.ps1"
. "$PSScriptRoot/Distribution/Package-MacOSDistribution.ps1"
. "$PSScriptRoot/Distribution/Package-LinuxDistribution.ps1"

$RootDir = Initialize-RepoScript
$ScriptDir = $PSScriptRoot
$ArtifactsDir = Join-Path $RootDir "artifacts"
$PublishRoot = Join-Path $ArtifactsDir "publish"
$DistributionDir = Join-Path $ArtifactsDir "distribution"
$BundleRoot = Join-Path $ArtifactsDir "bundle"
$MacOSAssetsDir = Join-Path $RootDir "installer/macos"
$LinuxAssetsDir = Join-Path $RootDir "installer/linux"
$DebianAssetsDir = Join-Path $LinuxAssetsDir "debian"
$RpmAssetsDir = Join-Path $LinuxAssetsDir "rpm"

if ([string]::IsNullOrWhiteSpace($env:SOURCE_DATE_EPOCH)) {
    $sourceDateEpoch = (& git -C $RootDir show -s --format=%ct HEAD 2>$null | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or $sourceDateEpoch -notmatch '^\d+$') {
        $sourceDateEpoch = '315532800' # 1980-01-01, the minimum ZIP timestamp.
    }
    $env:SOURCE_DATE_EPOCH = $sourceDateEpoch
}
else {
    $sourceDateEpoch = $env:SOURCE_DATE_EPOCH
}

$version = & (Join-Path $ScriptDir "Read-LauncherVersion.ps1") -Tag $Tag
$ProjectPath = $version.ProjectPath
$Tag = $version.Tag

$allowedRids = @("win-x64", "osx-arm64", "linux-x64")
# Normalize "a,b,c" into separate RIDs: pwsh -File passes comma lists as one literal string.
$Rids = Split-ArgumentList -Values $Rids
$unknownRids = @($Rids | Where-Object { $allowedRids -notcontains $_ })
if ($unknownRids.Count -gt 0) {
    throw "Unsupported RID(s): $($unknownRids -join ', '). Allowed RIDs: $($allowedRids -join ', ')."
}
$Rids = @($Rids | Select-Object -Unique)
$IsUnixHost = $IsLinux -or $IsMacOS

if (-not $SkipPublish -and $Rids -contains "win-x64" -and -not $IsWindows) {
    throw "Publishing the win-x64 Native AOT launcher and updater requires a Windows host. Use -SkipPublish with Windows-built publish output for packaging only."
}

if ($SkipPublish) {
    foreach ($rid in $Rids) {
        $existingPublishDir = Join-Path $PublishRoot $rid
        Assert-NonEmptyDirectory `
            -Path $existingPublishDir `
            -MissingMessage "SkipPublish requires an existing publish output at '$existingPublishDir'." `
            -EmptyMessage "SkipPublish requires an existing publish output at '$existingPublishDir'."
    }
}

Remove-Item -LiteralPath $DistributionDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $BundleRoot -Recurse -Force -ErrorAction SilentlyContinue
[void][System.IO.Directory]::CreateDirectory($DistributionDir)
[void][System.IO.Directory]::CreateDirectory($BundleRoot)

. "$ScriptDir/PackageLockSnapshot.ps1"
$lockSnapshot = Save-PackageLockSnapshot -RootDirectories @("$RootDir/src", "$RootDir/tests")
$artifacts = @()
try {
    if (-not $SkipPublish) {
        Remove-Item -LiteralPath $PublishRoot -Recurse -Force -ErrorAction SilentlyContinue

        foreach ($rid in $Rids) {
            $publishDir = Join-Path $PublishRoot $rid
            [void][System.IO.Directory]::CreateDirectory($publishDir)
            # The SDK clears RuntimeIdentifier on RID-agnostic project references. Pass the
            # media asset target separately so UI never falls back to the build host's RID.
            Invoke-Checked "dotnet" @("publish", $ProjectPath, "-c", "Release", "-r", $rid, "-p:BackgroundVideoRid=$rid", "-o", $publishDir) "dotnet publish failed for RID '$rid'."

            # The archives redistribute the .NET runtime and the NuGet dependencies, so the license
            # disclosure has to travel with the binaries rather than only living in the repository:
            # every packaging step below (zip, .app, tar.gz, deb, AppImage) copies this directory.
            foreach ($noticeFile in @("LICENSE", "THIRD-PARTY-NOTICES.md")) {
                Copy-Item -LiteralPath (Join-Path $RootDir $noticeFile) -Destination (Join-Path $publishDir $noticeFile) -Force
            }

            # Windows self-update helper: a self-contained single-file executable dropped
            # alongside the app. It is copied to a temp directory at apply time, so it never
            # has to overwrite itself while running. Only the win-x64 package ships it.
            if ($rid -eq "win-x64") {
                $updaterProject = Join-Path $RootDir "src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"
                Invoke-Checked "dotnet" @("publish", $updaterProject, "-c", "Release", "-r", "win-x64", "-o", $publishDir) "dotnet publish failed for the update helper on RID '$rid'."
            }
        }
    }

    if ($Rids -contains "win-x64") {
        & (Join-Path $ScriptDir "Test-WindowsPublishOutput.ps1") -PublishDir (Join-Path $PublishRoot "win-x64")
        $winZipPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_win-x64.zip"
        New-DeterministicZip -SourceDirectory (Join-Path $PublishRoot "win-x64") -Destination $winZipPath -SourceDateEpoch $sourceDateEpoch
        $artifacts += [pscustomobject]@{ Rid = "win-x64"; Kind = "zip"; Path = $winZipPath }
    }

    if ($Rids -contains "osx-arm64") {
        $artifacts += Invoke-MacOSDistributionPackaging `
            -ScriptDir $ScriptDir -PublishRoot $PublishRoot -BundleRoot $BundleRoot `
            -DistributionDir $DistributionDir -MacOSAssetsDir $MacOSAssetsDir `
            -Tag $Tag -Version $version -SourceDateEpoch $sourceDateEpoch -IsUnixHost $IsUnixHost
    }

    if ($Rids -contains "linux-x64") {
        $artifacts += Invoke-LinuxDistributionPackaging `
            -RootDir $RootDir -ScriptDir $ScriptDir -PublishRoot $PublishRoot -BundleRoot $BundleRoot `
            -DistributionDir $DistributionDir -LinuxAssetsDir $LinuxAssetsDir `
            -DebianAssetsDir $DebianAssetsDir -RpmAssetsDir $RpmAssetsDir `
            -Tag $Tag -Version $version -SourceDateEpoch $sourceDateEpoch -IsUnixHost $IsUnixHost `
            -AppImageToolPath $AppImageToolPath -AppImageRuntimePath $AppImageRuntimePath
    }

    foreach ($artifact in $artifacts) {
        if (-not (Test-Path -LiteralPath $artifact.Path -PathType Leaf)) {
            throw "Expected artifact was not created: $($artifact.Path)"
        }
    }
}
finally {
    Restore-PackageLockSnapshot -Snapshot $lockSnapshot
}

$artifacts
