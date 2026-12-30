using System.Text.Json;

namespace Cafe.Launcher.Tests;

public sealed class InstallerContractTests
{
    private const string DevelopmentGuide = "docs/dev/development.md";
    private const string LauncherLicense = "MIT";
    private const string PackageLicenses = "MIT AND Apache-2.0 AND BSD-2-Clause";

    public static TheoryData<string, string[], string[], string[]> FileLiteralContracts => new()
    {
        {
            "installer/linux/debian/control",
            ["libmpv2 (>= 0.37)", "Version: {VERSION}", "Architecture: amd64", "libgssapi-krb5-2", "libssl3t64 | libssl3", "hicolor-icon-theme"],
            [], []
        },
        {
            "installer/linux/rpm/cafe-launcher.spec",
            [
                "Requires:       libmpv.so.2()(64bit)", "Name:           cafe-launcher", "Version:        {VERSION}", "BuildArch:      x86_64",
                "%global debug_package %{nil}", "%global __os_install_post %{nil}",
                "Requires:       libX11.so.6()(64bit)", "Requires:       libssl.so.3()(64bit)", "Requires:       libgssapi_krb5.so.2()(64bit)",
                "%global __requires_exclude ^liblttng-ust[.]so[.]0", "Recommends:     liblttng-ust.so.0()(64bit)",
                "libicuuc.so.78()(64bit) or", $"License:        {PackageLicenses}",
                "%{buildroot}/opt/cafe-launcher", "\n/opt/cafe-launcher",
                "%{_datadir}/applications/cafe-launcher.desktop", "%{_datadir}/icons/hicolor/256x256/apps/cafe-launcher.png"
            ],
            ["Requires:       liblttng-ust.so.0()(64bit)"], []
        },
        {
            "installer/linux/arch/PKGBUILD",
            [
                "'mpv'", "sed -e 's/{PACKAGE_FORMAT}/pacman/' -e 's|{APP_DIR}|/usr/lib/cafe-launcher|'",
                "sed 's/{EXEC_BLOCK}/Exec=cafe-launcher\\nTryExec=cafe-launcher/'", "sha256sums=('SKIP')",
                "makedepends=('dotnet-sdk-10.0' 'git')", "'libunwind'", "'lttng-ust2.12'", "'hicolor-icon-theme'",
                "$pkgdir/usr/lib/cafe-launcher", "UtcNow.ToString", "SOURCE_DATE_EPOCH=$(git show -s --format=%ct HEAD)",
                "sed -i 's/\"version\": \"10\\.0\\.[0-9]*\"/\"version\": \"10.0.100\"/' global.json",
                "export AVALONIA_TELEMETRY_OPTOUT=1", "export NUGET_PACKAGES=\"$srcdir/nuget-packages\"",
                "-p:RestoreLockedMode=false", "-p:PathMap=\"$PWD=/_/\"", "-p:DebugType=none",
                "check() {", "\"$srcdir/publish/Cafe.Launcher\" --version", $"license=('{PackageLicenses}')"
            ],
            ["$startdir", "rm -f global.json"], []
        },
        { "installer/linux/arch/.SRCINFO", ["depends = mpv", "sha256sums = SKIP", "\tmakedepends = dotnet-sdk-10.0\n", $"license = {PackageLicenses}"], [], [] },
        { "installer/linux/debian/copyright", ["License: MIT and Apache-2.0 and BSD-2-Clause", "{LICENSE}"], [], [] },
        { "installer/linux/templates/cafe-launcher.metainfo.xml", [$"<project_license>{LauncherLicense}</project_license>"], [], [] },
        { "installer/linux/templates/cafe-launcher", ["CAFE_LAUNCHER_PACKAGE_FORMAT={PACKAGE_FORMAT}", "exec {APP_DIR}/Cafe.Launcher"], [], [] },
        { "installer/linux/templates/cafe-launcher.desktop", ["Icon=cafe-launcher", "{EXEC_BLOCK}"], [], [] },
        { ".gitattributes", ["installer/linux/templates/* text eol=lf"], [], [] },
        { "scripts/Restore-UnixVideoRuntime.ps1", ["Get-FileHash -LiteralPath $temporary -Algorithm SHA256"], [], [] },
        { "installer/windows/lang/ChineseSimplified.isl", ["Chinese Simplified messages", "https://github.com/kira-96/Inno-Setup-Chinese-Simplified-Translation"], [], [] },
        {
            "installer/windows/Cafe.Launcher.iss",
            [
                "#ifndef APP_VERSION", "#error \"APP_VERSION is required.\"",
                "#ifndef APP_FILE_VERSION", "#error \"APP_FILE_VERSION is required.\"",
                "#ifndef PUBLISH_GLOB", "#error \"PUBLISH_GLOB is required.\"",
                "lang\\CustomMessages.en.isl", "lang\\CustomMessages.zh.isl", "lang\\CustomMessages.ja.isl", "lang\\ChineseSimplified.isl",
                "AppName=Cafe Launcher", "AppPublisher=BlueArchive Cafe", "PrivilegesRequired=admin", "UsedUserAreasWarning=no",
                "DefaultDirName={autopf}\\Cafe Launcher", "UsePreviousAppDir=yes", "ArchitecturesInstallIn64BitMode=x64compatible",
                "UninstallDisplayName=Cafe Launcher", "WizardStyle=modern dynamic", "MinVersion=10.0.17763",
                "AppPublisherURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia",
                "AppSupportURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues",
                "AppUpdatesURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases",
                "IFileOpenDialog", "FOS_PICKFOLDERS", "function ShowModernFolderDialog", "BrowseForFolder(Title, Directory, True)",
                "WizardForm.DirBrowseButton.OnClick := @ModernDirBrowseButtonClick", "{cm:SelectInstallFolderTitle}",
                "AppId={{803fa671-62db-49fd-b99b-85635f5118ba}", "[Tasks]", "Name: \"desktopicon\"", "Flags: unchecked", "Tasks: desktopicon",
                "Source: \"{#PUBLISH_GLOB}\"; DestDir: \"{app}\"; Flags: recursesubdirs ignoreversion",
                "[InstallDelete]", "Type: files; Name: \"{app}\\Cafe.Launcher.Avalonia.exe\"",
                "Filename: \"{app}\\{#EXECUTABLE_NAME}\"; Description: \"{cm:LaunchProgram,Cafe Launcher}\"; Flags: nowait postinstall runasoriginaluser skipifsilent",
                "Filename: \"{app}\\{#EXECUTABLE_NAME}\"; Flags: nowait runasoriginaluser skipifnotsilent",
                "Type: files; Name: \"{app}\\.cafe-launcher-install\"", "ExpandConstant('{app}\\.cafe-launcher-install')",
                "ShouldDeleteUserData", "Type: filesandordirs; Name: \"{localappdata}\\cafe-launcher\"; Check: ShouldDeleteUserData",
                "ExpandConstant('{localappdata}\\cafe-launcher')",
                "DeleteApplicationData := False", "UninstallSilent", "MB_YESNO", "Local\\Cafe_Launcher_SI",
                "AppMutex={#APP_MUTEX}", "CloseApplications=no",
                "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Cafe.Launcher.Avalonia",
                "RegQueryStringValue(HKLM", "RegDeleteKeyIncludingSubkeys", "/S _?=", "Format('/S _?=%s'",
                "CompareText(ExtractFileName(UninstallerPath), 'Uninstall.exe')", "LegacyInstallLocationMatches(InstallDir)",
                "RegQueryStringValue(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}', 'InstallLocation'", "CompareText(Location, Expected) = 0"
            ],
            [
                "[CustomMessages]", "; Languages:", "DirExistsWarning=no", "PrivilegesRequired=lowest", "YostarGames", "RMDir",
                "CloseApplications=yes", "Uninstall\\Cafe.Launcher\"", "/S _?=\"", "ResolveDefaultDir", "ResolveInitialInstallDir",
                "TryReadInstallLocation", "INNO_UNINSTALL_KEY", "function InitializeSetup", "compiler:Languages\\ChineseSimplified.isl"
            ],
            ["uninsneveruninstall", "taskkill"]
        },
        {
            "scripts/Build-Distribution.ps1",
            [
                "Cafe.Launcher_${Tag}_win-x64.zip",
                "SOURCE_DATE_EPOCH",
                "Distribution/DistributionHelpers.ps1",
                "Distribution/Package-LinuxDistribution.ps1"
            ],
            ["UninstallFiles.nsh"], ["makensis"]
        },
        {
            "scripts/Distribution/DistributionHelpers.ps1",
            [
                "function New-DeterministicZip",
                "function New-LinuxPackageAssets",
                "function New-LinuxDesktopEntry",
                "function ConvertTo-LinuxUpstreamVersion",
                ".Replace(\"{APP_DIR}\", \"/opt/cafe-launcher\")",
                "$wrapper.Replace(\"{PACKAGE_FORMAT}\", $PackageFormat)",
                ".Replace(\"{EXEC_BLOCK}\", $ExecBlock)",
                "-ExecBlock \"Exec=cafe-launcher`nTryExec=cafe-launcher\""
            ],
            [], []
        },
        {
            "scripts/Distribution/Package-LinuxDistribution.ps1",
            [
                "Restore-UnixVideoRuntime.ps1') -Rid 'linux-x64' -OutputDirectory $linuxPortableDir",
                "-C $linuxPortableDir .", "Copy-Item -Path (Join-Path $LinuxPortableDir \"*\")",
                "Cafe.Launcher_${Tag}_linux-x64.tar.gz", "Cafe.Launcher_${Tag}_linux-x64.AppImage",
                "Cafe.Launcher_${Tag}_linux-x64.deb", "Cafe.Launcher_${Tag}_linux-x64.rpm",
                "$tarExecutable --sort=name --mtime=\"@$SourceDateEpoch\"",
                "Windows bsdtar",
                "linux-x64/deb-root", "opt/cafe-launcher", "usr/bin", "usr/share/applications", "--root-owner-group",
                "Invoke-Checked \"dpkg-deb\"", "Invoke-Checked \"dpkg-deb\" @(\"--info\", $debPath)",
                "$debianVersion = \"$LinuxUpstreamVersion-1\"", "usr/share/doc/cafe-launcher", "changelog.Debian", "cafe-launcher.metainfo.xml",
                "Join-Path $debAppDir 'LICENSE'", "$copyright.Replace('{LICENSE}',",
                "New-LinuxPackageAssets -LinuxAssetsDir $LinuxAssetsDir -PackageFormat \"deb\"",
                "linux-x64/rpmbuild", "Invoke-Checked \"rpmbuild\"", "Invoke-Checked \"rpm\"", "ConvertTo-LinuxUpstreamVersion",
                "$rpmVersion = $LinuxUpstreamVersion", "New-LinuxPackageAssets -LinuxAssetsDir $LinuxAssetsDir -PackageFormat \"rpm\"", "linux-x64/assets/rpm",
                "asset_dir $([System.IO.Path]::GetFullPath($rpmLaunchAssetsDir))",
                "$appDirRoot \"AppRun\"", "-ExecBlock \"Exec=Cafe.Launcher\"", "\"--runtime-file\"",
                "\"--appimage-extract-and-run\",\n        \"--version\""
            ],
            [], []
        },
        {
            "scripts/New-WindowsInstaller.ps1",
            [
                "Cafe.Launcher_${Tag}_setup.exe", "Resolve-Iscc", "Inno Setup 7\\ISCC.exe", "[version]\"7.0\"",
                "$publishGlob = Join-Path $publishRoot \"*\"", "\"-dPUBLISH_GLOB=$publishGlob\"",
                "\"-dAPP_VERSION=$($version.VersionPrefix)\"", "\"-dAPP_FILE_VERSION=$($version.FileVersion)\"",
                "\"-o$OutputDir\"", "\"-f$setupBaseName\"", "\"installer/windows/Cafe.Launcher.iss\"", "$IsccPath --version",
                "HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "HKLM:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "DisplayVersion", "Inno Setup 7.0 or newer is required"
            ],
            [], ["makensis"]
        },
        {
            ".github/workflows/release.yml",
            [
                "Install Linux packaging and smoke-test dependencies", "dpkg-deb --extract",
                "deb-root/usr/bin/cafe-launcher", "deb-root/opt/cafe-launcher/Cafe.Launcher",
                "apt-get install --no-install-recommends -y \"./${debs[0]}\"", "cafe-launcher --version",
                "rpm -qp --queryformat", "rpm --root \"$RUNNER_TEMP/rpm-root\" --initdb",
                "rpm-root/usr/bin/cafe-launcher", "rpm-root/opt/cafe-launcher/Cafe.Launcher",
                "Verify native RPM dependency installation on Fedora", "dnf install --setopt=install_weak_deps=False",
                "Build and validate Arch package with namcap", "makepkg --syncdeps --noconfirm",
                "path: artifacts/distribution/*", "subject-path: artifacts/distribution/*",
                "AppImage/appimagetool/releases/download/1.9.1/", "AppImage/type2-runtime/releases/download/20251108/",
                "- name: Acquire pinned AppImage tools\n        shell: bash",
                "AppImageRuntimePath = './runtime-x86_64'", "timeout --kill-after=5s 10s xvfb-run",
                "$bannerPath = \"docs/assets/release-banners/$env:Release_Tag.png\"", "Test-Path $bannerPath -PathType Leaf",
                "repository: bluearchive-cafe/Cafe.Launcher.Avalonia_Release", "secrets.RELEASE_REPOSITORY_TOKEN",
                "name: Append platform download links", "## 下载", "releases/download/${tag}",
                "body_path: changelog.md", "body_path: changelog-distribution.md",
                "linux-x64.pkg.tar.zst|Arch Linux 安装包（x86_64）", "sha256sum \"${packages[@]}\" > SHA256SUMS",
                "Expected 7 distribution packages, found", "if [[ ${#packages[@]} -ne 7 ]]; then",
                "ubuntu@sha256:541f4bc68ba6724c7bbf055e3f8e9fd1be134f690a5521a22e7904249ed82f09",
                "fedora@sha256:f01112b9a1f1d0504ad962d9adfa401425033f8ab067e0a821904ebdde5b8ca5",
                "archlinux@sha256:2ae190ae22928877ca9c8c3b6f4843db3462597fea2c376958402e05715f731c",
                "sed -i", "#commit=$GITHUB_SHA", "$arch_dir/PKGBUILD", "$arch_dir/.SRCINFO"
            ],
            [
                "AppImage/appimagetool/releases/download/continuous/", "name: release-banner", "artifacts/release-banner",
                "ubuntu:24.04", "fedora:43", "archlinux:base"
            ],
            ["choco install innosetup", "makensis"]
        },
        {
            "scripts/Install-InnoSetup.ps1",
            [
                "innosetup-$Version-x64.exe",
                "--repo jrsoftware/issrc",
                "gh release verify-asset $releaseTag $installerPath --repo jrsoftware/issrc",
                "$installedVersion -notmatch '^7\\.'"
            ],
            [], ["choco install innosetup"]
        },
        {
            ".github/workflows/build.yml",
            [
                "Updater_Project_Path: src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj",
                "dotnet publish $env:Updater_Project_Path -c Release -r win-x64",
                "./scripts/New-WindowsInstaller.ps1 -PublishDir publish",
                "Copy-Item -LiteralPath @('LICENSE', 'THIRD-PARTY-NOTICES.md') -Destination publish -Force",
                "pwsh ./scripts/Install-InnoSetup.ps1"
            ],
            [], ["choco install innosetup"]
        }
    };

    [Theory]
    [MemberData(nameof(FileLiteralContracts))]
    public void PackagingAndWorkflowFiles_SatisfyDeclaredLiteralContracts(
        string relativePath, string[] required, string[] forbiddenOrdinal, string[] forbiddenIgnoreCase)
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

        foreach (var path in customMessageFiles.Prepend("installer/windows/Cafe.Launcher.iss"))
        {
            var bytes = File.ReadAllBytes(TestRepository.FromRepositoryRoot(path));
            Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, $"{path} must be UTF-8 with BOM.");
        }

        var script = ReadProjectFile("installer/windows/Cafe.Launcher.iss");
        Assert.All(InstallerStatements(script).Split('\n'),
            line => Assert.False(ContainsCjk(line), $"Keep installer messages in CustomMessages.*.isl: {line}"));

        foreach (var file in customMessageFiles)
        {
            AssertContainsAll(ReadProjectFile(file),
                "DeleteDataQuestion=", "InvalidInstallLocation=", "PreviousUninstallFailed=", "SelectInstallFolderTitle=");
        }
    }

    [Fact]
    public void InstallerStatements_SkipsCommentBlocksButKeepsMessagesAndInnoConstants()
    {
        const string script = "; 说明\nName: \"{app}\\目录\"\n[Code]\n  { 第一行\n    第二行 }\n  MsgBox('消息', mbInformation, MB_OK);";
        var statements = InstallerStatements(script);
        Assert.DoesNotContain("说明", statements, StringComparison.Ordinal);
        Assert.DoesNotContain("第二行", statements, StringComparison.Ordinal);
        AssertContainsAll(statements, "{app}\\目录", "MsgBox('消息'");
    }

    // 只跳过独占整行的注释。Inno 的 {app} 等常量及 Pascal 字符串中的花括号必须参与检查。
    private static string InstallerStatements(string script) =>
        Regex.Replace(script, @"(?m)^[ \t]*(?:;[^\n]*|\{[ \t][^}]*\}[ \t]*)$", string.Empty);

    [Fact]
    public void IssInstaller_StructuralGuardsAndOrderingStayIntact()
    {
        var script = ReadProjectFile("installer/windows/Cafe.Launcher.iss");

        Assert.Equal(1, CountOccurrences(script, "Cafe.Launcher.Avalonia.exe"));

        var checkFunction = SliceBetween(script, "function ShouldDeleteUserData", "end;", includeEnd: true);
        Assert.DoesNotContain("UninstallSilent", checkFunction, StringComparison.Ordinal);
        Assert.Contains("Result := DeleteApplicationData", checkFunction, StringComparison.Ordinal);

        Assert.Contains("function PrepareToInstall(var NeedsRestart: Boolean): String", script, StringComparison.Ordinal);
        var prepareToInstall = SliceBetween(script, "function PrepareToInstall", "\nfunction ");
        AssertContainsAll(prepareToInstall, "if not RemoveLegacyInstallation() then", "Result := ExpandConstant('{cm:PreviousUninstallFailed}')");
        Assert.Equal(2, CountOccurrences(script, "RemoveLegacyInstallation"));

        AssertOrdered(script, "function LegacyInstallLocationMatches", "LegacyInstallLocationMatches(InstallDir)",
            "LegacyInstallLocationMatches must be defined before RemoveLegacyInstallation calls it.");
        Assert.Equal(1, CountOccurrences(script, "Exec(UninstallerPath"));
        AssertOrdered(script, "RegDeleteKeyIncludingSubkeys", "Exec(UninstallerPath",
            "The stale-registration cleanup must precede the execution site.");
    }

    [Fact]
    public void IssInstaller_CleansOnlyKnownJitFilesAfterInstallingTheNewPayload()
    {
        var script = ReadProjectFile("installer/windows/Cafe.Launcher.iss");
        var cleanup = ReadProjectFile("installer/windows/LegacyJitFiles.iss");

        AssertContainsAll(script,
            "CleanLegacyJit := IsPlainDirectory(AppDir) and",
            "FileExists(AddBackslash(AppDir) + '.cafe-launcher-install') and",
            "FileExists(AddBackslash(AppDir) + 'Cafe.Launcher.runtimeconfig.json')",
            "if CleanLegacyJit and IsPlainDirectory(AppDir) then",
            "IsPlainDirectory(ExtractFileDir(Path)) and FileExists(Path)");
        Assert.Matches(@"if CurStep = ssPostInstall then\s+begin[\s\S]*?#include ""LegacyJitFiles\.iss""", script);

        var entries = cleanup.Split('\n').Select(line => line.Trim())
            .Where(line => line.StartsWith("RemoveLegacyJitFile", StringComparison.Ordinal)).ToArray();
        Assert.All(entries, entry => Assert.Matches(@"^RemoveLegacyJitFile\(AppDir, '(?:(?:ja|zh-Hans|zh-Hant)\\)?[\w.-]+\.(?:dll|json|exe)'\);$", entry));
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
        var appRun = ReadProjectFile("installer/linux/appimage/AppRun");
        Assert.True(File.Exists(TestRepository.FromRepositoryRoot("installer/linux/debian/copyright")));
        Assert.StartsWith("#!/bin/sh", appRun, StringComparison.Ordinal);
        Assert.Contains("exec \"$APPDIR/usr/bin/Cafe.Launcher\" \"$@\"", appRun, StringComparison.Ordinal);

        string[] templates = ["installer/linux/templates/cafe-launcher", "installer/linux/templates/cafe-launcher.desktop"];
        Assert.All(templates, t => Assert.True(File.Exists(TestRepository.FromRepositoryRoot(t)), $"{t} must exist."));

        string[] leftovers =
        [
            "installer/linux/debian/cafe-launcher", "installer/linux/debian/cafe-launcher.desktop",
            "installer/linux/rpm/cafe-launcher", "installer/linux/rpm/cafe-launcher.desktop",
            "installer/linux/arch/cafe-launcher", "installer/linux/arch/cafe-launcher.desktop",
            "installer/linux/appimage/cafe-launcher.desktop"
        ];
        Assert.All(leftovers, f => Assert.False(File.Exists(TestRepository.FromRepositoryRoot(f)), $"{f} must not exist."));
    }

    [Fact]
    public void LinuxArchPackageVersionPin_MatchesApplicationVersion()
    {
        var versionPrefix = MatchGroup(ReadProjectFile("src/Cafe.Launcher/Cafe.Launcher.csproj"), @"<VersionPrefix>(?<v>[^<]+)</VersionPrefix>", "v").Trim();
        var pkgbuild = ReadProjectFile("installer/linux/arch/PKGBUILD");
        var realver = MatchGroup(pkgbuild, @"^_realver=(?<v>\S+)", "v", RegexOptions.Multiline);
        var pkgver = MatchGroup(pkgbuild, @"^pkgver=(?<v>\S+)", "v", RegexOptions.Multiline);
        var url = MatchGroup(pkgbuild, @"^url=(?<v>\S+)", "v", RegexOptions.Multiline).Trim('\'');
        var pkgrel = MatchGroup(pkgbuild, @"^pkgrel=(?<v>\S+)", "v", RegexOptions.Multiline);

        Assert.Equal(versionPrefix, realver);
        Assert.Equal(versionPrefix.Replace("-", string.Empty, StringComparison.Ordinal), pkgver);
        AssertContainsAll(ReadProjectFile("installer/linux/arch/.SRCINFO"),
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
        AssertContainsAll(archStep,
            "archlinux@sha256:2ae190ae22928877ca9c8c3b6f4843db3462597fea2c376958402e05715f731c bash -euo pipefail",
            "makepkg --printsrcinfo > .SRCINFO.generated && diff -u .SRCINFO .SRCINFO.generated",
            "makepkg --syncdeps --noconfirm", "pacman -U --noconfirm /pkg/*.pkg.tar.*",
            "test \"$(command -v cafe-launcher)\" -ef /usr/bin/cafe-launcher",
            "-v \"$arch_dir:/pkg:ro\" archlinux@sha256:2ae190ae22928877ca9c8c3b6f4843db3462597fea2c376958402e05715f731c", "if command -v dotnet; then",
            "'(^|[[:space:]])E:'", "tee \"$RUNNER_TEMP/arch-package.log\"");
        Assert.DoesNotContain("makepkg --nodeps", archStep, StringComparison.Ordinal);

        AssertOrdered(workflow, "      - name: Build and validate Arch package with namcap", "      - name: Stage Arch release package",
            "Stage Arch must follow validation.");
        AssertOrdered(workflow, "      - name: Stage Arch release package", "      - name: Upload platform packages",
            "Stage Arch must precede artifact upload.");
        var stage = workflow[workflow.IndexOf("      - name: Stage Arch release package", StringComparison.Ordinal)..]
            .Split("      - name:", StringSplitOptions.None)[1];
        AssertContainsAll(stage,
            "./scripts/Read-LauncherVersion.ps1 @versionArguments", "$env:GITHUB_EVENT_NAME -eq 'push'",
            "$versionArguments.Tag = $env:Release_Tag", "Join-Path $env:RUNNER_TEMP 'arch-package'",
            "-Filter '*.pkg.tar.zst' -File", "$archPackages.Count -ne 1",
            "Cafe.Launcher_$($version.Tag)_linux-x64.pkg.tar.zst", "$destination = Join-Path artifacts/distribution",
            "Copy-Item -LiteralPath $archPackages[0].FullName -Destination $destination");

        var installerJob = SliceBetween(workflow, "  installer:", "\n  release:");
        AssertContainsAll(installerJob,
            "runs-on: windows-latest", "INNO_SETUP_VERSION: 7.1.1", "pwsh ./scripts/Install-InnoSetup.ps1",
            "$tagArguments = @{}",
            "Release_Tag: ${{ github.ref_name }}", "$tagArguments.Tag = $env:Release_Tag");
        Assert.DoesNotContain("@('-Tag', '${{ github.ref_name }}')", installerJob, StringComparison.Ordinal);
        Assert.DoesNotContain("apt-get", installerJob, StringComparison.OrdinalIgnoreCase);

        string[] suffixes = ["win-x64.zip", "setup.exe", "linux-x64.tar.gz", "linux-x64.AppImage", "linux-x64.deb", "linux-x64.rpm", "linux-x64.pkg.tar.zst"];
        Assert.All(suffixes, s => Assert.Equal(2, CountOccurrences(workflow, $"Cafe.Launcher_${{{{ github.ref_name }}}}_{s}")));
        Assert.Equal(1, CountOccurrences(workflow, "$env:Release_Tag.png"));
        Assert.Equal(2, CountOccurrences(workflow, "artifacts/distribution/SHA256SUMS"));
        Assert.Equal(PinnedInnoSetupVersion(workflow), PinnedInnoSetupVersion(ReadProjectFile(".github/workflows/build.yml")));
    }

    [Fact]
    public void WindowsInstallerScript_PrefersInstalledInnoSetupSevenOverPathAndDocsAgree()
    {
        var script = ReadProjectFile("scripts/New-WindowsInstaller.ps1");
        AssertOrdered(script, "$innoSevenCandidates", "Get-Command ISCC.exe", "Inno Setup 6 on PATH must not override Inno Setup 7.");
        Assert.DoesNotContain(@"Inno Setup 6\ISCC.exe", script, StringComparison.OrdinalIgnoreCase);

        var minimum = Version.Parse(MatchGroup(script, @"\[version\]""(?<v>\d+\.\d+)""", "v"));
        foreach (var doc in new[] { "README.md", "AGENTS.md", DevelopmentGuide, "docs/dev/release.md" })
        {
            foreach (var line in ReadProjectFile(doc).Split('\n'))
            {
                foreach (Match match in Regex.Matches(line, @"Inno Setup\s*(?:\|\s*)?(?<version>\d+\.\d+)"))
                {
                    var declared = Version.Parse(match.Groups["version"].Value);
                    Assert.True(declared >= minimum, $"{doc} declares Inno Setup {declared}, but requires {minimum}: {line.Trim()}");
                }
            }
        }
    }

    [Fact]
    public void ToolchainPins_AreSingleSourcedAcrossWorkflowsManifestsAndConventions()
    {
        var sdkVersion = ReadJsonString("global.json", "sdk", "version");
        Assert.False(string.IsNullOrWhiteSpace(sdkVersion), "global.json must pin sdk.version.");

        var setupAction = ReadProjectFile(".github/actions/setup-dotnet-env/action.yml");
        var actionPins = Regex.Matches(setupAction, @"dotnet-version:\s*(?<version>\S+)");
        Assert.True(actionPins.Count > 0, ".github/actions/setup-dotnet-env/action.yml must pin the .NET SDK version.");
        Assert.Equal(CountOccurrences(setupAction, "uses: actions/setup-dotnet"), actionPins.Count);
        Assert.All(actionPins, pin => Assert.Equal(sdkVersion, pin.Groups["version"].Value));

        foreach (var workflow in new[] { ".github/workflows/build.yml", ".github/workflows/linux-tests.yml", ".github/workflows/release.yml" })
        {
            var text = ReadProjectFile(workflow);
            Assert.Contains("uses: ./.github/actions/setup-dotnet-env", text, StringComparison.Ordinal);
            var pins = Regex.Matches(text, @"dotnet-version:\s*(?<version>\S+)");
            Assert.Equal(CountOccurrences(text, "uses: actions/setup-dotnet"), pins.Count);
            Assert.All(pins, pin => Assert.Equal(sdkVersion, pin.Groups["version"].Value));
        }

        foreach (var yaml in new[]
        {
            ".github/actions/setup-dotnet-env/action.yml",
            ".github/workflows/build.yml",
            ".github/workflows/linux-tests.yml",
            ".github/workflows/release.yml"
        })
        {
            foreach (Match match in Regex.Matches(ReadProjectFile(yaml), @"uses:\s*(?<action>\S+)"))
            {
                var action = match.Groups["action"].Value;
                if (action.StartsWith("./", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.Matches(@"^[^@\s]+@[0-9a-f]{40}$", action);
            }
        }

        Assert.Equal(sdkVersion, ReadToolchainTableRow(".NET SDK")[2]);
        Assert.Equal(ReadJsonString("native/libmpv/manifest.json", "release"), ReadToolchainTableRow("libmpv（Windows")[2]);
        AssertContainsAll(ReadToolchainTableRow("libmpv（Linux")[2],
            $"mpv {ReadJsonString("native/libmpv/unix-manifest.json", "mpvVersion")}",
            $"ic-plugin-videocodecs {ReadJsonString("native/libmpv/unix-manifest.json", "release")}");

        var declared = Regex
            .Matches(ReadProjectFile("Directory.Packages.props"), @"<PackageVersion Include=""(?<package>[^""]+)"" Version=""(?<version>[^""]+)""")
            .ToDictionary(m => m.Groups["package"].Value, m => m.Groups["version"].Value, StringComparer.Ordinal);

        var lines = ReadProjectFile(DevelopmentGuide).Split('\n');
        var headerIndex = Array.FindIndex(lines, line => line.StartsWith("| 工具/库 | 版本 |", StringComparison.Ordinal));
        Assert.True(headerIndex >= 0, $"{DevelopmentGuide} must include the toolchain table.");

        var checkedRows = 0;
        for (var i = headerIndex + 2; i < lines.Length && lines[i].StartsWith("| ", StringComparison.Ordinal); i++)
        {
            var cells = lines[i].Split('|', StringSplitOptions.TrimEntries);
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
        Assert.True(checkedRows >= 15, $"Check the package versions in {DevelopmentGuide} (checked: {checkedRows}).");
    }

    [Fact]
    public void PlatformIcons_ExistAndHaveValidBinaryHeaders()
    {
        const string scriptRelativePath = "installer/windows/Cafe.Launcher.iss";
        var line = Assert.Single(ReadProjectFile(scriptRelativePath).Split('\n'),
            c => c.TrimStart().StartsWith("SetupIconFile=", StringComparison.Ordinal));
        var declared = line.TrimStart()["SetupIconFile=".Length..].Trim();
        var resolved = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(TestRepository.FromRepositoryRoot(scriptRelativePath))!,
            declared.Replace('\\', Path.DirectorySeparatorChar)));

        Assert.True(File.Exists(resolved), $"SetupIconFile points to missing {resolved}.");
        var icon = File.ReadAllBytes(resolved);
        Assert.True(icon.Length > 6 && icon[0] == 0 && icon[1] == 0 && icon[2] == 1 && icon[3] == 0 && icon[4] > 0, $"{declared} must be valid .ico.");

        foreach (var size in new[] { 256, 512 })
        {
            var png = File.ReadAllBytes(TestRepository.FromRepositoryRoot($"installer/linux/app-icon-{size}.png"));
            Assert.True(png.Length > 4 && png.AsSpan(0, 4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }), $"app-icon-{size}.png must be valid PNG.");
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

    private static void AssertOrdered(string text, string before, string after, string message)
    {
        var i = text.IndexOf(before, StringComparison.Ordinal);
        var j = text.IndexOf(after, StringComparison.Ordinal);
        Assert.True(i >= 0 && j > i, message);
    }

    private static string SliceBetween(string text, string startMarker, string endMarker, bool includeEnd = false)
    {
        var start = text.IndexOf(startMarker, StringComparison.Ordinal);
        var end = text.IndexOf(endMarker, start + 1, StringComparison.Ordinal);
        return text[start..(end + (includeEnd ? endMarker.Length : 0))];
    }

    private static string MatchGroup(string text, string pattern, string group, RegexOptions options = RegexOptions.None)
    {
        var match = Regex.Match(text, pattern, options);
        Assert.True(match.Success, $"Pattern '{pattern}' did not match.");
        var value = match.Groups[group].Value;
        Assert.NotEqual(string.Empty, value);
        return value;
    }

    private static string PinnedInnoSetupVersion(string workflow) =>
        MatchGroup(workflow, @"INNO_SETUP_VERSION: (?<v>\d+\.\d+\.\d+)", "v");

    private static string ReadJsonString(string relativePath, params string[] path)
    {
        using var document = JsonDocument.Parse(ReadProjectFile(relativePath));
        var element = path.Aggregate(document.RootElement, (current, name) => current.GetProperty(name));
        return element.GetString() ?? string.Empty;
    }

    private static string[] ReadToolchainTableRow(string firstCell) =>
        Assert.Single(ReadProjectFile(DevelopmentGuide).Split('\n'),
            line => line.StartsWith("| " + firstCell, StringComparison.Ordinal)).Split('|', StringSplitOptions.TrimEntries);

    private static bool ContainsCjk(string text) =>
        text.Any(c => (c >= '\u4E00' && c <= '\u9FFF') || (c >= '\u3040' && c <= '\u30FF'));

    private static int CountOccurrences(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;

    private static string ReadProjectFile(string relativePath) =>
        File.ReadAllText(TestRepository.FromRepositoryRoot(relativePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
}
