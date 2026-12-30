using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 数据根模块的契约：进程根怎么解析、统一分层路径落在哪里、注入是否真的决定落点。
/// 「哪些文件可以解析进程根」由 <see cref="TestUserDataIsolationTests"/> 的结构守卫钉住。
/// </summary>
public sealed class LauncherDataRootTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public void Root_WhenGivenRelativePath_ResolvesToAbsolutePath()
    {
        var relative = Path.Combine(".", Guid.NewGuid().ToString("N"), "..", "data-root");

        var dataRoot = new LauncherDataRoot(relative);

        Assert.Equal(Path.GetFullPath(relative), dataRoot.Root);
    }

    [Fact]
    public void NamedPaths_FollowUnifiedKebabCaseHierarchy()
    {
        var dataRoot = new LauncherDataRoot(tempDir, LauncherProfiles.BlueArchiveJapan.RuntimeId);
        var gameDir = Path.Combine(dataRoot.Root, "games", LauncherProfiles.BlueArchiveJapan.RuntimeId);
        var logsDir = Path.Combine(dataRoot.Root, "logs");
        var diagnosticsDir = Path.Combine(dataRoot.Root, "diagnostics");
        var cacheDir = Path.Combine(dataRoot.Root, "cache");

        Assert.Equal(Path.Combine(dataRoot.Root, "settings.json"), dataRoot.SettingsPath);
        Assert.Equal(Path.Combine(dataRoot.Root, "settings.json.bak"), dataRoot.SettingsBackupPath);

        Assert.Equal(gameDir, dataRoot.GameDataDirectory);
        Assert.Equal(Path.Combine(gameDir, "settings.json"), dataRoot.GameSettingsPath);
        Assert.Equal(Path.Combine(gameDir, "settings.json.bak"), dataRoot.GameSettingsBackupPath);
        Assert.Equal(Path.Combine(gameDir, "activity.json"), dataRoot.ActivityPath);
        Assert.Equal(Path.Combine(gameDir, "download-state.json"), dataRoot.DownloadStatePath);
        Assert.Equal(Path.Combine(gameDir, "shown-notices.json"), dataRoot.NoticeStatePath);

        Assert.Equal(logsDir, dataRoot.LogDirectory);
        Assert.Equal(Path.Combine(logsDir, "runner-output.log"), dataRoot.RunnerOutputPath);
        Assert.Equal(Path.Combine(logsDir, "update-apply.log"), dataRoot.UpdateApplyLogPath);

        Assert.Equal(diagnosticsDir, dataRoot.DiagnosticsDirectory);
        Assert.Equal(Path.Combine(diagnosticsDir, "crash-reports"), dataRoot.CrashReportsDirectory);
        Assert.Equal(Path.Combine(diagnosticsDir, "log-exports"), dataRoot.LogExportDirectory);
        Assert.Equal(Path.Combine(diagnosticsDir, "compatibility-environment.json"), dataRoot.CompatibilityEnvironmentPath);
        Assert.Equal(Path.Combine(diagnosticsDir, "prefix-metadata.json"), dataRoot.PrefixMetadataPath);

        Assert.Equal(cacheDir, dataRoot.CacheDirectory);
        Assert.Equal(Path.Combine(cacheDir, "images"), dataRoot.ImageCacheDirectory);
        Assert.Equal(Path.Combine(cacheDir, "updates"), dataRoot.UpdateDirectory);
    }

    [Fact]
    public void ResolveLayout_UsesUnifiedLowercaseSlugAcrossAllPlatforms()
    {
        var dataHome = tempDir.Sub("data-home");

        var dataRoot = LauncherDataRoot.ResolveLayout(
            "Cafe Launcher",
            testOverride: null,
            dataHome: dataHome);

        Assert.Equal(Path.Combine(dataHome, "cafe-launcher"), dataRoot.Root);
    }

    [Fact]
    public void ResolveLayout_WhenTestOverrideIsSet_UsesTheIsolatedRoot()
    {
        var relativeOverride = Path.Combine(".", Guid.NewGuid().ToString("N"), "..", "isolated");

        var dataRoot = LauncherDataRoot.ResolveLayout(
            "Cafe Launcher",
            relativeOverride,
            dataHome: tempDir.Sub("xdg-data"));

        Assert.Equal(Path.GetFullPath(relativeOverride), dataRoot.Root);
    }

    [Theory]
    [InlineData("Cafe Launcher", "cafe-launcher")]
    [InlineData("  Cafe   Launcher  ", "cafe-launcher")]
    [InlineData("Launcher", "launcher")]
    public void ToDirectoryName_NormalizesCaseAndWhitespace(string productName, string expected)
    {
        Assert.Equal(expected, LauncherDataRoot.ToDirectoryName(productName));
    }

    [Theory]
    [InlineData("/absolute/xdg", true)]
    [InlineData("relative/xdg", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void ResolveXdgDirectory_HonorsOnlyAbsoluteValues(string? configured, bool usesConfigured)
    {
        var expected = usesConfigured
            ? Path.GetFullPath("/absolute/xdg")
            : Path.Combine("/home/user", ".local/share");

        Assert.Equal(
            expected,
            LauncherDataRoot.ResolveXdgDirectory(configured, "/home/user", ".local/share"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WhenRootIsMissing_Throws(string? root)
    {
        Assert.ThrowsAny<ArgumentException>(() => new LauncherDataRoot(root!));
    }

    [Fact]
    public void GameScopedPaths_WhenGameIdIsOmitted_ThrowUntilBoundViaForGame()
    {
        var unscoped = new LauncherDataRoot(tempDir);

        Assert.Null(unscoped.GameId);
        Assert.Throws<InvalidOperationException>(() => _ = unscoped.GameDataDirectory);
        Assert.Throws<InvalidOperationException>(() => _ = unscoped.GameSettingsPath);

        var scoped = unscoped.ForGame("blue-archive-jp");
        Assert.Equal("blue-archive-jp", scoped.GameId);
        Assert.Same(scoped, scoped.ForGame("blue-archive-jp"));
    }

    [Fact]
    public void InjectingADataRoot_DecidesWhereTheWrittenFileLands()
    {
        var dataRoot = new LauncherDataRoot(tempDir, LauncherProfiles.BlueArchiveJapan.RuntimeId);

        using var settings = new LauncherSettingsService(dataRoot);

        Assert.Equal(Path.Combine(tempDir, LauncherPaths.LauncherSettingsFileName), settings.SettingsPath);
        Assert.Equal(
            Path.Combine(tempDir, "games", LauncherProfiles.BlueArchiveJapan.RuntimeId, LauncherPaths.LauncherSettingsFileName),
            settings.GameSettingsPath);
    }

    [Fact]
    public async Task SaveAsync_ThroughTheInjectedRoot_WritesGlobalAndGameSettingsFiles()
    {
        var dataRoot = new LauncherDataRoot(tempDir, LauncherProfiles.BlueArchiveJapan.RuntimeId);

        using var settings = new LauncherSettingsService(dataRoot);
        await settings.SaveAsync(LauncherSettings.CreateDefaults());

        Assert.True(File.Exists(dataRoot.SettingsPath));
        Assert.True(File.Exists(dataRoot.GameSettingsPath));
        Assert.Equal([dataRoot.SettingsPath], Directory.GetFiles(tempDir));
    }

    [Fact]
    public void Constructor_WhenDataRootIsNull_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new NoticeStateService(null!));
        Assert.Throws<ArgumentNullException>(() => new CrashReportStore(null!));
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }
}
