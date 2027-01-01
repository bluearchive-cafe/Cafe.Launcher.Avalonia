using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Features.SetupWizard;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 更新结果的 trigger 策略表：启动检查只呈现「有更新」，失败与已最新保持静默；手动检查三态都呈现。
/// 版本标记 的动作复用本次结果开对话框，不发起第二次检查。
/// </summary>
[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LauncherUpdatePresenterTests : IDisposable
{
    private readonly TestDirectory tempDirectory = TestDirectory.Create();

    public void Dispose() => tempDirectory.Dispose();

    [Fact]
    public async Task Present_StartupFailure_StaysSilent()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Failed(message: "simulated check failure"),
            LauncherUpdateTrigger.Startup);

        Assert.False(context.Presenter.HasUpdate);
        Assert.Null(context.Presenter.CheckError);
        Assert.Null(context.Presenter.StatusText);
    }

    [Fact]
    public async Task Present_StartupUpToDate_StaysSilent()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded("1.0.0", [], isUpdateAvailable: false),
            LauncherUpdateTrigger.Startup);

        Assert.False(context.Presenter.HasUpdate);
        Assert.Null(context.Presenter.CheckError);
        Assert.Null(context.Presenter.StatusText);
    }

    [Fact]
    public async Task Present_StartupUpdateAvailable_KeepsBadgeUntilConfirmedCurrentOrChannelChange()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded("9.9.9", CreateFiles(), isUpdateAvailable: true),
            LauncherUpdateTrigger.Startup);

        Assert.True(context.Presenter.HasUpdate);
        Assert.False(context.Dialogs.LauncherUpdate.IsVisible);
        await context.Presenter.PresentAsync(LauncherUpdateCheckResult.Failed(message: "offline"), LauncherUpdateTrigger.Startup);
        Assert.Contains("9.9.9", context.Presenter.BadgeText, StringComparison.Ordinal);
        await context.Presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("10.0.0", [], true), LauncherUpdateTrigger.Startup);
        Assert.Contains("10.0.0", context.Presenter.BadgeText, StringComparison.Ordinal);
        await context.Presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("10.0.0", [], false), LauncherUpdateTrigger.Manual);
        Assert.False(context.Presenter.HasUpdate);
        var old = context.Presenter.BeginCheck(UpdateChannels.Stable);
        await context.Presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("9.9.9", [], true), LauncherUpdateTrigger.Startup, old);
        Assert.True(context.Presenter.HasUpdate);
        context.Presenter.SetSavedChannel(UpdateChannels.Beta);
        await context.Presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("9.9.9", [], true), LauncherUpdateTrigger.Startup, old);
        Assert.False(context.Presenter.HasUpdate);
    }

    [Fact]
    public async Task Present_StartupUpdateAction_OpensDialogFromTheSameResult()
    {
        // 动作必须复用版本标记 对应的结果：再次检查会让「有更新」与随后的失败或「已最新」互相矛盾。
        var context = CreateContext(LauncherUpdateInAppAvailability.PlatformUnsupported);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded(
                "9.9.9",
                CreateFiles(),
                isUpdateAvailable: true,
                releaseNotes: "release notes"),
            LauncherUpdateTrigger.Startup);

        await context.Presenter.ViewUpdateCommand.ExecuteAsync(null);
        Assert.True(context.Dialogs.LauncherUpdate.IsVisible);
        Assert.Equal("9.9.9", context.Dialogs.LauncherUpdate.Version);
        Assert.Equal("release notes", context.Dialogs.LauncherUpdate.ReleaseNotes);
        Assert.False(context.Dialogs.LauncherUpdate.SupportsInAppApply);
        Assert.Equal(
            LauncherUpdateInAppAvailability.PlatformUnsupported,
            context.Dialogs.LauncherUpdate.UnavailableReason);
        Assert.Equal(1, context.SelfUpdateService.ResolveCallCount);
        context.Dialogs.LauncherUpdate.CancelCommand.Execute(null);
        Assert.True(context.Presenter.HasUpdate);
    }

    [Fact]
    public async Task ManualRetry_ReplacesTransientStatusButKeepsTheBadgeUntilAValidResponse()
    {
        var presenter = CreateContext(LauncherUpdateInAppAvailability.Available).Presenter;
        var first = presenter.BeginCheck(UpdateChannels.Stable);
        await presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("9.9.9", [], true), LauncherUpdateTrigger.Startup, first);
        var failed = presenter.BeginCheck(UpdateChannels.Stable);
        presenter.ReportFailure(new HttpRequestException("private"), failed);
        Assert.NotNull(presenter.CheckError);
        Assert.Contains("9.9.9", presenter.BadgeText);

        var retry = presenter.BeginCheck(UpdateChannels.Stable);
        presenter.ReportFailure(new TimeoutException(), failed);
        Assert.Null(presenter.CheckError);
        Assert.Contains("9.9.9", presenter.BadgeText);
        await presenter.PresentAsync(LauncherUpdateCheckResult.Succeeded("9.9.9", [], false), LauncherUpdateTrigger.Manual, retry);
        Assert.False(presenter.HasUpdate);
        Assert.NotNull(presenter.StatusText);
        presenter.BeginCheck(UpdateChannels.Stable);
        Assert.Null(presenter.StatusText);
    }

    [Fact]
    public async Task Present_ManualFailure_ShowsInlineError()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Failed(message: "simulated check failure"),
            LauncherUpdateTrigger.Manual);

        Assert.NotNull(context.Presenter.CheckError);
        Assert.DoesNotContain("simulated check failure", context.Presenter.CheckError, StringComparison.Ordinal);
    }

    private PresenterContext CreateContext(LauncherUpdateInAppAvailability availability)
    {
        var localizer = new LocalizationService();
        var dialogs = new DialogsViewModel(
            LauncherProfiles.Cafe,
            localizer,
            new NoticeStateService(TestDataRoot.ForDirectory(tempDirectory.Sub(Guid.NewGuid().ToString("N")))),
            new SetupWizardViewModel(
                localizer,
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
                new LocalDiagnostics(),
                new StubFilePickerService()),
            new LocalDiagnostics(),
            action =>
            {
                action();
                return Task.CompletedTask;
            });
        var selfUpdateService = new StubSelfUpdateService(availability);
        var presenter = new LauncherUpdatePresenter(
            localizer,
            dialogs,
            selfUpdateService,
            new StubLauncherUpdateService());

        return new PresenterContext(presenter, dialogs, selfUpdateService);
    }

    private static IReadOnlyList<ReleaseFile> CreateFiles() =>
    [
        new ReleaseFile
        {
            Name = "Cafe.Launcher_v9.9.9.zip",
            Url = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v9.9.9/Cafe.Launcher_v9.9.9.zip",
            Size = 100
        }
    ];

    private sealed record PresenterContext(
        LauncherUpdatePresenter Presenter,
        DialogsViewModel Dialogs,
        StubSelfUpdateService SelfUpdateService);

    private sealed class StubLauncherUpdateService : ILauncherUpdateService
    {
        public Task<LauncherUpdateCheckResult> CheckForUpdateAsync(
            string updateChannel,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> LoadReleaseNotesAsync(
            string version,
            CancellationToken cancellationToken = default) => Task.FromResult("");
    }

    private sealed class StubSelfUpdateService(LauncherUpdateInAppAvailability availability)
        : ILauncherSelfUpdateService
    {
        public int ResolveCallCount { get; private set; }

        public LauncherUpdateInAppAvailability ResolveInAppAvailability(IReadOnlyList<ReleaseFile> files)
        {
            ResolveCallCount++;
            return availability;
        }

        public Task<LauncherSelfUpdatePreparation> PrepareAsync(
            IReadOnlyList<ReleaseFile> files,
            string version,
            IProgress<LauncherUpdateProgress>? progress,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
