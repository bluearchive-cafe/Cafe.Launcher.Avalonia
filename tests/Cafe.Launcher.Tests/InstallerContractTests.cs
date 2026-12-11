using System.Text.Json;

namespace Cafe.Launcher.Tests;

public sealed class InstallerContractTests
{
    public static TheoryData<string, string[], string[], string[]> FileLiteralContracts => new()
    {
        {
            "installer/linux/debian/control",
            [
                "libmpv2 (>= 0.37)",
                "Version: {VERSION}",
                "Architecture: amd64",
                "libgssapi-krb5-2",
                "libssl3t64 | libssl3",
                "hicolor-icon-theme"
            ],
            [],
            []
        },
        {
            "installer/linux/rpm/cafe-launcher.spec",
            [
                "Requires:       libmpv.so.2()(64bit)",
                "Name:           cafe-launcher",
                "Version:        {VERSION}",
                "BuildArch:      x86_64",
                "%global debug_package %{nil}",
                "%global __os_install_post %{nil}",
                "Requires:       libX11.so.6()(64bit)",
                "Requires:       libssl.so.3()(64bit)",
                "Requires:       libgssapi_krb5.so.2()(64bit)",
                "%global __requires_exclude ^liblttng-ust[.]so[.]0",
                "Recommends:     liblttng-ust.so.0()(64bit)",
                "libicuuc.so.78()(64bit) or",
                "MIT AND Apache-2.0 AND BSD-2-Clause",
                "%{buildroot}/opt/cafe-launcher",
                "\n/opt/cafe-launcher",
                "%{_datadir}/applications/cafe-launcher.desktop",
                "%{_datadir}/icons/hicolor/256x256/apps/cafe-launcher.png"
            ],
            ["Requires:       liblttng-ust.so.0()(64bit)"],
            []
        },
        {
            "installer/linux/arch/PKGBUILD",
            [
                "'mpv'",
                "sed -e 's/{PACKAGE_FORMAT}/pacman/' -e 's|{APP_DIR}|/usr/lib/cafe-launcher|'",
                "sed 's/{EXEC_BLOCK}/Exec=cafe-launcher\\nTryExec=cafe-launcher/'",
                "sha256sums=('SKIP')",
                "makedepends=('dotnet-sdk-10.0' 'git')",
                "'libunwind'",
                "'lttng-ust2.12'",
                "'hicolor-icon-theme'",
                "$pkgdir/usr/lib/cafe-launcher",
                "UtcNow.ToString",
                "SOURCE_DATE_EPOCH=$(git show -s --format=%ct HEAD)",
                "sed -i 's/\"version\": \"10\\.0\\.[0-9]*\"/\"version\": \"10.0.100\"/' global.json",
                "export AVALONIA_TELEMETRY_OPTOUT=1",
                "export NUGET_PACKAGES=\"$srcdir/nuget-packages\"",
                "-p:RestoreLockedMode=false",
                "-p:PathMap=\"$PWD=/_/\"",
                "-p:DebugType=none",
                "check() {",
                "\"$srcdir/publish/Cafe.Launcher\" --version"
            ],
            ["$startdir", "rm -f global.json"],
            []
        },
        {
            "installer/linux/arch/.SRCINFO",
            ["depends = mpv", "sha256sums = SKIP", "\tmakedepends = dotnet-sdk-10.0\n"],
            [],
            []
        },
        {
            "installer/linux/templates/cafe-launcher",
            ["CAFE_LAUNCHER_PACKAGE_FORMAT={PACKAGE_FORMAT}", "exec {APP_DIR}/Cafe.Launcher"],
            [],
            []
        },
        {
            "installer/linux/templates/cafe-launcher.desktop",
            ["Icon=cafe-launcher", "{EXEC_BLOCK}"],
            [],
            []
        },
        {
            ".gitattributes",
            ["installer/linux/templates/* text eol=lf"],
            [],
            []
        },
        {
            "scripts/Restore-UnixVideoRuntime.ps1",
            ["Get-FileHash -LiteralPath $temporary -Algorithm SHA256"],
            [],
            []
        },
        {
            "installer/windows/lang/ChineseSimplified.isl",
            [
                "Chinese Simplified messages",
                "https://github.com/kira-96/Inno-Setup-Chinese-Simplified-Translation"
            ],
            [],
            []
        },
        {
            "installer/macos/Info.plist",
            [
                "CFBundleName",
                "Cafe Launcher",
                "cafe.bluearchive.Cafe-Launcher",
                "<string>Cafe.Launcher</string>",
                "<string>app-icon</string>",
                "{VERSION}",
                "{FILE_VERSION}",
                "NSHighResolutionCapable"
            ],
            [],
            []
        },
        {
            "installer/windows/Cafe.Launcher.iss",
            [
                "#ifndef APP_VERSION",
                "#error \"APP_VERSION is required.\"",
                "#ifndef APP_FILE_VERSION",
                "#error \"APP_FILE_VERSION is required.\"",
                "#ifndef PUBLISH_GLOB",
                "#error \"PUBLISH_GLOB is required.\"",
                "lang\\CustomMessages.en.isl",
                "lang\\CustomMessages.zh.isl",
                "lang\\CustomMessages.ja.isl",
                "lang\\ChineseSimplified.isl",
                "AppName=Cafe Launcher",
                "AppPublisher=BlueArchive Cafe",
                "PrivilegesRequired=admin",
                "UsedUserAreasWarning=no",
                "DefaultDirName={autopf}\\Cafe Launcher",
                "UsePreviousAppDir=yes",
                "ArchitecturesInstallIn64BitMode=x64compatible",
                "UninstallDisplayName=Cafe Launcher",
                "WizardStyle=modern dynamic",
                "MinVersion=10.0.17763",
                "AppPublisherURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia",
                "AppSupportURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues",
                "AppUpdatesURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases",
                "IFileOpenDialog",
                "FOS_PICKFOLDERS",
                "function ShowModernFolderDialog",
                "BrowseForFolder(Title, Directory, True)",
                "WizardForm.DirBrowseButton.OnClick := @ModernDirBrowseButtonClick",
                "{cm:SelectInstallFolderTitle}",
                "AppId={{803fa671-62db-49fd-b99b-85635f5118ba}",
                "[Tasks]",
                "Name: \"desktopicon\"",
                "Flags: unchecked",
                "Tasks: desktopicon",
                "Source: \"{#PUBLISH_GLOB}\"; DestDir: \"{app}\"; Flags: recursesubdirs ignoreversion",
                "[InstallDelete]",
                "Type: files; Name: \"{app}\\Cafe.Launcher.Avalonia.exe\"",
                "Filename: \"{app}\\{#EXECUTABLE_NAME}\"; Description: \"{cm:LaunchProgram,Cafe Launcher}\"; Flags: nowait postinstall runasoriginaluser skipifsilent",
                "Filename: \"{app}\\{#EXECUTABLE_NAME}\"; Flags: nowait runasoriginaluser skipifnotsilent",
                "Type: files; Name: \"{app}\\.cafe-launcher-install\"",
                "ExpandConstant('{app}\\.cafe-launcher-install')",
                "ShouldDeleteUserData",
                "Type: filesandordirs; Name: \"{localappdata}\\Cafe Launcher\"; Check: ShouldDeleteUserData",
                "DeleteApplicationData := False",
                "UninstallSilent",
                "MB_YESNO",
                "Local\\Cafe_Launcher_SI",
                "AppMutex={#APP_MUTEX}",
                "CloseApplications=no",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Cafe.Launcher.Avalonia",
                "RegQueryStringValue(HKLM",
                "RegDeleteKeyIncludingSubkeys",
                "/S _?=",
                "Format('/S _?=%s'",
                "CompareText(ExtractFileName(UninstallerPath), 'Uninstall.exe')",
                "LegacyInstallLocationMatches(InstallDir)",
                "RegQueryStringValue(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}', 'InstallLocation'",
                "CompareText(Location, Expected) = 0"
            ],
            [
                "[CustomMessages]",
                "; Languages:",
                "DirExistsWarning=no",
                "PrivilegesRequired=lowest",
                "YostarGames",
                "RMDir",
                "CloseApplications=yes",
                "Uninstall\\Cafe.Launcher\"",
                "/S _?=\"",
                "ResolveDefaultDir",
                "ResolveInitialInstallDir",
                "TryReadInstallLocation",
                "INNO_UNINSTALL_KEY",
                "function InitializeSetup",
                "compiler:Languages\\ChineseSimplified.isl"
            ],
            ["uninsneveruninstall", "taskkill"]
        },
        {
            "scripts/Build-Distribution.ps1",
            [
                "Restore-UnixVideoRuntime.ps1') -Rid 'osx-arm64' -OutputDirectory $macOsDir",
                "Restore-UnixVideoRuntime.ps1') -Rid 'linux-x64' -OutputDirectory $linuxPortableDir",
                "-C $linuxPortableDir .",
                "Copy-Item -Path (Join-Path $linuxPortableDir \"*\")",
                "depends_on formula: \"mpv\"",
                "depends_on :macos",
                "Get-FileHash -LiteralPath $osxZipPath -Algorithm SHA256",
                "Cafe.Launcher_${Tag}_win-x64.zip",
                "Cafe.Launcher_${Tag}_osx-arm64.zip",
                "Cafe.Launcher_${Tag}_linux-x64.tar.gz",
                "Cafe.Launcher_${Tag}_linux-x64.AppImage",
                "Cafe.Launcher_${Tag}_linux-x64.deb",
                "Cafe.Launcher_${Tag}_linux-x64.rpm",
                "SOURCE_DATE_EPOCH",
                "function New-DeterministicZip",
                "tar --sort=name --mtime=\"@$sourceDateEpoch\"",
                "linux-x64/deb-root",
                "opt/cafe-launcher",
                "usr/bin",
                "usr/share/applications",
                "--root-owner-group",
                "Invoke-Checked \"dpkg-deb\"",
                "Invoke-Checked \"dpkg-deb\" @(\"--info\", $debPath)",
                "$debianVersion = \"$linuxUpstreamVersion-1\"",
                "usr/share/doc/cafe-launcher",
                "changelog.Debian",
                "cafe-launcher.metainfo.xml",
                ".Replace(\"{APP_DIR}\", \"/opt/cafe-launcher\")",
                "New-LinuxPackageAssets -PackageFormat \"deb\"",
                "New-LinuxDesktopEntry -ExecBlock \"Exec=cafe-launcher`nTryExec=cafe-launcher\"",
                "linux-x64/rpmbuild",
                "Invoke-Checked \"rpmbuild\"",
                "Invoke-Checked \"rpm\"",
                "ConvertTo-LinuxUpstreamVersion",
                "$rpmVersion = $linuxUpstreamVersion",
                "New-LinuxPackageAssets -PackageFormat \"rpm\"",
                "linux-x64/assets/rpm",
                "asset_dir $([System.IO.Path]::GetFullPath($rpmLaunchAssetsDir))",
                "function New-LinuxPackageAssets",
                "function New-LinuxDesktopEntry",
                "$wrapper.Replace(\"{PACKAGE_FORMAT}\", $PackageFormat)",
                ".Replace(\"{EXEC_BLOCK}\", $ExecBlock)",
                "$appDirRoot \"AppRun\"",
                "New-LinuxDesktopEntry -ExecBlock \"Exec=Cafe.Launcher\"",
                "\"--runtime-file\"",
                "\"--appimage-extract-and-run\",\n                \"--version\""
            ],
            ["UninstallFiles.nsh"],
            ["makensis"]
        },
        {
            "scripts/New-WindowsInstaller.ps1",
            [
                "Cafe.Launcher_${Tag}_setup.exe",
                "Resolve-Iscc",
                "Inno Setup 7\\ISCC.exe",
                "[version]\"7.0\"",
                "$publishGlob = Join-Path $publishRoot \"*\"",
                "\"-dPUBLISH_GLOB=$publishGlob\"",
                "\"-dAPP_VERSION=$($version.VersionPrefix)\"",
                "\"-dAPP_FILE_VERSION=$($version.FileVersion)\"",
                "\"-o$OutputDir\"",
                "\"-f$setupBaseName\"",
                "\"installer/windows/Cafe.Launcher.iss\"",
                "$IsccPath --version",
                "HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "HKLM:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "DisplayVersion",
                "Inno Setup 7.0 or newer is required"
            ],
            [],
            ["makensis"]
        },
        {
            ".github/workflows/release.yml",
            [
                "Install Linux packaging and smoke-test dependencies",
                "dpkg-deb --extract",
                "deb-root/usr/bin/cafe-launcher",
                "deb-root/opt/cafe-launcher/Cafe.Launcher",
                "apt-get install --no-install-recommends -y \"./${debs[0]}\"",
                "cafe-launcher --version",
                "rpm -qp --queryformat",
                "rpm --root \"$RUNNER_TEMP/rpm-root\" --initdb",
                "rpm-root/usr/bin/cafe-launcher",
                "rpm-root/opt/cafe-launcher/Cafe.Launcher",
                "Verify native RPM dependency installation on Fedora",
                "dnf install --setopt=install_weak_deps=False",
                "Build and validate Arch package with namcap",
                "makepkg --syncdeps --noconfirm",
                "path: artifacts/distribution/*",
                "subject-path: artifacts/distribution/*",
                "AppImage/appimagetool/releases/download/1.9.1/",
                "AppImage/type2-runtime/releases/download/20251108/",
                "AppImageRuntimePath = './runtime-x86_64'",
                "timeout --kill-after=5s 10s xvfb-run",
                "$bannerPath = \"docs/assets/release-banners/$env:Release_Tag.png\"",
                "Test-Path $bannerPath -PathType Leaf",
                "repository: bluearchive-cafe/Cafe.Launcher.Avalonia_Release",
                "secrets.RELEASE_REPOSITORY_TOKEN",
                "name: Append platform download links",
                "## 下载",
                "releases/download/${tag}",
                "body_path: changelog.md",
                "body_path: changelog-distribution.md",
                "linux-x64.pkg.tar.zst|Arch Linux 安装包（x86_64）",
                "sha256sum \"${packages[@]}\" > SHA256SUMS",
                "Expected 8 distribution packages, found",
                "if [[ ${#packages[@]} -ne 8 ]]; then"
            ],
            [
                "AppImage/appimagetool/releases/download/continuous/",
                "name: release-banner",
                "artifacts/release-banner"
            ],
            ["choco install innosetup", "makensis"]
        },
        {
            ".github/workflows/build.yml",
            [
                "Updater_Project_Path: src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj",
                "dotnet publish $env:Updater_Project_Path -c Release -r win-x64",
                "./scripts/New-WindowsInstaller.ps1 -PublishDir publish",
                "gh release verify-asset $releaseTag $installerPath --repo jrsoftware/issrc",
                "$installedVersion -notmatch '^7\\.'"
            ],
            [],
            ["choco install innosetup"]
        }
    };

    [Theory]
    [MemberData(nameof(FileLiteralContracts))]
    public void PackagingAndWorkflowFiles_SatisfyDeclaredLiteralContracts(
        string relativePath,
        string[] required,
        string[] forbiddenOrdinal,
        string[] forbiddenIgnoreCase)
    {
        var content = ReadProjectFile(relativePath);
        AssertContainsAll(content, required);
        AssertDoesNotContainAny(content, StringComparison.Ordinal, forbiddenOrdinal);
        AssertDoesNotContainAny(content, StringComparison.OrdinalIgnoreCase, forbiddenIgnoreCase);
    }

    [Fact]
    public void IssInstaller_IsUtf8WithBomAndIsolatesLocalizedMessages()
    {
        string[] customMessageFiles =
        [
            "installer/windows/lang/CustomMessages.en.isl",
            "installer/windows/lang/CustomMessages.zh.isl",
            "installer/windows/lang/CustomMessages.ja.isl"
        ];

        foreach (var relativePath in customMessageFiles.Prepend("installer/windows/Cafe.Launcher.iss"))
        {
            var bytes = File.ReadAllBytes(TestRepository.FromRepositoryRoot(relativePath));
            Assert.True(
                bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                $"{relativePath} must be UTF-8 with BOM because it contains localized strings.");
        }

        foreach (var rawLine in ReadProjectFile("installer/windows/Cafe.Launcher.iss").Split('\n'))
        {
            Assert.False(
                ContainsCjk(rawLine.Trim()),
                "The installer script must not contain localized text; use installer/windows/lang/CustomMessages.*.isl.");
        }

        foreach (var file in customMessageFiles)
        {
            AssertContainsAll(
                ReadProjectFile(file),
                "DeleteDataQuestion=",
                "InvalidInstallLocation=",
                "PreviousUninstallFailed=",
                "SelectInstallFolderTitle=");
        }
    }

    [Fact]
    public void IssInstaller_StructuralGuardsAndOrderingStayIntact()
    {
        var script = ReadProjectFile("installer/windows/Cafe.Launcher.iss");

        // ADR-043/ADR-047: pre-rename executable removed once in [InstallDelete].
        Assert.Equal(1, CountOccurrences(script, "Cafe.Launcher.Avalonia.exe"));

        // ShouldDeleteUserData returns the prompt flag without checking UninstallSilent.
        var checkStart = script.IndexOf("function ShouldDeleteUserData", StringComparison.Ordinal);
        var checkEnd = script.IndexOf("end;", checkStart, StringComparison.Ordinal);
        var checkFunction = script[checkStart..(checkEnd + "end;".Length)];
        Assert.DoesNotContain("UninstallSilent", checkFunction, StringComparison.Ordinal);
        Assert.Contains("Result := DeleteApplicationData", checkFunction, StringComparison.Ordinal);

        // Legacy upgrade runs only from PrepareToInstall after user confirmation.
        Assert.Contains("function PrepareToInstall(var NeedsRestart: Boolean): String", script, StringComparison.Ordinal);
        var prepareStart = script.IndexOf("function PrepareToInstall", StringComparison.Ordinal);
        var prepareEnd = script.IndexOf("\nfunction ", prepareStart + 1, StringComparison.Ordinal);
        var prepareToInstall = script[prepareStart..prepareEnd];
        AssertContainsAll(
            prepareToInstall,
            "if not RemoveLegacyInstallation() then",
            "Result := ExpandConstant('{cm:PreviousUninstallFailed}')");
        Assert.Equal(2, CountOccurrences(script, "RemoveLegacyInstallation"));

        // Pascal Script ordering: helper precedes call site, stale-key cleanup precedes Exec, and only one Exec exists.
        Assert.True(
            script.IndexOf("function LegacyInstallLocationMatches", StringComparison.Ordinal)
                < script.IndexOf("LegacyInstallLocationMatches(InstallDir)", StringComparison.Ordinal),
            "LegacyInstallLocationMatches must be defined before RemoveLegacyInstallation calls it.");
        Assert.Equal(1, CountOccurrences(script, "Exec(UninstallerPath"));
        Assert.True(
            script.IndexOf("RegDeleteKeyIncludingSubkeys", StringComparison.Ordinal)
                < script.IndexOf("Exec(UninstallerPath", StringComparison.Ordinal),
            "The stale-registration cleanup must precede the execution site.");
    }

    [Fact]
    public void IssInstaller_CleansOnlyKnownJitFilesAfterInstallingTheNewPayload()
    {
        var script = ReadProjectFile("installer/windows/Cafe.Launcher.iss");
        var cleanup = ReadProjectFile("installer/windows/LegacyJitFiles.iss");

        AssertContainsAll(
            script,
            "CleanLegacyJit := IsPlainDirectory(AppDir) and",
            "FileExists(AddBackslash(AppDir) + '.cafe-launcher-install') and",
            "FileExists(AddBackslash(AppDir) + 'Cafe.Launcher.runtimeconfig.json')",
            "if CleanLegacyJit and IsPlainDirectory(AppDir) then",
            "IsPlainDirectory(ExtractFileDir(Path)) and FileExists(Path)");
        Assert.Matches(@"if CurStep = ssPostInstall then\s+begin[\s\S]*?#include ""LegacyJitFiles\.iss""", script);

        var entries = cleanup.Split('\n').Select(line => line.Trim())
            .Where(line => line.StartsWith("RemoveLegacyJitFile", StringComparison.Ordinal)).ToArray();
        Assert.All(entries, entry => Assert.Matches(
            @"^RemoveLegacyJitFile\(AppDir, '(?:(?:ja|zh-Hans|zh-Hant)\\)?[\w.-]+\.(?:dll|json|exe)'\);$",
            entry));
        Assert.Equal(entries.Length, entries.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("RemoveLegacyJitFile(AppDir, 'Cafe.Launcher.dll');", entries);
        Assert.Contains("RemoveLegacyJitFile(AppDir, 'coreclr.dll');", entries);
        Assert.Contains("RemoveLegacyJitFile(AppDir, 'zh-Hans\\Cafe.Launcher.UI.resources.dll');", entries);
        foreach (var retained in new[] { "Cafe.Launcher.exe", "Cafe.Launcher.Updater.exe", "libSkiaSharp.dll", "settings.json" })
        {
            Assert.DoesNotContain(entries, entry => entry.EndsWith($"'{retained}');", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void LinuxPackages_KeepSharedTemplatesAndEliminatePerFormatCopies()
    {
        Assert.True(File.Exists(TestRepository.FromRepositoryRoot("installer/linux/debian/copyright")));
        Assert.StartsWith("#!/bin/sh", ReadProjectFile("installer/linux/appimage/AppRun"), StringComparison.Ordinal);
        Assert.Contains("exec \"$APPDIR/usr/bin/Cafe.Launcher\" \"$@\"", ReadProjectFile("installer/linux/appimage/AppRun"), StringComparison.Ordinal);

        foreach (var template in new[]
        {
            "installer/linux/templates/cafe-launcher",
            "installer/linux/templates/cafe-launcher.desktop"
        })
        {
            Assert.True(
                File.Exists(TestRepository.FromRepositoryRoot(template)),
                $"{template} must be the single source for the Linux launch assets.");
        }

        foreach (var leftover in new[]
        {
            "installer/linux/debian/cafe-launcher",
            "installer/linux/debian/cafe-launcher.desktop",
            "installer/linux/rpm/cafe-launcher",
            "installer/linux/rpm/cafe-launcher.desktop",
            "installer/linux/arch/cafe-launcher",
            "installer/linux/arch/cafe-launcher.desktop",
            "installer/linux/appimage/cafe-launcher.desktop"
        })
        {
            Assert.False(
                File.Exists(TestRepository.FromRepositoryRoot(leftover)),
                $"{leftover} duplicates the shared template and must not exist.");
        }
    }

    [Fact]
    public void LinuxArchPackageVersionPin_MatchesApplicationVersion()
    {
        var csproj = ReadProjectFile("src/Cafe.Launcher/Cafe.Launcher.csproj");
        var versionPrefix = Regex.Match(csproj, @"<VersionPrefix>(?<version>[^<]+)</VersionPrefix>")
            .Groups["version"].Value.Trim();
        Assert.NotEqual(string.Empty, versionPrefix);

        var pkgbuild = ReadProjectFile("installer/linux/arch/PKGBUILD");
        var realver = Regex.Match(pkgbuild, @"^_realver=(?<version>\S+)", RegexOptions.Multiline).Groups["version"].Value;
        var pkgver = Regex.Match(pkgbuild, @"^pkgver=(?<version>\S+)", RegexOptions.Multiline).Groups["version"].Value;
        Assert.NotEqual(string.Empty, realver);
        Assert.NotEqual(string.Empty, pkgver);
        Assert.Equal(versionPrefix, realver);
        Assert.Equal(versionPrefix.Replace("-", string.Empty, StringComparison.Ordinal), pkgver);

        var srcinfo = ReadProjectFile("installer/linux/arch/.SRCINFO");
        var url = Regex.Match(pkgbuild, @"^url=(?<url>\S+)", RegexOptions.Multiline).Groups["url"].Value.Trim('\'');
        var pkgrel = Regex.Match(pkgbuild, @"^pkgrel=(?<release>\S+)", RegexOptions.Multiline).Groups["release"].Value;
        Assert.NotEqual(string.Empty, pkgrel);
        AssertContainsAll(
            srcinfo,
            $"source = cafe-launcher-source::git+{url}.git#tag=v{realver}",
            $"\tpkgrel = {pkgrel}\n");
    }

    [Fact]
    public void ReleaseWorkflow_SectionScopedAndArtifactCountContractsStayIntact()
    {
        var workflow = ReadProjectFile(".github/workflows/release.yml");

        Assert.Contains("dpkg rpm xvfb", workflow.Replace("appstream desktop-file-utils ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        var archStep = workflow.Split("      - name: Build and validate Arch package with namcap", StringSplitOptions.None)[1]
            .Split("      - name:", StringSplitOptions.None)[0];
        AssertContainsAll(
            archStep,
            "archlinux:base bash -euo pipefail",
            "makepkg --printsrcinfo > .SRCINFO.generated && diff -u .SRCINFO .SRCINFO.generated",
            "makepkg --syncdeps --noconfirm",
            "pacman -U --noconfirm /pkg/*.pkg.tar.*",
            "test \"$(command -v cafe-launcher)\" -ef /usr/bin/cafe-launcher",
            "-v \"$arch_dir:/pkg:ro\" archlinux:base",
            "if command -v dotnet; then",
            "'(^|[[:space:]])E:'",
            "tee \"$RUNNER_TEMP/arch-package.log\"");
        Assert.DoesNotContain("makepkg --nodeps", archStep, StringComparison.Ordinal);

        var stageStart = workflow.IndexOf("      - name: Stage Arch release package", StringComparison.Ordinal);
        var validationStart = workflow.IndexOf("      - name: Build and validate Arch package with namcap", StringComparison.Ordinal);
        var uploadStart = workflow.IndexOf("      - name: Upload platform packages", StringComparison.Ordinal);
        Assert.True(stageStart > validationStart && stageStart < uploadStart,
            "The validated Arch package must enter the distribution directory before artifact upload.");
        var stage = workflow[stageStart..].Split("      - name:", StringSplitOptions.None)[1];
        AssertContainsAll(
            stage,
            "./scripts/Read-LauncherVersion.ps1 @versionArguments",
            "$env:GITHUB_EVENT_NAME -eq 'push'",
            "$versionArguments.Tag = $env:Release_Tag",
            "Join-Path $env:RUNNER_TEMP 'arch-package'",
            "-Filter '*.pkg.tar.zst' -File",
            "$archPackages.Count -ne 1",
            "Cafe.Launcher_$($version.Tag)_linux-x64.pkg.tar.zst",
            "$destination = Join-Path artifacts/distribution",
            "Copy-Item -LiteralPath $archPackages[0].FullName -Destination $destination");

        var installerJobStart = workflow.IndexOf("  installer:", StringComparison.Ordinal);
        var installerJobEnd = workflow.IndexOf("\n  release:", installerJobStart, StringComparison.Ordinal);
        var installerJob = workflow[installerJobStart..installerJobEnd];
        AssertContainsAll(
            installerJob,
            "runs-on: windows-latest",
            "INNO_SETUP_VERSION: 7.1.1",
            "innosetup-$env:INNO_SETUP_VERSION-x64.exe",
            "--repo jrsoftware/issrc",
            "gh release verify-asset $releaseTag $installerPath",
            "$installedVersion -notmatch '^7\\.'",
            "$tagArguments = @{}",
            "Release_Tag: ${{ github.ref_name }}",
            "$tagArguments.Tag = $env:Release_Tag");
        Assert.DoesNotContain("@('-Tag', '${{ github.ref_name }}')", installerJob, StringComparison.Ordinal);
        Assert.DoesNotContain("apt-get", installerJob, StringComparison.OrdinalIgnoreCase);

        foreach (var artifactName in new[]
        {
            "Cafe.Launcher_${{ github.ref_name }}_win-x64.zip",
            "Cafe.Launcher_${{ github.ref_name }}_setup.exe",
            "Cafe.Launcher_${{ github.ref_name }}_osx-arm64.zip",
            "Cafe.Launcher_${{ github.ref_name }}_linux-x64.tar.gz",
            "Cafe.Launcher_${{ github.ref_name }}_linux-x64.AppImage",
            "Cafe.Launcher_${{ github.ref_name }}_linux-x64.deb",
            "Cafe.Launcher_${{ github.ref_name }}_linux-x64.rpm",
            "Cafe.Launcher_${{ github.ref_name }}_linux-x64.pkg.tar.zst"
        })
        {
            Assert.Equal(2, CountOccurrences(workflow, artifactName));
        }

        Assert.Equal(1, CountOccurrences(workflow, "$env:Release_Tag.png"));
        Assert.Equal(2, CountOccurrences(workflow, "artifacts/distribution/SHA256SUMS"));
        Assert.Equal(PinnedInnoSetupVersion(workflow), PinnedInnoSetupVersion(ReadProjectFile(".github/workflows/build.yml")));
    }

    [Fact]
    public void WindowsInstallerScript_PrefersInstalledInnoSetupSevenOverPathAndDocsAgree()
    {
        var script = ReadProjectFile("scripts/New-WindowsInstaller.ps1");

        var innoSevenLookup = script.IndexOf("$innoSevenCandidates", StringComparison.Ordinal);
        var pathLookup = script.IndexOf("Get-Command ISCC.exe", StringComparison.Ordinal);
        var innoSixLookup = script.IndexOf("$innoSixCandidates", StringComparison.Ordinal);
        Assert.True(innoSevenLookup >= 0, "The standard Inno Setup 7 locations must be checked.");
        Assert.True(pathLookup > innoSevenLookup, "A preinstalled Inno Setup 6 on PATH must not override Inno Setup 7.");
        Assert.True(innoSixLookup > pathLookup, "Inno Setup 6 remains the final local fallback.");

        var minimumMatch = Regex.Match(script, @"\[version\]""(?<version>\d+\.\d+)""");
        Assert.True(minimumMatch.Success, "New-WindowsInstaller.ps1 must declare its minimum Inno Setup version.");
        var minimum = Version.Parse(minimumMatch.Groups["version"].Value);

        foreach (var doc in new[] { "README.md", "AGENTS.md", "PROJECT_CONVENTIONS.md" })
        {
            foreach (var line in ReadProjectFile(doc).Split('\n'))
            {
                foreach (Match match in Regex.Matches(line, @"Inno Setup\s*(?:\|\s*)?(?<version>\d+\.\d+)"))
                {
                    var declared = Version.Parse(match.Groups["version"].Value);
                    Assert.True(
                        declared >= minimum,
                        $"{doc} declares Inno Setup {declared}, but scripts/New-WindowsInstaller.ps1 requires {minimum}: {line.Trim()}");
                }
            }
        }
    }

    [Fact]
    public void ToolchainPins_AreSingleSourcedAcrossWorkflowsManifestsAndConventions()
    {
        var sdkVersion = ReadJsonString("global.json", "sdk", "version");
        Assert.False(string.IsNullOrWhiteSpace(sdkVersion), "global.json must pin sdk.version.");

        foreach (var workflow in new[]
        {
            ".github/workflows/build.yml",
            ".github/workflows/linux-tests.yml",
            ".github/workflows/release.yml"
        })
        {
            var text = ReadProjectFile(workflow);
            var pins = Regex.Matches(text, @"dotnet-version:\s*(?<version>\S+)");
            Assert.True(pins.Count > 0, $"{workflow} must pin the .NET SDK version.");
            Assert.Equal(CountOccurrences(text, "uses: actions/setup-dotnet"), pins.Count);
            Assert.All(pins, pin => Assert.Equal(sdkVersion, pin.Groups["version"].Value));
        }

        Assert.Equal(sdkVersion, ReadToolchainTableRow(".NET SDK")[2]);
        Assert.Equal(ReadJsonString("native/libmpv/manifest.json", "release"), ReadToolchainTableRow("libmpv（Windows")[2]);

        var unixRowVersion = ReadToolchainTableRow("libmpv（Linux")[2];
        AssertContainsAll(
            unixRowVersion,
            $"mpv {ReadJsonString("native/libmpv/unix-manifest.json", "mpvVersion")}",
            $"ic-plugin-videocodecs {ReadJsonString("native/libmpv/unix-manifest.json", "release")}");

        var props = ReadProjectFile("Directory.Packages.props");
        var declared = Regex
            .Matches(props, @"<PackageVersion Include=""(?<package>[^""]+)"" Version=""(?<version>[^""]+)""")
            .ToDictionary(m => m.Groups["package"].Value, m => m.Groups["version"].Value, StringComparer.Ordinal);

        var lines = ReadProjectFile("PROJECT_CONVENTIONS.md").Split('\n');
        var headerIndex = Array.FindIndex(lines, line => line.StartsWith("| 工具/库 | 版本 |", StringComparison.Ordinal));
        Assert.True(headerIndex >= 0, "PROJECT_CONVENTIONS.md must keep the §12 toolchain table.");

        var checkedRows = 0;
        for (var index = headerIndex + 2; index < lines.Length && lines[index].StartsWith("| ", StringComparison.Ordinal); index++)
        {
            var cells = lines[index].Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length < 4)
            {
                continue;
            }

            foreach (var package in cells[1].Split(['/', '+'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (declared.TryGetValue(package, out var expected))
                {
                    Assert.Equal(expected, cells[2]);
                    checkedRows++;
                }
            }
        }

        Assert.True(checkedRows >= 15, $"The §12 table must keep listing package versions (checked: {checkedRows}).");
    }

    [Fact]
    public void PlatformIcons_ExistAndHaveValidBinaryHeaders()
    {
        const string scriptRelativePath = "installer/windows/Cafe.Launcher.iss";
        var line = Assert.Single(
            ReadProjectFile(scriptRelativePath).Split('\n'),
            candidate => candidate.TrimStart().StartsWith("SetupIconFile=", StringComparison.Ordinal));
        var declared = line.TrimStart()["SetupIconFile=".Length..].Trim();
        var scriptDirectory = Path.GetDirectoryName(TestRepository.FromRepositoryRoot(scriptRelativePath))!;
        var resolved = Path.GetFullPath(Path.Combine(scriptDirectory, declared.Replace('\\', Path.DirectorySeparatorChar)));

        Assert.True(File.Exists(resolved), $"SetupIconFile 指向 {declared}，解析为 {resolved} 但文件不存在。");
        var icon = File.ReadAllBytes(resolved);
        Assert.True(
            icon.Length > 6 && icon[0] == 0 && icon[1] == 0 && icon[2] == 1 && icon[3] == 0 && icon[4] > 0,
            $"{declared} 必须是一个有效的 .ico 容器。");

        var icns = File.ReadAllBytes(TestRepository.FromRepositoryRoot("installer/macos/app-icon.icns"));
        Assert.True(icns.Length > 8 && icns.AsSpan(0, 4).SequenceEqual("icns"u8), "app-icon.icns must be a valid icns container.");

        foreach (var size in new[] { 256, 512 })
        {
            var png = File.ReadAllBytes(TestRepository.FromRepositoryRoot($"installer/linux/app-icon-{size}.png"));
            Assert.True(png.Length > 4 && png.AsSpan(0, 4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }), $"app-icon-{size}.png must be a valid PNG.");
        }
    }

    private static void AssertContainsAll(string content, params string[] expected)
    {
        foreach (var value in expected)
        {
            Assert.Contains(value, content, StringComparison.Ordinal);
        }
    }

    private static void AssertDoesNotContainAny(string content, StringComparison comparison, params string[] forbidden)
    {
        foreach (var value in forbidden)
        {
            Assert.DoesNotContain(value, content, comparison);
        }
    }

    private static string PinnedInnoSetupVersion(string workflow)
    {
        var match = Regex.Match(workflow, @"INNO_SETUP_VERSION: (?<version>\d+\.\d+\.\d+)");
        Assert.True(match.Success, "The workflow must pin INNO_SETUP_VERSION.");
        return match.Groups["version"].Value;
    }

    private static string ReadJsonString(string relativePath, params string[] path)
    {
        using var document = JsonDocument.Parse(ReadProjectFile(relativePath));
        var element = document.RootElement;
        foreach (var name in path)
        {
            element = element.GetProperty(name);
        }

        return element.GetString() ?? string.Empty;
    }

    private static string[] ReadToolchainTableRow(string firstCell)
    {
        var row = Assert.Single(
            ReadProjectFile("PROJECT_CONVENTIONS.md").Split('\n'),
            line => line.StartsWith("| " + firstCell, StringComparison.Ordinal));
        return row.Split('|', StringSplitOptions.TrimEntries);
    }

    private static bool ContainsCjk(string text) =>
        text.Any(character => (character >= '\u4E00' && character <= '\u9FFF') || (character >= '\u3040' && character <= '\u30FF'));

    private static int CountOccurrences(string text, string value) =>
        text.Split(value, StringSplitOptions.None).Length - 1;

    private static string ReadProjectFile(string relativePath) =>
        File.ReadAllText(TestRepository.FromRepositoryRoot(relativePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
}
