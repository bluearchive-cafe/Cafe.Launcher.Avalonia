using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Features.SetupWizard;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 更新结果的 trigger 策略表：启动检查只呈现「有更新」，失败与已最新保持静默；手动检查三态都呈现。
/// 启动 Snackbar 的动作复用本次结果开对话框，不发起第二次检查。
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

        Assert.Empty(context.Snackbars);
    }

    [Fact]
    public async Task Present_StartupUpToDate_StaysSilent()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded("1.0.0", [], isUpdateAvailable: false),
            LauncherUpdateTrigger.Startup);

        Assert.Empty(context.Snackbars);
    }

    [Fact]
    public async Task Present_StartupUpdateAvailable_ShowsInfoSnackbarWithAction()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded("9.9.9", CreateFiles(), isUpdateAvailable: true),
            LauncherUpdateTrigger.Startup);

        var snackbar = Assert.Single(context.Snackbars);
        Assert.Equal(MessageSeverity.Info, snackbar.Severity);
        Assert.Contains("9.9.9", snackbar.Message, StringComparison.Ordinal);
        Assert.NotNull(snackbar.Action);
    }

    [Fact]
    public async Task Present_StartupUpdateAction_OpensDialogFromTheSameResult()
    {
        // 动作必须复用 Snackbar 对应的结果：再次检查会让「有更新」与随后的失败或「已最新」互相矛盾。
        var context = CreateContext(LauncherUpdateInAppAvailability.PlatformUnsupported);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Succeeded(
                "9.9.9",
                CreateFiles(),
                isUpdateAvailable: true,
                releaseNotes: "release notes"),
            LauncherUpdateTrigger.Startup);

        var snackbar = Assert.Single(context.Snackbars);
        snackbar.Action!.Invoke();

        Assert.True(context.Dialogs.LauncherUpdate.IsVisible);
        Assert.Equal("9.9.9", context.Dialogs.LauncherUpdate.Version);
        Assert.Equal("release notes", context.Dialogs.LauncherUpdate.ReleaseNotes);
        Assert.False(context.Dialogs.LauncherUpdate.SupportsInAppApply);
        Assert.Equal(
            LauncherUpdateInAppAvailability.PlatformUnsupported,
            context.Dialogs.LauncherUpdate.UnavailableReason);
        Assert.Equal(1, context.SelfUpdateService.ResolveCallCount);
    }

    [Fact]
    public async Task Present_ManualFailure_ShowsErrorSnackbar()
    {
        var context = CreateContext(LauncherUpdateInAppAvailability.Available);

        await context.Presenter.PresentAsync(
            LauncherUpdateCheckResult.Failed(message: "simulated check failure"),
            LauncherUpdateTrigger.Manual);

        var snackbar = Assert.Single(context.Snackbars);
        Assert.Equal(MessageSeverity.Error, snackbar.Severity);
        Assert.Contains("simulated check failure", snackbar.Message, StringComparison.Ordinal);
    }

    private PresenterContext CreateContext(LauncherUpdateInAppAvailability availability)
    {
        var localizer = new LocalizationService();
        var snackbarService = new SnackbarService();
        var snackbars = new List<SnackbarMessage>();
        snackbarService.MessageEnqueued += snackbars.Add;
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
            snackbarService,
            dialogs,
            selfUpdateService,
            new StubLauncherUpdateService());

        return new PresenterContext(presenter, snackbars, dialogs, selfUpdateService);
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
        IReadOnlyList<SnackbarMessage> Snackbars,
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
