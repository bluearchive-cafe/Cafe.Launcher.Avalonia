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
    # 包管理器分发格式使用发行版自带的 libmpv；便携格式则在独立暂存目录中
    # 随附固定版本的视频运行时及其 VA 回退库。
    $linuxPortableDir = Join-Path $BundleRoot 'linux-x64/portable'
    [void][System.IO.Directory]::CreateDirectory($linuxPortableDir)
    Copy-Item -Path (Join-Path $linuxPublishDir '*') -Destination $linuxPortableDir -Recurse -Force
    & (Join-Path $ScriptDir 'Restore-UnixVideoRuntime.ps1') -Rid 'linux-x64' -OutputDirectory $linuxPortableDir
    $linuxTarName = "Cafe.Launcher_${Tag}_linux-x64.tar.gz"
    $linuxTarPath = Join-Path $DistributionDir $linuxTarName
    if (-not $IsUnixHost) {
        Write-Warning "Non-Unix host: the tar.gz may lose executable bits. Build the Linux archive from Linux for release (the release workflow does this)."
    }
    # 使用相对归档名打包：GNU tar 会将 "E:\...\x.tar.gz" 解析为远程主机路径。
    # Windows 自带的 bsdtar 不支持 --sort 且拒绝 GNU 的 --mtime="@..."，因此必须使用 GNU tar。
    $tarExecutable = 'tar'
    if (-not $IsLinux) {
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

    # 包装脚本与桌面入口由 installer/linux/templates 生成，
    # 与 rpm 和 pacman 包共用同一套模板。
    $debLaunchAssetsDir = Join-Path $BundleRoot "linux-x64/assets/deb"
    New-LinuxPackageAssets -LinuxAssetsDir $LinuxAssetsDir -PackageFormat "deb" -Destination $debLaunchAssetsDir
    Copy-Item -LiteralPath (Join-Path $debLaunchAssetsDir "cafe-launcher") -Destination (Join-Path $debBinDir "cafe-launcher") -Force
    Copy-Item -LiteralPath (Join-Path $debLaunchAssetsDir "cafe-launcher.desktop") -Destination (Join-Path $debApplicationsDir "cafe-launcher.desktop") -Force
    Copy-Item -LiteralPath (Join-Path $LinuxAssetsDir "templates/cafe-launcher.metainfo.xml") -Destination (Join-Path $debMetainfoDir "cafe-launcher.metainfo.xml") -Force
    # Debian 多行字段以空格缩进，单独的点表示空行。直接嵌入随包分发的许可，避免维护两份正文。
    $licenseLines = Get-Content -LiteralPath (Join-Path $debAppDir 'LICENSE') | ForEach-Object { if ($_ -eq '') { ' .' } else { " $_" } }
    $copyright = Get-Content -Raw -LiteralPath (Join-Path $DebianAssetsDir 'copyright')
    Write-Utf8NoBomFile -Path (Join-Path $debDocDir 'copyright') -Content $copyright.Replace('{LICENSE}', ($licenseLines -join "`n"))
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

    # RPM 与 deb 并行构建：共用同一份发布输出和 /opt 布局，由 rpmbuild 按
    # installer/linux/rpm/cafe-launcher.spec 打包。rpmbuild 执行各脚本段时的
    # 工作目录不同，因此下方所有宏都传入绝对路径。
    $rpmTopDir = [System.IO.Path]::GetFullPath((Join-Path $BundleRoot "linux-x64/rpmbuild"))
    $rpmSpecPath = Join-Path $rpmTopDir "SPECS/cafe-launcher.spec"
    [void][System.IO.Directory]::CreateDirectory((Split-Path -Parent $rpmSpecPath))
    # ~ 表示 RPM 的预发布排序（1.1.0~beta.11 < 1.1.0），与 Debian 包使用相同的
    # 归一化上游版本号。
    $rpmVersion = $LinuxUpstreamVersion
    $rpmSpec = (Get-Content -Raw -LiteralPath (Join-Path $RpmAssetsDir "cafe-launcher.spec")).Replace("{VERSION}", $rpmVersion)
    Write-Utf8NoBomFile -Path $rpmSpecPath -Content $rpmSpec

    # 与 deb 包使用同一套生成的包装脚本/桌面入口，包格式标记为 "rpm"。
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

    # 仅向 AppImage 发布更新助手可执行文件，不包含在 Linux 系统包或 tar.gz 中。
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

    # 验证 AppImage 运行时及其根 AppRun 入口。--version 分支会在启动 Avalonia
    # 前退出，因此可在无头 CI runner 上运行，同时仍能验证打包的 .NET apphost 加载。
    Invoke-Checked $appImagePath @(
        "--appimage-extract-and-run",
        "--version"
    ) "The generated AppImage failed its startup smoke test."
    return [pscustomobject]@{ Rid = "linux-x64"; Kind = "AppImage"; Path = $appImagePath }
}
