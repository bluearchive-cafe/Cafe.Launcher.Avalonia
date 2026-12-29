function Invoke-LinuxDistributionPackaging {
    param(
        [Parameter(Mandatory)] [string]$RootDir,
        [Parameter(Mandatory)] [string]$ScriptDir,
        [Parameter(Mandatory)] [string]$PublishRoot,
        [Parameter(Mandatory)] [string]$BundleRoot,
        [Parameter(Mandatory)] [string]$DistributionDir,
        [Parameter(Mandatory)] [string]$LinuxAssetsDir,
        [Parameter(Mandatory)] [string]$DebianAssetsDir,
        [Parameter(Mandatory)] [string]$RpmAssetsDir,
        [Parameter(Mandatory)] [string]$Tag,
        [Parameter(Mandatory)] [psobject]$Version,
        [Parameter(Mandatory)] [string]$SourceDateEpoch,
        [Parameter(Mandatory)] [bool]$IsUnixHost,
        [string]$AppImageToolPath,
        [string]$AppImageRuntimePath
    )

    $artifacts = @()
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
    # macOS and Windows ship bsdtar, which lacks --sort and rejects GNU --mtime="@..."; require GNU tar.
    $tarExecutable = 'tar'
    if ($IsMacOS) {
        $gnuTar = Get-Command gtar -ErrorAction SilentlyContinue
        if ($null -eq $gnuTar) {
            throw "Creating the Linux tar.gz on macOS requires GNU tar (gtar); the built-in BSD tar is incompatible. Install it with 'brew install gnu-tar' (or package on Linux)."
        }
        $tarExecutable = $gnuTar.Source
    }
    elseif (-not $IsLinux) {
        $tarVersion = (& $tarExecutable --version 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0 -or $tarVersion -notmatch 'GNU tar') {
            throw "Creating the Linux tar.gz requires GNU tar; the built-in Windows bsdtar does not support --sort or GNU --mtime. Put GNU tar first on PATH or package Linux archives on Linux."
        }
    }
    Push-Location $DistributionDir
    try {
        & $tarExecutable --sort=name --mtime="@$SourceDateEpoch" --owner=0 --group=0 --numeric-owner -czf $linuxTarName -C $linuxPortableDir .
        if ($LASTEXITCODE -ne 0) {
            throw "tar failed for the Linux package."
        }
    }
    finally {
        Pop-Location
    }
    $artifacts += [pscustomobject]@{ Rid = "linux-x64"; Kind = "tar-gz"; Path = $linuxTarPath }

    if (-not $IsLinux) {
        return $artifacts
    }

    $linuxUpstreamVersion = ConvertTo-LinuxUpstreamVersion -Version $Version.VersionPrefix
    $artifacts += New-LinuxDebianPackage `
        -RootDir $RootDir -LinuxPublishDir $linuxPublishDir -BundleRoot $BundleRoot `
        -DistributionDir $DistributionDir -LinuxAssetsDir $LinuxAssetsDir -DebianAssetsDir $DebianAssetsDir `
        -Tag $Tag -Version $Version -LinuxUpstreamVersion $linuxUpstreamVersion
    $artifacts += New-LinuxRpmPackage `
        -LinuxPublishDir $linuxPublishDir -BundleRoot $BundleRoot -DistributionDir $DistributionDir `
        -LinuxAssetsDir $LinuxAssetsDir -RpmAssetsDir $RpmAssetsDir -Tag $Tag `
        -LinuxUpstreamVersion $linuxUpstreamVersion

    if ([string]::IsNullOrWhiteSpace($AppImageToolPath)) {
        Write-Warning "AppImage packaging skipped: pass -AppImageToolPath pointing at a Linux appimagetool build to produce the AppImage."
    }
    else {
        $artifacts += New-LinuxAppImagePackage `
            -RootDir $RootDir -LinuxPortableDir $linuxPortableDir -BundleRoot $BundleRoot `
            -DistributionDir $DistributionDir -LinuxAssetsDir $LinuxAssetsDir -Tag $Tag `
            -AppImageToolPath $AppImageToolPath -AppImageRuntimePath $AppImageRuntimePath
    }

    return $artifacts
}

function New-LinuxDebianPackage {
    param(
        [Parameter(Mandatory)] [string]$RootDir,
        [Parameter(Mandatory)] [string]$LinuxPublishDir,
        [Parameter(Mandatory)] [string]$BundleRoot,
        [Parameter(Mandatory)] [string]$DistributionDir,
        [Parameter(Mandatory)] [string]$LinuxAssetsDir,
        [Parameter(Mandatory)] [string]$DebianAssetsDir,
        [Parameter(Mandatory)] [string]$Tag,
        [Parameter(Mandatory)] [psobject]$Version,
        [Parameter(Mandatory)] [string]$LinuxUpstreamVersion
    )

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

    Copy-Item -Path (Join-Path $LinuxPublishDir "*") -Destination $debAppDir -Recurse -Force

    # Wrapper and desktop entry are generated from installer/linux/templates,
    # the same pair the rpm and pacman packages use.
    $debLaunchAssetsDir = Join-Path $BundleRoot "linux-x64/assets/deb"
    New-LinuxPackageAssets -LinuxAssetsDir $LinuxAssetsDir -PackageFormat "deb" -Destination $debLaunchAssetsDir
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

    $debianVersion = "$LinuxUpstreamVersion-1"
    $controlTemplate = Get-Content -Raw -LiteralPath (Join-Path $DebianAssetsDir "control")
    $control = $controlTemplate.Replace("{VERSION}", $debianVersion)
    Write-Utf8NoBomFile -Path (Join-Path $debControlDir "control") -Content $control

    $changelogDate = (& git -C $RootDir show -s --format=%aD HEAD 2>$null | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($changelogDate)) {
        $changelogDate = [DateTimeOffset]::UnixEpoch.ToString('r', [Globalization.CultureInfo]::InvariantCulture)
    }
    $changelog = "cafe-launcher ($debianVersion) unstable; urgency=medium`n`n  * Upstream release $($Version.VersionPrefix).`n`n -- BlueArchive Cafe contributors <bluearchive-cafe@users.noreply.github.com>  $changelogDate`n"
    $changelogPath = Join-Path $debDocDir "changelog.Debian"
    Write-Utf8NoBomFile -Path $changelogPath -Content $changelog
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
    return [pscustomobject]@{ Rid = "linux-x64"; Kind = "deb"; Path = $debPath }
}

function New-LinuxRpmPackage {
    param(
        [Parameter(Mandatory)] [string]$LinuxPublishDir,
        [Parameter(Mandatory)] [string]$BundleRoot,
        [Parameter(Mandatory)] [string]$DistributionDir,
        [Parameter(Mandatory)] [string]$LinuxAssetsDir,
        [Parameter(Mandatory)] [string]$RpmAssetsDir,
        [Parameter(Mandatory)] [string]$Tag,
        [Parameter(Mandatory)] [string]$LinuxUpstreamVersion
    )

    # RPM runs in parallel with deb: same published tree, same /opt layout, just
    # assembled by rpmbuild from installer/linux/rpm/cafe-launcher.spec. rpmbuild
    # executes each script section with a different working directory, so every
    # macro below is passed as an absolute path.
    $rpmTopDir = [System.IO.Path]::GetFullPath((Join-Path $BundleRoot "linux-x64/rpmbuild"))
    $rpmSpecPath = Join-Path $rpmTopDir "SPECS/cafe-launcher.spec"
    [void][System.IO.Directory]::CreateDirectory((Split-Path -Parent $rpmSpecPath))
    # ~ is RPM's prerelease ordering (1.1.0~beta.11 < 1.1.0), the same
    # normalized upstream version used by the Debian package.
    $rpmVersion = $LinuxUpstreamVersion
    $rpmSpec = (Get-Content -Raw -LiteralPath (Join-Path $RpmAssetsDir "cafe-launcher.spec")).Replace("{VERSION}", $rpmVersion)
    Write-Utf8NoBomFile -Path $rpmSpecPath -Content $rpmSpec

    # Same generated wrapper/desktop pair as the deb package, format marker "rpm".
    $rpmLaunchAssetsDir = Join-Path $BundleRoot "linux-x64/assets/rpm"
    New-LinuxPackageAssets -LinuxAssetsDir $LinuxAssetsDir -PackageFormat "rpm" -Destination $rpmLaunchAssetsDir

    Invoke-Checked "rpmbuild" @(
        "-bb",
        "--define", "_topdir $rpmTopDir",
        "--define", "app_dir $([System.IO.Path]::GetFullPath($LinuxPublishDir))",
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
    return [pscustomobject]@{ Rid = "linux-x64"; Kind = "rpm"; Path = $rpmPath }
}

function New-LinuxAppImagePackage {
    param(
        [Parameter(Mandatory)] [string]$RootDir,
        [Parameter(Mandatory)] [string]$LinuxPortableDir,
        [Parameter(Mandatory)] [string]$BundleRoot,
        [Parameter(Mandatory)] [string]$DistributionDir,
        [Parameter(Mandatory)] [string]$LinuxAssetsDir,
        [Parameter(Mandatory)] [string]$Tag,
        [Parameter(Mandatory)] [string]$AppImageToolPath,
        [string]$AppImageRuntimePath
    )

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

    Copy-Item -Path (Join-Path $LinuxPortableDir "*") -Destination $appBinDir -Recurse -Force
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
    New-LinuxDesktopEntry -LinuxAssetsDir $LinuxAssetsDir `
        -ExecBlock "Exec=Cafe.Launcher" `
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
    return [pscustomobject]@{ Rid = "linux-x64"; Kind = "AppImage"; Path = $appImagePath }
}
