[CmdletBinding()]
param(
    [string]$Tag,
    [string[]]$Rids = @("win-x64"),
    [switch]$SkipPublish,
    [string]$AppImageToolPath,
    [string]$AppImageRuntimePath
)

. "$PSScriptRoot/ScriptCommon.ps1"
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
$Rids = @($Rids | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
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
        if (-not (Test-Path -LiteralPath $existingPublishDir -PathType Container) -or
            -not (@(Get-ChildItem -LiteralPath $existingPublishDir -Force).Count -gt 0)) {
            throw "SkipPublish requires an existing publish output at '$existingPublishDir'."
        }
    }
}

function Set-UnixExecutableBit {
    param(
        [Parameter(Mandatory)]
        [string[]]$Paths
    )

    foreach ($path in $Paths) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            & chmod +x $path
            if ($LASTEXITCODE -ne 0) {
                throw "chmod +x failed for '$path'."
            }
        }
    }
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory)]
        [string]$SourceDirectory,
        [Parameter(Mandatory)]
        [string]$Destination
    )

    Add-Type -AssemblyName System.IO.Compression.ZipFile
    Remove-Item -LiteralPath $Destination -Force -ErrorAction SilentlyContinue
    $archive = [System.IO.Compression.ZipFile]::Open($Destination, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $timestamp = [DateTimeOffset]::FromUnixTimeSeconds([long]$sourceDateEpoch)
        $files = Get-ChildItem -LiteralPath $SourceDirectory -File -Recurse | Sort-Object FullName
        foreach ($file in $files) {
            $entryName = [System.IO.Path]::GetRelativePath($SourceDirectory, $file.FullName).Replace('\', '/')
            $entry = $archive.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $timestamp
            $entryStream = $entry.Open()
            $fileStream = $file.OpenRead()
            try {
                $fileStream.CopyTo($entryStream)
            }
            finally {
                $fileStream.Dispose()
                $entryStream.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}

function New-LinuxDesktopEntry {
    param(
        [Parameter(Mandatory)]
        [string]$ExecBlock,
        [Parameter(Mandatory)]
        [string]$Destination
    )

    # One desktop template holds the KDE/localized fields; only the command block
    # differs. Package installs run /usr/bin/cafe-launcher and declare TryExec so
    # the entry hides when the binary is gone; the AppImage has no binary on PATH
    # and must omit TryExec or the entry would always be hidden.
    $templatePath = Join-Path $LinuxAssetsDir "templates/cafe-launcher.desktop"
    $desktop = (Get-Content -Raw -Encoding UTF8 -LiteralPath $templatePath).Replace("{EXEC_BLOCK}", $ExecBlock)
    [System.IO.File]::WriteAllText($Destination, $desktop, [System.Text.UTF8Encoding]::new($false))
}

function New-LinuxPackageAssets {
    param(
        [Parameter(Mandatory)]
        [string]$PackageFormat,
        [Parameter(Mandatory)]
        [string]$Destination
    )

    # The deb, rpm and pacman wrappers and their desktop entry differ only in the
    # package-format marker, so all three are produced from one template pair
    # instead of three committed copies. The wrapper must be written with LF: a
    # CRLF #!/bin/sh lands in the package and the kernel cannot exec it.
    $templatesDir = Join-Path $LinuxAssetsDir "templates"
    [void][System.IO.Directory]::CreateDirectory($Destination)

    $wrapper = Get-Content -Raw -LiteralPath (Join-Path $templatesDir "cafe-launcher")
    $wrapper = $wrapper.Replace("{PACKAGE_FORMAT}", $PackageFormat).Replace("{APP_DIR}", "/opt/cafe-launcher")
    [System.IO.File]::WriteAllText(
        (Join-Path $Destination "cafe-launcher"),
        $wrapper,
        [System.Text.UTF8Encoding]::new($false))
    New-LinuxDesktopEntry -ExecBlock "Exec=cafe-launcher`nTryExec=cafe-launcher" `
        -Destination (Join-Path $Destination "cafe-launcher.desktop")

    Set-UnixExecutableBit -Paths @((Join-Path $Destination "cafe-launcher"))
}

function ConvertTo-LinuxUpstreamVersion {
    param(
        [Parameter(Mandatory)]
        [string]$Version
    )

    # SemVer permits hyphens inside prerelease identifiers, while RPM forbids
    # hyphens in Version and Debian treats the final hyphen as its revision
    # separator. Keep the first hyphen's ordering meaning and normalize any
    # remaining prerelease hyphens to dots for both package managers.
    $match = [regex]::Match(
        $Version,
        '^(?<core>[0-9]+\.[0-9]+\.[0-9]+)(?:-(?<prerelease>[0-9A-Za-z.-]+))?(?<metadata>\+[0-9A-Za-z.-]+)?$')
    if (-not $match.Success) {
        throw "Cannot convert non-SemVer version '$Version' to a Linux package version."
    }

    $converted = $match.Groups['core'].Value
    if ($match.Groups['prerelease'].Success) {
        $converted += '~' + $match.Groups['prerelease'].Value.Replace('-', '.')
    }
    if ($match.Groups['metadata'].Success) {
        $converted += $match.Groups['metadata'].Value.Replace('-', '.')
    }

    return $converted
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
    New-DeterministicZip -SourceDirectory (Join-Path $PublishRoot "win-x64") -Destination $winZipPath
    $artifacts += [pscustomobject]@{ Rid = "win-x64"; Kind = "zip"; Path = $winZipPath }
}

if ($Rids -contains "osx-arm64") {
    $bundleParent = Join-Path $BundleRoot "osx-arm64"
    $appDirectory = Join-Path $bundleParent "Cafe Launcher.app"
    $contentsDir = Join-Path $appDirectory "Contents"
    $macOsDir = Join-Path $contentsDir "MacOS"
    $resourcesDir = Join-Path $contentsDir "Resources"
    [void][System.IO.Directory]::CreateDirectory($macOsDir)
    [void][System.IO.Directory]::CreateDirectory($resourcesDir)

    Copy-Item -Path (Join-Path $PublishRoot "osx-arm64/*") -Destination $macOsDir -Recurse -Force
    & (Join-Path $ScriptDir 'Restore-UnixVideoRuntime.ps1') -Rid 'osx-arm64' -OutputDirectory $macOsDir

    $plistTemplate = Get-Content -Raw -LiteralPath (Join-Path $MacOSAssetsDir "Info.plist")
    $plist = $plistTemplate.Replace("{VERSION}", $version.VersionPrefix).Replace("{FILE_VERSION}", $version.FileVersion)
    [System.IO.File]::WriteAllText((Join-Path $contentsDir "Info.plist"), $plist, [System.Text.UTF8Encoding]::new($false))

    $icnsSource = Join-Path $MacOSAssetsDir "app-icon.icns"
    if (Test-Path -LiteralPath $icnsSource) {
        Copy-Item -LiteralPath $icnsSource -Destination (Join-Path $resourcesDir "app-icon.icns") -Force
    }
    else {
        Write-Warning "installer/macos/app-icon.icns is missing; the bundle will have no Dock icon. Run scripts/New-AppIconAssets.ps1 to generate it."
    }

    if ($IsUnixHost) {
        Set-UnixExecutableBit -Paths @(
            (Join-Path $macOsDir "Cafe.Launcher"),
            (Join-Path $macOsDir "createdump")
        )

        $osxZipPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_osx-arm64.zip"
        Push-Location $bundleParent
        try {
            if ($IsLinux) {
                Invoke-Checked "find" @("Cafe Launcher.app", "-exec", "touch", "-h", "-d", "@$sourceDateEpoch", "{}", "+") "Could not normalize macOS bundle timestamps."
            }
            $zipEntries = @(& find "Cafe Launcher.app" -print | Sort-Object)
            $zipEntries | & zip -X -y $osxZipPath -@
            if ($LASTEXITCODE -ne 0) {
                throw "zip failed for the macOS bundle."
            }
        }
        finally {
            Pop-Location
        }
    }
    else {
        Write-Warning "Non-Unix host: the macOS bundle is created without executable bits and falls back to Compress-Archive. Build the macOS archive from Linux/macOS for release (the release workflow does this)."
        $osxZipPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_osx-arm64.zip"
        Compress-Archive -Path $appDirectory -DestinationPath $osxZipPath -Force
    }

    $artifacts += [pscustomobject]@{ Rid = "osx-arm64"; Kind = "app-bundle-zip"; Path = $osxZipPath }
    $caskPath = Join-Path $DistributionDir 'cafe-launcher.rb'
    $zipHash = (Get-FileHash -LiteralPath $osxZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $cask = @"
cask "cafe-launcher" do
  version "$($version.VersionPrefix)"
  sha256 "$zipHash"
  url "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/$Tag/Cafe.Launcher_${Tag}_osx-arm64.zip"
  name "Cafe Launcher"
  desc "Launcher for Blue Archive"
  homepage "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia"
  depends_on :macos
  depends_on arch: :arm64
  depends_on formula: "mpv"
  app "Cafe Launcher.app"
end
"@
    [System.IO.File]::WriteAllText($caskPath, $cask + "`n", [System.Text.UTF8Encoding]::new($false))
    $artifacts += [pscustomobject]@{ Rid = "osx-arm64"; Kind = "homebrew-cask"; Path = $caskPath }
}

if ($Rids -contains "linux-x64") {
    $linuxPublishDir = Join-Path $PublishRoot "linux-x64"
    if (Test-Path -LiteralPath (Join-Path $linuxPublishDir 'libmpv/linux-x64')) {
        throw 'Linux package-managed publish output must not contain a bundled video runtime.'
    }
    # Package-managed builds use the distro's libmpv. Portable formats carry
    # the pinned runtime and its VA fallback in a separate staging tree.
    $linuxPortableDir = Join-Path $BundleRoot 'linux-x64/portable'
    [void][System.IO.Directory]::CreateDirectory($linuxPortableDir)
    Copy-Item -Path (Join-Path $linuxPublishDir '*') -Destination $linuxPortableDir -Recurse -Force
    & (Join-Path $ScriptDir 'Restore-UnixVideoRuntime.ps1') -Rid 'linux-x64' -OutputDirectory $linuxPortableDir
    $linuxTarName = "Cafe.Launcher_${Tag}_linux-x64.tar.gz"
    $linuxTarPath = Join-Path $DistributionDir $linuxTarName
    if (-not $IsUnixHost) {
        Write-Warning "Non-Unix host: the tar.gz may lose executable bits. Build the Linux archive from Linux for release (the release workflow does this)."
    }
    # Pack with a relative archive name: GNU tar reads "E:\...\x.tar.gz" as a remote host path.
    # macOS ships bsdtar, which lacks --sort and rejects GNU --mtime="@..."; require gtar there.
    $tarExecutable = 'tar'
    if ($IsMacOS) {
        $gnuTar = Get-Command gtar -ErrorAction SilentlyContinue
        if ($null -eq $gnuTar) {
            throw "Creating the Linux tar.gz on macOS requires GNU tar (gtar); the built-in BSD tar is incompatible. Install it with 'brew install gnu-tar' (or package on Linux)."
        }
        $tarExecutable = $gnuTar.Source
    }
    Push-Location $DistributionDir
    try {
        & $tarExecutable --sort=name --mtime="@$sourceDateEpoch" --owner=0 --group=0 --numeric-owner -czf $linuxTarName -C $linuxPortableDir .
        if ($LASTEXITCODE -ne 0) {
            throw "tar failed for the Linux package."
        }
    }
    finally {
        Pop-Location
    }
    $artifacts += [pscustomobject]@{ Rid = "linux-x64"; Kind = "tar-gz"; Path = $linuxTarPath }

    if ($IsLinux) {
        $debRoot = Join-Path $BundleRoot "linux-x64/deb-root"
        $debControlDir = Join-Path $debRoot "DEBIAN"
        $debAppDir = Join-Path $debRoot "opt/cafe-launcher"
        $debBinDir = Join-Path $debRoot "usr/bin"
        $debApplicationsDir = Join-Path $debRoot "usr/share/applications"
        $debMetainfoDir = Join-Path $debRoot "usr/share/metainfo"
        $debDocDir = Join-Path $debRoot "usr/share/doc/cafe-launcher"
        $debIcon256Dir = Join-Path $debRoot "usr/share/icons/hicolor/256x256/apps"
        $debIcon512Dir = Join-Path $debRoot "usr/share/icons/hicolor/512x512/apps"
        foreach ($directory in @(
            $debControlDir,
            $debAppDir,
            $debBinDir,
            $debApplicationsDir,
            $debMetainfoDir,
            $debDocDir,
            $debIcon256Dir,
            $debIcon512Dir
        )) {
            [void][System.IO.Directory]::CreateDirectory($directory)
        }

        Copy-Item -Path (Join-Path $linuxPublishDir "*") -Destination $debAppDir -Recurse -Force

        # Wrapper and desktop entry are generated from installer/linux/templates,
        # the same pair the rpm and pacman packages use.
        $debLaunchAssetsDir = Join-Path $BundleRoot "linux-x64/assets/deb"
        New-LinuxPackageAssets -PackageFormat "deb" -Destination $debLaunchAssetsDir
        Copy-Item -LiteralPath (Join-Path $debLaunchAssetsDir "cafe-launcher") -Destination (Join-Path $debBinDir "cafe-launcher") -Force
        Copy-Item -LiteralPath (Join-Path $debLaunchAssetsDir "cafe-launcher.desktop") -Destination (Join-Path $debApplicationsDir "cafe-launcher.desktop") -Force
        Copy-Item -LiteralPath (Join-Path $LinuxAssetsDir "templates/cafe-launcher.metainfo.xml") -Destination (Join-Path $debMetainfoDir "cafe-launcher.metainfo.xml") -Force
        Copy-Item -LiteralPath (Join-Path $DebianAssetsDir "copyright") -Destination (Join-Path $debDocDir "copyright") -Force
        Copy-Item -LiteralPath (Join-Path $RootDir "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $debDocDir "THIRD-PARTY-NOTICES.md") -Force

        foreach ($size in @(256, 512)) {
            $iconSource = Join-Path $LinuxAssetsDir "app-icon-$size.png"
            if (-not (Test-Path -LiteralPath $iconSource -PathType Leaf)) {
                throw "Debian packaging requires installer/linux/app-icon-$size.png. Run scripts/New-AppIconAssets.ps1 to regenerate it."
            }

            $iconDestinationDir = if ($size -eq 256) { $debIcon256Dir } else { $debIcon512Dir }
            Copy-Item -LiteralPath $iconSource -Destination (Join-Path $iconDestinationDir "cafe-launcher.png") -Force
        }

        $linuxUpstreamVersion = ConvertTo-LinuxUpstreamVersion -Version $version.VersionPrefix
        $debianVersion = "$linuxUpstreamVersion-1"
        $controlTemplate = Get-Content -Raw -LiteralPath (Join-Path $DebianAssetsDir "control")
        $control = $controlTemplate.Replace("{VERSION}", $debianVersion)
        [System.IO.File]::WriteAllText(
            (Join-Path $debControlDir "control"),
            $control,
            [System.Text.UTF8Encoding]::new($false))

        $changelogDate = (& git -C $RootDir show -s --format=%aD HEAD 2>$null | Select-Object -First 1)
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($changelogDate)) {
            $changelogDate = [DateTimeOffset]::UnixEpoch.ToString('r', [Globalization.CultureInfo]::InvariantCulture)
        }
        $changelog = "cafe-launcher ($debianVersion) unstable; urgency=medium`n`n  * Upstream release $($version.VersionPrefix).`n`n -- BlueArchive Cafe contributors <bluearchive-cafe@users.noreply.github.com>  $changelogDate`n"
        $changelogPath = Join-Path $debDocDir "changelog.Debian"
        [System.IO.File]::WriteAllText($changelogPath, $changelog, [System.Text.UTF8Encoding]::new($false))
        Invoke-Checked "gzip" @("-9n", $changelogPath) "gzip failed for the Debian changelog."

        Set-UnixExecutableBit -Paths @(
            (Join-Path $debAppDir "Cafe.Launcher"),
            (Join-Path $debAppDir "createdump"),
            (Join-Path $debBinDir "cafe-launcher")
        )

        $debPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_linux-x64.deb"
        Invoke-Checked "dpkg-deb" @(
            "--root-owner-group",
            "--build",
            $debRoot,
            $debPath
        ) "dpkg-deb failed for the Linux Debian package."
        Invoke-Checked "dpkg-deb" @("--info", $debPath) "The generated Debian package metadata is invalid."
        $artifacts += [pscustomobject]@{ Rid = "linux-x64"; Kind = "deb"; Path = $debPath }

        # RPM runs in parallel with deb: same published tree, same /opt layout, just
        # assembled by rpmbuild from installer/linux/rpm/cafe-launcher.spec. rpmbuild
        # executes each script section with a different working directory, so every
        # macro below is passed as an absolute path.
        $rpmTopDir = [System.IO.Path]::GetFullPath((Join-Path $BundleRoot "linux-x64/rpmbuild"))
        $rpmSpecPath = Join-Path $rpmTopDir "SPECS/cafe-launcher.spec"
        [void][System.IO.Directory]::CreateDirectory((Split-Path -Parent $rpmSpecPath))
        # ~ is RPM's prerelease ordering (1.1.0~beta.11 < 1.1.0), the same
        # normalized upstream version used by the Debian package.
        $rpmVersion = $linuxUpstreamVersion
        $rpmSpec = (Get-Content -Raw -LiteralPath (Join-Path $RpmAssetsDir "cafe-launcher.spec")).Replace("{VERSION}", $rpmVersion)
        [System.IO.File]::WriteAllText($rpmSpecPath, $rpmSpec, [System.Text.UTF8Encoding]::new($false))

        # Same generated wrapper/desktop pair as the deb package, format marker "rpm".
        $rpmLaunchAssetsDir = Join-Path $BundleRoot "linux-x64/assets/rpm"
        New-LinuxPackageAssets -PackageFormat "rpm" -Destination $rpmLaunchAssetsDir

        Invoke-Checked "rpmbuild" @(
            "-bb",
            "--define", "_topdir $rpmTopDir",
            "--define", "app_dir $([System.IO.Path]::GetFullPath($linuxPublishDir))",
            "--define", "asset_dir $([System.IO.Path]::GetFullPath($rpmLaunchAssetsDir))",
            "--define", "icon_dir $([System.IO.Path]::GetFullPath($LinuxAssetsDir))",
            "--define", "template_dir $([System.IO.Path]::GetFullPath((Join-Path $LinuxAssetsDir 'templates')))",
            $rpmSpecPath
        ) "rpmbuild failed for the Linux RPM package."

        $builtRpms = @(Get-ChildItem -LiteralPath (Join-Path $rpmTopDir "RPMS") -Filter "*.rpm" -Recurse -File)
        if ($builtRpms.Count -ne 1) {
            throw "rpmbuild must produce exactly one RPM in '$rpmTopDir/RPMS', found $($builtRpms.Count)."
        }

        $rpmPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_linux-x64.rpm"
        Copy-Item -LiteralPath $builtRpms[0].FullName -Destination $rpmPath -Force
        Invoke-Checked "rpm" @(
            "-qp",
            "--queryformat",
            "%{NAME} %{VERSION}-%{RELEASE} %{ARCH}`n",
            $rpmPath
        ) "The generated RPM metadata is invalid."
        $artifacts += [pscustomobject]@{ Rid = "linux-x64"; Kind = "rpm"; Path = $rpmPath }

        if ([string]::IsNullOrWhiteSpace($AppImageToolPath)) {
            Write-Warning "AppImage packaging skipped: pass -AppImageToolPath pointing at a Linux appimagetool build to produce the AppImage."
        }
        else {
            if ([string]::IsNullOrWhiteSpace($AppImageRuntimePath) -or
                -not (Test-Path -LiteralPath $AppImageRuntimePath -PathType Leaf)) {
                throw "AppImage packaging requires -AppImageRuntimePath pointing at a pinned type2 runtime file."
            }

            $appDirRoot = Join-Path $BundleRoot "linux-x64/AppDir"
            $appBinDir = Join-Path $appDirRoot "usr/bin"
            $hicolorDir = Join-Path $appDirRoot "usr/share/icons/hicolor/256x256/apps"
            $appMetainfoDir = Join-Path $appDirRoot "usr/share/metainfo"
            [void][System.IO.Directory]::CreateDirectory($appBinDir)
            [void][System.IO.Directory]::CreateDirectory($hicolorDir)
            [void][System.IO.Directory]::CreateDirectory($appMetainfoDir)

            Copy-Item -Path (Join-Path $linuxPortableDir "*") -Destination $appBinDir -Recurse -Force
            Set-UnixExecutableBit -Paths @(
                (Join-Path $appBinDir "Cafe.Launcher"),
                (Join-Path $appBinDir "createdump")
            )

            # Publish only the helper executable into the AppImage, not the Linux system packages or tarball.
            $updaterProject = Join-Path $RootDir "src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"
            $updaterOutput = Join-Path $BundleRoot "linux-x64/updater"
            Invoke-Checked "dotnet" @("publish", $updaterProject, "-c", "Release", "-r", "linux-x64", "-o", $updaterOutput) "dotnet publish failed for the AppImage update helper."
            $appImageHelper = Join-Path $appBinDir "Cafe.Launcher.Updater"
            Copy-Item -LiteralPath (Join-Path $updaterOutput "Cafe.Launcher.Updater") -Destination $appImageHelper -Force
            Set-UnixExecutableBit -Paths @($appImageHelper)
            Invoke-Checked $appImageHelper @("--help") "The AppImage update helper failed its startup smoke test."

            $appRunPath = Join-Path $appDirRoot "AppRun"
            Copy-Item -LiteralPath (Join-Path $LinuxAssetsDir "appimage/AppRun") -Destination $appRunPath -Force
            New-LinuxDesktopEntry -ExecBlock "Exec=Cafe.Launcher" `
                -Destination (Join-Path $appDirRoot "cafe-launcher.desktop")
            Copy-Item -LiteralPath (Join-Path $LinuxAssetsDir "templates/cafe-launcher.metainfo.xml") -Destination (Join-Path $appMetainfoDir "cafe-launcher.metainfo.xml") -Force
            Set-UnixExecutableBit -Paths @($appRunPath)
            Invoke-Checked "test" @("-x", $appRunPath) "AppDir/AppRun is missing or is not executable."

            $iconSource = Join-Path $LinuxAssetsDir "app-icon-256.png"
            if (Test-Path -LiteralPath $iconSource) {
                Copy-Item -LiteralPath $iconSource -Destination (Join-Path $hicolorDir "cafe-launcher.png") -Force
                Copy-Item -LiteralPath $iconSource -Destination (Join-Path $appDirRoot "cafe-launcher.png") -Force
                New-Item -ItemType SymbolicLink -Path (Join-Path $appDirRoot ".DirIcon") -Target "cafe-launcher.png" -Force | Out-Null
            }
            else {
                Write-Warning "installer/linux/app-icon-256.png is missing; the AppImage will have no icon. Run scripts/New-AppIconAssets.ps1 to generate it."
            }

            $appImagePath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_linux-x64.AppImage"
            Invoke-Checked $AppImageToolPath @(
                "--appimage-extract-and-run",
                "--runtime-file",
                $AppImageRuntimePath,
                $appDirRoot,
                $appImagePath
            ) "appimagetool failed for the Linux AppImage."
            Set-UnixExecutableBit -Paths @($appImagePath)

            # Exercise the AppImage runtime and its root AppRun entry point. The
            # --version path exits before Avalonia starts, so this works on a
            # headless CI runner while still loading the packaged .NET apphost.
            Invoke-Checked $appImagePath @(
                "--appimage-extract-and-run",
                "--version"
            ) "The generated AppImage failed its startup smoke test."
            $artifacts += [pscustomobject]@{ Rid = "linux-x64"; Kind = "AppImage"; Path = $appImagePath }
        }
    }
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
