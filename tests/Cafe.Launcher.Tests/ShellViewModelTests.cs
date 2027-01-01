using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class ShellViewModelTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    [Theory]
    [InlineData(null, "--", 1024L, "1KB")]
    [InlineData("garbage", "garbage", 1024L, "1KB")]
    [InlineData("10GB", "10GB", null, "--")]
    public void ApplySnapshot_WhenSpaceIsUnknown_ShowsValuesWithoutConclusion(
        string? size, string requiredText, long? available, string availableText)
    {
        var localizer = new LocalizationService();
        using var shell = CreateShell(localizer, _ => available);
        shell.ApplySnapshot(Snapshot(size));

        Assert.Equal(localizer.F(LocalizationKeys.DiskSpace, requiredText, availableText), shell.DiskSpaceText);
        Assert.False(shell.IsInstallBlockedByDiskSpace);
        Assert.Empty(shell.InstallDiskSpaceMessage);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, 6, true)]
    [InlineData(LauncherRuntimeState.NotInstalled, 10, false)]
    [InlineData(LauncherRuntimeState.NotInstalled, 20, false)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, 6, false)]
    [InlineData(LauncherRuntimeState.Corrupted, 6, false)]
    public void ApplySnapshot_WhenSpaceIsKnown_UsesOneReadAndBlocksOnlyFreshInstallShortage(
        LauncherRuntimeState state, int available, bool blocked)
    {
        var localizer = new LocalizationService();
        var paths = new List<string>();
        using var shell = CreateShell(localizer, path =>
        {
            paths.Add(path);
            return available * Gigabyte;
        });
        var snapshot = Snapshot("10 GB");
        snapshot.RuntimeState = state;
        shell.ApplySnapshot(snapshot);

        Assert.Equal(snapshot.LocalGame.GamePath, Assert.Single(paths));
        var baseText = localizer.F(LocalizationKeys.DiskSpace, "10GB", $"{available}GB");
        var suffix = available < 10
            ? localizer.F(LocalizationKeys.DiskSpaceShortSuffix, "4GB")
            : localizer.T(LocalizationKeys.DiskSpaceOkSuffix);
        Assert.Equal($"{baseText} {suffix}", shell.DiskSpaceText);
        Assert.Equal(blocked, shell.IsInstallBlockedByDiskSpace);
        Assert.Equal(blocked ? localizer.F(LocalizationKeys.DiskSpaceInsufficientDetail, "10GB", "6GB") : "",
            shell.InstallDiskSpaceMessage);
    }

    [Theory]
    [InlineData(PatchUrlGroups.Cafe, LaunchCheckModes.RemoteManifest, LocalizationKeys.DownloadSourceCafe, LocalizationKeys.StatusLaunchCheckRemote)]
    [InlineData(PatchUrlGroups.Official, LaunchCheckModes.None, LocalizationKeys.DownloadSourceOfficial, LocalizationKeys.StatusLaunchCheckNone)]
    [InlineData("unknown", "unknown", LocalizationKeys.DownloadSourceOfficial, LocalizationKeys.StatusLaunchCheckLocal)]
    public void ApplySnapshot_UsesStoredCodesAndKeepsSourceOnRefreshError(
        string source, string check, LocalizationKeys sourceKey, LocalizationKeys checkKey)
    {
        var localizer = new LocalizationService();
        using var shell = CreateShell(localizer, _ => null);
        var snapshot = Snapshot(null);
        snapshot.Settings.PatchUrlGroup = source;
        snapshot.Settings.LaunchCheckMode = check;
        shell.ApplySnapshot(snapshot);

        var expectedSource = localizer.F(LocalizationKeys.DownloadSourceValue, localizer.T(sourceKey));
        Assert.Equal(expectedSource, shell.DownloadSourceText);
        Assert.Equal(localizer.T(checkKey), shell.LaunchCheckValueText);
        shell.SetRefreshError(source);
        Assert.Equal(expectedSource, shell.DownloadSourceText);
        Assert.Equal(localizer.T(LocalizationKeys.GameRemoteStateUnavailable), shell.NetworkText);
    }

    [Fact]
    public void BuildInfoRows_ExposeAllFiveRowsAndRefreshOnLanguageChange()
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.English);
        var identity = new LauncherBuildIdentity("1.2.3", "abc1234", "2026-12-29", "Release");
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            localizer,
            new SnackbarService(),
            new PresentationEnvironment { GetLocalNow = static () => LauncherTestGraph.DefaultLocalNow },
            new DiskSpaceService(),
            identity);

        shell.ApplyLanguage(LauncherLanguages.English, hasSnapshot: true);

        Assert.Equal(5, shell.BuildInfoRows.Count);
        Assert.Equal(
            [
                localizer.T(LocalizationKeys.AboutRowCommit),
                localizer.T(LocalizationKeys.AboutRowBuildConfig),
                localizer.T(LocalizationKeys.AboutRowRuntime),
                localizer.T(LocalizationKeys.AboutRowAvalonia),
                localizer.T(LocalizationKeys.AboutRowPlatform)
            ],
            shell.BuildInfoRows.Select(r => r.Label).ToArray());
        Assert.Equal(
            [
                "abc1234",
                "Release",
                shell.FrameworkVersionText,
                shell.AvaloniaVersionText,
                shell.PlatformValue
            ],
            shell.BuildInfoRows.Select(r => r.Value).ToArray());

        var englishCommitLabel = shell.BuildInfoRows[0].Label;
        shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: true);

        Assert.Equal(5, shell.BuildInfoRows.Count);
        Assert.NotEqual(englishCommitLabel, shell.BuildInfoRows[0].Label);
        Assert.Equal(localizer.T(LocalizationKeys.AboutRowCommit), shell.BuildInfoRows[0].Label);
    }

    private static ShellViewModel CreateShell(LocalizationService localizer, Func<string, long?> available) =>
        new(LauncherProfiles.Cafe, localizer, new SnackbarService(),
            new PresentationEnvironment { GetLocalNow = static () => LauncherTestGraph.DefaultLocalNow },
            new DiskSpaceService { GetAvailableBytesOverride = available });

    private static LauncherStatusSnapshot Snapshot(string? size) => new()
    {
        RuntimeState = LauncherRuntimeState.NotInstalled,
        LocalGame = new LocalInstallationState { GamePath = @"C:\Games\YostarGames\BlueArchive_JP" },
        Remote = new LauncherRemoteState { GameConfig = new GameConfigResponse { DecompressionSize = size } }
    };
}
