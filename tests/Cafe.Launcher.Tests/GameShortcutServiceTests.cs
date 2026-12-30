using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameShortcutServiceTests : IDisposable
{
    private readonly TestDirectory tempDirectory = TestDirectory.Create();

    public void Dispose() => tempDirectory.Dispose();

    private string CreateDir(string name) => Directory.CreateDirectory(Path.Combine(tempDirectory, name)).FullName;

    private static GameShortcutDisplayNames DisplayNamesFor(LocalizationService localizer) => new(
        () => localizer.T(LocalizationKeys.GameDisplayName),
        () =>
        [
            localizer.LookupForLanguage(LauncherLanguages.English, LocalizationKeys.GameDisplayName) ?? "",
            localizer.LookupForLanguage(LauncherLanguages.SimplifiedChinese, LocalizationKeys.GameDisplayName) ?? "",
            localizer.LookupForLanguage(LauncherLanguages.TraditionalChinese, LocalizationKeys.GameDisplayName) ?? "",
            localizer.LookupForLanguage(LauncherLanguages.Japanese, LocalizationKeys.GameDisplayName) ?? ""
        ]);

    private static GameShortcutService CreateService(LocalizationService? localizer = null, Func<string, bool>? openDir = null)
    {
        var names = DisplayNamesFor(localizer ?? new LocalizationService());
        return openDir is null
            ? new(LauncherProfiles.BlueArchiveJapan, names)
            : new(LauncherProfiles.BlueArchiveJapan, names, openDir);
    }

    [Fact]
    public void DeleteShortcutInDirectory_WhenShortcutExists_RemovesItAndReportsDeleted()
    {
        var shortcutDir = CreateDir("desktop");
        var gameDir = CreateDir("game");
        var service = CreateService();
        var shortcutName = service.ResolveStableShortcutFileName(Path.Combine(gameDir, LauncherProfiles.BlueArchiveJapan.GameExecutableFileName));
        var shortcutPath = Path.Combine(shortcutDir, $"{shortcutName}{(OperatingSystem.IsLinux() ? ".desktop" : ".lnk")}");
        File.WriteAllText(shortcutPath, "stub entry");

        var result = service.DeleteShortcutInDirectory(PathSnapshot(gameDir), shortcutDir);

        Assert.Equal(GameShortcutStatus.Deleted, result.Status);
        Assert.False(File.Exists(shortcutPath));
    }

    [Fact]
    public void DeleteShortcutInDirectory_WhenShortcutIsMissing_ReportsNotFound() =>
        Assert.Equal(GameShortcutStatus.NotFound, CreateService().DeleteShortcutInDirectory(PathSnapshot(CreateDir("game")), CreateDir("desktop")).Status);

    [Fact]
    public void DeleteShortcutInDirectory_WhenTargetDirectoryIsBlank_ReportsUnsupportedPlatform() =>
        Assert.Equal(GameShortcutStatus.UnsupportedPlatform, CreateService().DeleteShortcutInDirectory(new LauncherStatusSnapshot(), null).Status);

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_WhenPlatformProbeThrows_ReturnsFaultedTask()
    {
        var service = new GameShortcutService(
            LauncherProfiles.BlueArchiveJapan,
            displayNames: null,
            new GameShortcutService.ShortcutEnvironment(
                _ => false,
                () => false,
                () => throw new InvalidOperationException("platform probe failed"),
                () => null));

        var task = service.CreateShortcutInDirectoryAsync(new LauncherStatusSnapshot(), CreateDir("desktop"));

        Assert.False(task.IsCompletedSuccessfully);
        await Assert.ThrowsAsync<InvalidOperationException>(() => task);
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_WhenOnlyRemoteNameAvailable_ReturnsGameNotResolved()
    {
        var gameDir = CreateDir("game");
        File.WriteAllText(Path.Combine(gameDir, "RemoteGame.exe"), string.Empty);
        CreateStartScript(gameDir);
        var shortcutDir = CreateDir("desktop");
        var snapshot = new LauncherStatusSnapshot
        {
            LocalGame = new LocalInstallationState { GamePath = gameDir, GameConfig = new GameLauncherConfig() },
            Remote = new LauncherRemoteState { GameConfig = new GameConfigResponse { GameStartExeName = "RemoteGame" } }
        };

        var result = await CreateService().CreateShortcutInDirectoryAsync(snapshot, shortcutDir);

        Assert.Equal(GameShortcutStatus.GameNotResolved, result.Status);
        Assert.False(File.Exists(Path.Combine(shortcutDir, "BlueArchive_JP.lnk")));
    }

    [Fact]
    public void TryOpenGameFolder_WhenFolderMissing_ReturnsFalseAndSkipsOpener()
    {
        var calls = 0;
        var service = CreateService(openDir: _ => { calls++; return true; });
        Assert.False(service.TryOpenGameFolder(PathSnapshot(Path.Combine(tempDirectory, "missing"))));
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryOpenGameFolder_WhenFolderExists_ReturnsOpenerResult(bool openerResult)
    {
        var gameDir = CreateDir("game");
        string? opened = null;
        var service = CreateService(openDir: d => { opened = d; return openerResult; });

        Assert.Equal(openerResult, service.TryOpenGameFolder(PathSnapshot(gameDir)));
        Assert.Equal(gameDir, opened);
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenGameResolved_WritesStableShortcutFileName()
    {
        var gameDir = CreateGameDirectoryWithClient(withStartScript: true);
        var shortcutDir = CreateDir("desktop");

        var result = await CreateService().CreateShortcutInDirectoryAsync(Snapshot(gameDir), shortcutDir);

        var expected = Path.Combine(shortcutDir, "BlueArchive_JP.lnk");
        Assert.Equal(GameShortcutStatus.Created, result.Status);
        Assert.True(File.Exists(expected));
        Assert.Equal(expected, result.Detail);
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_OnWindows_TargetsRunBatWithGameFolderWorkingDirectory()
    {
        var gameDir = CreateGameDirectoryWithClient("游戏 folder");
        var startScriptPath = CreateStartScript(gameDir);
        var shortcutDir = CreateDir("桌面 folder");

        var result = await CreateService().CreateShortcutInDirectoryAsync(Snapshot(gameDir), shortcutDir);

        Assert.Equal(GameShortcutStatus.Created, result.Status);
        var (targetPath, workingDir, arguments) = ReadShortcutTarget(result.Detail);
        Assert.Equal(startScriptPath, targetPath, ignoreCase: true);
        Assert.Equal(gameDir, workingDir, ignoreCase: true);
        Assert.Equal(string.Empty, arguments);
        Assert.DoesNotContain("--launch-game", targetPath, StringComparison.OrdinalIgnoreCase);
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenStartScriptMissing_ReturnsGameNotResolved()
    {
        var gameDir = CreateGameDirectoryWithClient();
        var shortcutDir = CreateDir("desktop");

        var result = await CreateService().CreateShortcutInDirectoryAsync(Snapshot(gameDir), shortcutDir);

        Assert.Equal(GameShortcutStatus.GameNotResolved, result.Status);
        Assert.False(File.Exists(Path.Combine(shortcutDir, "BlueArchive_JP.lnk")));
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenGameClientPresent_PinsIconToGameClient()
    {
        var gameDir = CreateGameDirectoryWithClient(withStartScript: true);
        var gameClientPath = Path.Combine(gameDir, LauncherProfiles.BlueArchiveJapan.GameExecutableFileName);
        File.WriteAllText(gameClientPath, string.Empty);

        var result = await CreateService().CreateShortcutInDirectoryAsync(Snapshot(gameDir), CreateDir("desktop"));

        Assert.Equal(GameShortcutStatus.Created, result.Status);
        Assert.Equal((gameClientPath, 0), ReadShortcutIconLocation(result.Detail));
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenGameClientMissing_FallsBackToStartExecutableIcon()
    {
        var gameDir = CreateGameDirectoryWithClient(withStartScript: true);
        var result = await CreateService().CreateShortcutInDirectoryAsync(Snapshot(gameDir), CreateDir("desktop"));

        Assert.Equal(GameShortcutStatus.Created, result.Status);
        Assert.Equal((Path.Combine(gameDir, "CafeTestGame.exe"), 0), ReadShortcutIconLocation(result.Detail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveShortcutIconPath_PrefersGameClientWhenPresent(bool clientPresent)
    {
        var gameDir = CreateDir("game");
        var clientPath = Path.Combine(gameDir, LauncherProfiles.BlueArchiveJapan.GameExecutableFileName);
        if (clientPresent) File.WriteAllText(clientPath, string.Empty);

        var iconPath = GameShortcutService.ResolveShortcutIconPath(
            PathSnapshot(gameDir), @"C:\games\loader.exe", LauncherProfiles.BlueArchiveJapan.GameExecutableFileName);

        Assert.Equal(clientPresent ? clientPath : @"C:\games\loader.exe", iconPath);
    }

    [Fact]
    public void ResolveStableShortcutFileName_IgnoresUiLanguageAndExecutableName()
    {
        var localizer = new LocalizationService();
        var service = CreateService(localizer);
        try
        {
            localizer.SetLanguage(LauncherLanguages.Japanese);
            var japanese = service.ResolveStableShortcutFileName(@"C:\games\BlueArchive_JP.exe");
            localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
            var chinese = service.ResolveStableShortcutFileName(@"C:\games\BlueArchive_JP.exe");
            Assert.Equal("BlueArchive_JP", japanese);
            Assert.Equal(japanese, chinese);
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    [Fact]
    public void SanitizeFileName_WhenNameContainsPathSeparator_ReplacesIt() =>
        Assert.Equal("a b", GameShortcutService.SanitizeFileName("a/b"));

    [Fact]
    public void SanitizeFileName_WhenNameContainsWindowsInvalidCharacters_ReplacesThem()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows 专属非法字符集断言仅在 Windows 上有效。");
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal("Blue   Archive", GameShortcutService.SanitizeFileName("Blue<>:Archive|?"));
    }

    private static T ReadShellLink<T>(string shortcutPath, Func<TestShellLinkW, T> reader)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Shell Link COM 接口仅在 Windows 上可用。");
        if (!OperatingSystem.IsWindows()) return default!;
        var shellLink = (TestShellLinkW)new ShellLinkCom();
        try
        {
            ((IPersistFile)shellLink).Load(shortcutPath, 0);
            return reader(shellLink);
        }
        finally { _ = Marshal.ReleaseComObject(shellLink); }
    }

    private static (string IconPath, int IconIndex) ReadShortcutIconLocation(string shortcutPath) =>
        ReadShellLink(shortcutPath, link =>
        {
            var iconPath = new StringBuilder(260);
            link.GetIconLocation(iconPath, iconPath.Capacity, out var iconIndex);
            return (iconPath.ToString(), iconIndex);
        });

    private static (string TargetPath, string WorkingDirectory, string Arguments) ReadShortcutTarget(string shortcutPath) =>
        ReadShellLink(shortcutPath, link =>
        {
            StringBuilder target = new(260), workDir = new(260), args = new(260);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            link.GetWorkingDirectory(workDir, workDir.Capacity);
            link.GetArguments(args, args.Capacity);
            return (target.ToString(), workDir.ToString(), args.ToString());
        });

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface TestShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMax, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pointerIdList);
        void SetIDList(IntPtr pointerIdList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMax);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMax);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMax);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchMax, out int iconIndex);
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenGameUnresolved_ReturnsGameNotResolved() =>
        Assert.Equal(GameShortcutStatus.GameNotResolved,
            (await CreateService().CreateShortcutInDirectoryAsync(PathSnapshot(tempDirectory), CreateDir("desktop"))).Status);

    [Fact]
    public void ResolveLauncherExecutablePath_WhenAppImageExists_UsesPersistentImageAfterUnmount()
    {
        var mounted = CreateLauncher();
        var appImage = Path.Combine(tempDirectory, "Cafe.Launcher.AppImage");
        File.WriteAllText(appImage, "image");

        var resolved = GameShortcutService.ResolveLauncherExecutablePath(mounted, appImage);
        File.Delete(mounted);

        Assert.Equal(appImage, resolved);
        Assert.True(File.Exists(resolved));
        var escaped = appImage.Replace(@"\", @"\\\\", StringComparison.Ordinal);
        Assert.Contains($"Exec=\"{escaped}\" {Program.LaunchGameArgument}",
            GameShortcutService.BuildDesktopEntry("Blue Archive", resolved!, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("missing.AppImage")]
    public void ResolveLauncherExecutablePath_WhenAppImageIsUnavailable_KeepsExecutable(string? appImage)
    {
        var executable = CreateLauncher();
        Assert.Equal(executable, GameShortcutService.ResolveLauncherExecutablePath(executable, appImage));
        Assert.Equal(executable, GameShortcutService.ResolveLauncherExecutablePath(executable, Path.Combine(tempDirectory, "missing.AppImage")));
    }

    [Fact]
    public void BuildDesktopEntry_WithLauncherPath_IncludesLaunchGameArgument()
    {
        var lines = GameShortcutService.BuildDesktopEntry("Blue Archive", @"/opt/cafe-launcher/Cafe.Launcher", "/opt/cafe-launcher/Assets/app-icon.ico")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
            [
                "[Desktop Entry]", "Type=Application", "Name=Blue Archive",
                $"Exec=\"/opt/cafe-launcher/Cafe.Launcher\" {Program.LaunchGameArgument}",
                "Icon=/opt/cafe-launcher/Assets/app-icon.ico", "Terminal=false", "Categories=Game;"
            ],
            lines);
    }

    [Fact]
    public void BuildDesktopEntry_WhenPathsUseWindowsSeparators_EscapesExecAndIconIndependently()
    {
        var content = GameShortcutService.BuildDesktopEntry("Blue Archive", @"C:\Games\Cafe.Launcher", @"C:\Games\Assets\app-icon.ico");
        Assert.Contains("""Exec="C:\\\\Games\\\\Cafe.Launcher" --launch-game""", content, StringComparison.Ordinal);
        Assert.Contains(@"Icon=C:\\Games\\Assets\\app-icon.ico", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("%", "%%")]
    [InlineData("\"", "\\\\\"")]
    [InlineData("\\", "\\\\\\\\")]
    [InlineData("$", "\\\\$")]
    [InlineData("`", "\\\\`")]
    [InlineData("\n", "\\n")]
    [InlineData("\r", "\\r")]
    [InlineData("\t", "\\t")]
    public void BuildDesktopEntry_WhenPathHasReservedCharacters_EscapesBothParsingLayers(string character, string escaped)
    {
        var content = GameShortcutService.BuildDesktopEntry("Blue Archive", "/games/a" + character + "b/Cafe.Launcher", null);
        var prefix = character == "%" ? "/usr/bin/env -- " : "";
        Assert.Contains($"Exec={prefix}\"/games/a{escaped}b/Cafe.Launcher\" {Program.LaunchGameArgument}", content, StringComparison.Ordinal);
        Assert.Equal(6, content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void BuildDesktopEntry_WhenNameOrIconHasControlCharacters_DoesNotInjectKeys()
    {
        var content = GameShortcutService.BuildDesktopEntry("Blue\nTerminal=true", "/games/Cafe.Launcher", "/games/icon\\name\nTerminal=true.ico");
        Assert.Contains("Name=Blue\\nTerminal=true", content, StringComparison.Ordinal);
        Assert.Contains("Icon=/games/icon\\\\name\\nTerminal=true.ico", content, StringComparison.Ordinal);
        Assert.DoesNotContain("\nTerminal=true", content, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildDesktopEntry_WhenIconMissing_OmitsIconLine() =>
        Assert.DoesNotContain("Icon=", GameShortcutService.BuildDesktopEntry("Blue Archive", @"/opt/cafe-launcher/Cafe.Launcher", null), StringComparison.Ordinal);

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_OnLinux_WritesDesktopEntryThatLaunchesThroughLauncher()
    {
        var launcherPath = CreateLauncher();
        var shortcutDir = CreateDir("desktop");
        var result = await CreateLinuxService(launcherPath).CreateShortcutInDirectoryAsync(Snapshot(CreateGameDirectoryWithClient()), shortcutDir);

        var entryPath = Path.Combine(shortcutDir, "BlueArchive_JP.desktop");
        Assert.Equal(GameShortcutStatus.Created, result.Status);
        Assert.True(File.Exists(entryPath));
        Assert.Equal(entryPath, result.Detail);
        var content = File.ReadAllText(entryPath);
        foreach (var expected in new[]
        {
            "[Desktop Entry]", "Type=Application", "Name=Blue Archive",
            $"Exec=\"{launcherPath.Replace(@"\", @"\\\\", StringComparison.Ordinal)}\" {Program.LaunchGameArgument}",
            "Terminal=false", "Categories=Game;"
        })
        {
            Assert.Contains(expected, content, StringComparison.Ordinal);
        }
        Assert.DoesNotContain(".exe\"", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_OnLinux_WhenIconAssetPresent_ReferencesIt()
    {
        var launcherPath = CreateLauncher();
        var iconPath = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(launcherPath)!, "Assets")).FullName, "app-icon.ico");
        File.WriteAllText(iconPath, string.Empty);

        var result = await CreateLinuxService(launcherPath).CreateShortcutInDirectoryAsync(Snapshot(CreateGameDirectoryWithClient()), CreateDir("desktop"));

        Assert.Equal(GameShortcutStatus.Created, result.Status);
        Assert.Contains($"Icon={iconPath.Replace(@"\", @"\\", StringComparison.Ordinal)}", File.ReadAllText(result.Detail), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_OnLinuxWithMissingLauncher_ReturnsGameNotResolved()
    {
        var result = await CreateLinuxService(Path.Combine(tempDirectory, "missing", "Cafe.Launcher"))
            .CreateShortcutInDirectoryAsync(PathSnapshot(tempDirectory), CreateDir("desktop"));
        Assert.Equal(GameShortcutStatus.GameNotResolved, result.Status);
        Assert.Empty(result.Detail);
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_OnLinux_WhenGameUnresolved_ReturnsGameNotResolved() =>
        Assert.Equal(GameShortcutStatus.GameNotResolved,
            (await CreateLinuxService(CreateLauncher()).CreateShortcutInDirectoryAsync(PathSnapshot(tempDirectory), CreateDir("desktop"))).Status);

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_OnUnsupportedPlatform_ReturnsUnsupportedPlatform()
    {
        var service = new GameShortcutService(LauncherProfiles.BlueArchiveJapan, DisplayNamesFor(new LocalizationService()),
            new GameShortcutService.ShortcutEnvironment(_ => true, () => false, () => false, () => null));
        Assert.Equal(GameShortcutStatus.UnsupportedPlatform,
            (await service.CreateShortcutInDirectoryAsync(new LauncherStatusSnapshot(), CreateDir("desktop"))).Status);
    }

    [Fact]
    public async Task DeleteShortcutInDirectory_AfterLanguageSwitch_RemovesStableAndEveryLocalizedEntry()
    {
        var desktopDir = CreateDir("desktop");
        var localizer = new LocalizationService();
        var service = CreateLinuxService(CreateLauncher(), localizer);
        var snapshot = Snapshot(CreateGameDirectoryWithClient());
        try
        {
            localizer.SetLanguage(LauncherLanguages.Japanese);
            var created = await service.CreateShortcutInDirectoryAsync(snapshot, desktopDir);
            var stablePath = Path.Combine(desktopDir, "BlueArchive_JP.desktop");
            Assert.Equal(GameShortcutStatus.Created, created.Status);
            Assert.Equal(stablePath, created.Detail);

            var legacyPaths = WriteLegacyLocalizedShortcuts(localizer, desktopDir, ".desktop");
            Assert.Equal(4, legacyPaths.Count);
            var unrelated = Path.Combine(desktopDir, "Vacation Photo.desktop");
            File.WriteAllText(unrelated, "unrelated entry");

            localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
            Assert.Equal(GameShortcutStatus.Deleted, service.DeleteShortcutInDirectory(snapshot, desktopDir).Status);
            Assert.False(File.Exists(stablePath));
            Assert.All(legacyPaths, p => Assert.False(File.Exists(p)));
            Assert.Equal([unrelated], Directory.GetFiles(desktopDir));
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    [Fact]
    public void DeleteShortcutInDirectory_WhenOnlyLocalizedLegacyEntryExists_RemovesIt()
    {
        var desktopDir = CreateDir("desktop");
        var localizer = new LocalizationService();
        var service = CreateLinuxService(Path.Combine(tempDirectory, "launcher", "Cafe.Launcher"), localizer);
        try
        {
            var legacyPaths = WriteLegacyLocalizedShortcuts(localizer, desktopDir, ".desktop");
            localizer.SetLanguage(LauncherLanguages.TraditionalChinese);
            Assert.Equal(GameShortcutStatus.Deleted, service.DeleteShortcutInDirectory(PathSnapshot(CreateDir("game")), desktopDir).Status);
            Assert.All(legacyPaths, p => Assert.False(File.Exists(p)));
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_AfterLanguageSwitch_RemovesLegacyEntriesAndKeepsSingleStableEntry()
    {
        var desktopDir = CreateDir("desktop");
        var localizer = new LocalizationService();
        var service = CreateLinuxService(CreateLauncher(), localizer);
        try
        {
            var legacyPaths = WriteLegacyLocalizedShortcuts(localizer, desktopDir, ".desktop");
            var unrelated = Path.Combine(desktopDir, "Notes.desktop");
            File.WriteAllText(unrelated, "unrelated entry");

            localizer.SetLanguage(LauncherLanguages.Japanese);
            var result = await service.CreateShortcutInDirectoryAsync(Snapshot(CreateGameDirectoryWithClient()), desktopDir);

            var stablePath = Path.Combine(desktopDir, "BlueArchive_JP.desktop");
            Assert.Equal(GameShortcutStatus.Created, result.Status);
            Assert.Equal(stablePath, result.Detail);
            Assert.All(legacyPaths, p => Assert.False(File.Exists(p)));
            Assert.Equal(new[] { stablePath, unrelated }.Order(), Directory.GetFiles(desktopDir).Order());
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    [Fact]
    public async Task CreateShortcutInDirectoryAsync_WhenLanguageChangedBetweenCalls_KeepsOneStableEntry()
    {
        var desktopDir = CreateDir("desktop");
        var localizer = new LocalizationService();
        var service = CreateLinuxService(CreateLauncher(), localizer);
        var snapshot = Snapshot(CreateGameDirectoryWithClient());
        try
        {
            localizer.SetLanguage(LauncherLanguages.Japanese);
            var first = await service.CreateShortcutInDirectoryAsync(snapshot, desktopDir);
            localizer.SetLanguage(LauncherLanguages.English);
            var second = await service.CreateShortcutInDirectoryAsync(snapshot, desktopDir);

            Assert.Equal(GameShortcutStatus.Created, first.Status);
            Assert.Equal(GameShortcutStatus.Created, second.Status);
            Assert.Equal(first.Detail, second.Detail);
            Assert.Equal([Path.Combine(desktopDir, "BlueArchive_JP.desktop")], Directory.GetFiles(desktopDir));
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    [WindowsFact]
    public async Task CreateShortcutInDirectoryAsync_WhenLanguageSwitched_ReplacesLocalizedLnkAndDeletesEveryName()
    {
        var desktopDir = CreateDir("desktop");
        var localizer = new LocalizationService();
        var service = CreateService(localizer);
        var snapshot = Snapshot(CreateGameDirectoryWithClient(withStartScript: true));
        try
        {
            localizer.SetLanguage(LauncherLanguages.Japanese);
            var first = await service.CreateShortcutInDirectoryAsync(snapshot, desktopDir);
            var stablePath = Path.Combine(desktopDir, "BlueArchive_JP.lnk");
            Assert.Equal(GameShortcutStatus.Created, first.Status);
            Assert.Equal(stablePath, first.Detail);

            var legacyPaths = WriteLegacyLocalizedShortcuts(localizer, desktopDir, ".lnk");
            var unrelated = Path.Combine(desktopDir, "Groceries.lnk");
            File.WriteAllText(unrelated, "unrelated entry");

            localizer.SetLanguage(LauncherLanguages.English);
            Assert.Equal(GameShortcutStatus.Created, (await service.CreateShortcutInDirectoryAsync(snapshot, desktopDir)).Status);
            Assert.All(legacyPaths, p => Assert.False(File.Exists(p)));

            Assert.Equal(GameShortcutStatus.Deleted, service.DeleteShortcutInDirectory(snapshot, desktopDir).Status);
            Assert.False(File.Exists(stablePath));
            Assert.True(File.Exists(unrelated));
        }
        finally { localizer.SetLanguage(LauncherLanguages.English); }
    }

    private static GameShortcutService CreateLinuxService(string launcherPath, LocalizationService? localizer = null) => new(
        LauncherProfiles.BlueArchiveJapan,
        DisplayNamesFor(localizer ?? new LocalizationService()),
        new GameShortcutService.ShortcutEnvironment(_ => true, () => false, () => true, () => launcherPath));

    private string CreateLauncher()
    {
        var launcherPath = Path.Combine(CreateDir("launcher"), "Cafe.Launcher");
        File.WriteAllText(launcherPath, string.Empty);
        return launcherPath;
    }

    private string CreateGameDirectoryWithClient(string dirName = "game", bool withStartScript = false)
    {
        var gameDir = CreateDir(dirName);
        File.WriteAllText(Path.Combine(gameDir, "CafeTestGame.exe"), string.Empty);
        if (withStartScript) CreateStartScript(gameDir);
        return gameDir;
    }

    private static LauncherStatusSnapshot PathSnapshot(string gameDir) => new() { LocalGame = new LocalInstallationState { GamePath = gameDir } };

    private static LauncherStatusSnapshot Snapshot(string gameDir) => new()
    {
        LocalGame = new LocalInstallationState { GamePath = gameDir, GameConfig = new GameLauncherConfig { Name = "CafeTestGame" } }
    };

    private static List<string> WriteLegacyLocalizedShortcuts(LocalizationService localizer, string directory, string extension)
    {
        string[] languages = [LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese];
        var paths = new List<string>(languages.Length);
        foreach (var language in languages)
        {
            localizer.SetLanguage(language);
            var path = Path.Combine(directory, $"{GameShortcutService.SanitizeFileName(localizer.T(LocalizationKeys.GameDisplayName))}{extension}");
            File.WriteAllText(path, "legacy entry");
            paths.Add(path);
        }
        return paths;
    }

    private static string CreateStartScript(string gameDirectory)
    {
        var path = Path.Combine(gameDirectory, LauncherProfiles.BlueArchiveJapan.GameStartScriptFileName);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute([CallerFilePath] string sourceFilePath = "", [CallerLineNumber] int sourceLineNumber = -1)
            : base(sourceFilePath, sourceLineNumber)
        {
            if (!OperatingSystem.IsWindows()) Skip = "Shortcut creation uses Windows shell COM interfaces.";
        }
    }
}
