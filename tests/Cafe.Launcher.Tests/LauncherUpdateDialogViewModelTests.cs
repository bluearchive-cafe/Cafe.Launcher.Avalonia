using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LauncherUpdateDialogViewModelTests
{
    private static LauncherUpdateDialogViewModel CreateShown(
        LauncherUpdateInAppAvailability availability = LauncherUpdateInAppAvailability.Available,
        string releaseNotes = "",
        ReleaseFile[]? files = null)
    {
        var vm = new LauncherUpdateDialogViewModel(LauncherProfiles.Cafe, new LocalizationService());
        vm.Show("1.2.0", files ?? CreateFiles(), availability, releaseNotes);
        return vm;
    }

    [Fact]
    public void Show_WithoutSelfUpdate_EnablesBrowserHandOffImmediately()
    {
        using var vm = CreateShown(LauncherUpdateInAppAvailability.PlatformUnsupported);

        Assert.True(vm.IsVisible);
        Assert.Equal("1.2.0", vm.Version);
        Assert.False(vm.SupportsInAppApply);
        Assert.True(vm.CanConfirm);
        Assert.Equal(new LocalizationService().T(LocalizationKeys.LauncherUpdateOpenReleasePage), vm.PrimaryActionText);
    }

    [Fact]
    public void Show_WithReleaseNotes_ExposesMarkdownPreview()
    {
        const string markdown = "## Highlights\n\n![Banner](https://example.com/banner.png)\n\n[Details](https://example.com/release)";
        using var vm = CreateShown(releaseNotes: markdown);

        Assert.True(vm.HasReleaseNotes);
        Assert.Equal(markdown, vm.ReleaseNotes);
    }

    [Theory]
    [InlineData("## Loaded notes", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public async Task LoadReleaseNotesAsync_WhenCompleted_ReplacesLoadingWithContentOrFailure(string notes, bool failed)
    {
        using var vm = CreateShown();
        var service = new ControlledUpdateService();

        var loading = vm.LoadReleaseNotesAsync(service);
        Assert.True(vm.IsVisible);
        Assert.True(vm.IsReleaseNotesLoading);
        Assert.False(vm.HasReleaseNotesFailed);
        Assert.True(vm.CanConfirm);

        service.Result.SetResult(notes);
        await loading;

        Assert.False(vm.IsReleaseNotesLoading);
        Assert.Equal(failed, vm.HasReleaseNotesFailed);
        Assert.Equal(!failed, vm.HasReleaseNotes);
        Assert.True(vm.CanConfirm);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadReleaseNotesAsync_WhenClosedOrReplaced_CancelsAndIgnoresLateResult(bool replace)
    {
        using var vm = CreateShown(files: []);
        var service = new ControlledUpdateService();
        var loading = vm.LoadReleaseNotesAsync(service);

        if (replace) { vm.Show("1.3.0", [], LauncherUpdateInAppAvailability.Available, "new notes"); }
        else { vm.CancelCommand.Execute(null); }

        Assert.True(service.Token.IsCancellationRequested);
        service.Result.SetResult("old notes");
        await loading;

        Assert.Equal(replace ? "new notes" : "", vm.ReleaseNotes);
        Assert.Equal(replace, vm.IsVisible);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenRequestThrows_LeavesUpdateAvailableAndStopsLoading()
    {
        using var vm = CreateShown();
        var service = new ControlledUpdateService();
        var loading = vm.LoadReleaseNotesAsync(service);
        service.Result.SetException(new HttpRequestException("offline"));
        await loading;
        Assert.True(vm.HasReleaseNotesFailed);
        Assert.False(vm.IsReleaseNotesLoading);
        Assert.True(vm.CanConfirm);
        Assert.Null(vm.ApplyError);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WithInlineNotes_DoesNotRequestAgain()
    {
        using var vm = CreateShown(releaseNotes: "inline notes", files: []);
        var service = new ControlledUpdateService();

        await vm.LoadReleaseNotesAsync(service);

        Assert.False(service.WasRequested);
        Assert.False(vm.IsReleaseNotesLoading);
        Assert.False(vm.HasReleaseNotesFailed);
    }

    [Fact]
    public void OpenReleasePage_WhenNotesFailed_KeepsUpdateActionsAvailable()
    {
        using var vm = CreateShown(files: []);
        string? opened = null;
        vm.OpenReleasePageRequested += url => opened = url;

        vm.OpenReleasePageCommand.Execute(null);

        Assert.Equal(LauncherProfiles.Cafe.GitHubReleasesPageUrl, opened);
        Assert.True(vm.IsVisible);
        Assert.True(vm.CanConfirm);
    }

    [Fact]
    public void Confirm_WithoutSelfUpdate_OpensReleasePageAndCloses()
    {
        using var vm = CreateShown(LauncherUpdateInAppAvailability.PackageUnverifiable);
        string? requestedUrl = null;
        vm.OpenReleasePageRequested += url => requestedUrl = url;

        vm.ConfirmCommand.Execute(null);

        Assert.False(vm.IsVisible);
        Assert.Equal(LauncherProfiles.Cafe.GitHubReleasesPageUrl, requestedUrl);
    }

    [Fact]
    public void Show_WhenAvailable_EnablesInAppFlowWithoutHandOffNotice()
    {
        using var vm = CreateShown();

        Assert.True(vm.SupportsInAppApply);
        Assert.True(vm.CanConfirm);
        Assert.False(vm.IsApplying);
        Assert.False(vm.IsInAppUnavailable);
        Assert.Empty(vm.InAppUnavailableNoticeText);
    }

    [Theory]
    [InlineData(LauncherUpdateInAppAvailability.PlatformUnsupported, LocalizationKeys.LauncherUpdateInAppUnavailablePlatform)]
    [InlineData(LauncherUpdateInAppAvailability.HelperMissing, LocalizationKeys.LauncherUpdateInAppUnavailableHelper)]
    [InlineData(LauncherUpdateInAppAvailability.PackageUnverifiable, LocalizationKeys.LauncherUpdateInAppUnavailablePackage)]
    public void Show_WhenInAppApplyIsUnavailable_NamesTheCauseTheVerdictReported(
        LauncherUpdateInAppAvailability availability, LocalizationKeys expectedKey)
    {
        using var vm = CreateShown(availability);

        Assert.True(vm.IsInAppUnavailable);
        Assert.Equal(new LocalizationService().T(expectedKey), vm.InAppUnavailableNoticeText);
        Assert.NotEmpty(vm.InAppUnavailableNoticeText);
    }

    [Fact]
    public void Show_ForEveryUnavailableCause_StaysThreeDistinctExplanations()
    {
        using var vm = new LauncherUpdateDialogViewModel(LauncherProfiles.Cafe, new LocalizationService());
        LauncherUpdateInAppAvailability[] causes =
        [
            LauncherUpdateInAppAvailability.PlatformUnsupported,
            LauncherUpdateInAppAvailability.HelperMissing,
            LauncherUpdateInAppAvailability.PackageUnverifiable
        ];
        var notices = causes.Select(cause => { vm.Show("1.2.0", CreateFiles(), cause); return vm.InAppUnavailableNoticeText; });

        Assert.Equal(3, notices.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void RefreshLocalizedText_WhileTheHandOffNoticeIsVisible_RecomputesItsText()
    {
        using var vm = CreateShown(LauncherUpdateInAppAvailability.HelperMissing);
        var notified = false;
        vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(LauncherUpdateDialogViewModel.InAppUnavailableNoticeText)) notified = true; };

        vm.RefreshLocalizedText();

        Assert.True(notified, "切换语言后说明行未通告重算。");
    }

    [Fact]
    public void Confirm_WhenSelfUpdateSupported_RaisesStart()
    {
        using var vm = CreateShown();
        var raised = 0;
        vm.SelfUpdateStartRequested += (_, _) => raised++;

        vm.ConfirmCommand.Execute(null);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ApplyStates_ToggleConfirmAndStatusText()
    {
        using var vm = CreateShown();
        vm.BeginApply();
        Assert.True(vm.IsApplying);
        Assert.True(vm.IsDownloading);
        Assert.False(vm.CanConfirm);

        vm.ReportProgress(0.5, 5 * 1024 * 1024);
        Assert.Equal(50d, vm.Progress);
        Assert.Equal("5MB/s", vm.DownloadSpeedText);

        vm.MarkReady();
        Assert.False(vm.IsDownloading);
        Assert.True(vm.IsReadyToRestart);
        Assert.True(vm.CanConfirm);
        Assert.Equal(100d, vm.Progress);
        Assert.Empty(vm.DownloadSpeedText);
        Assert.False(string.IsNullOrWhiteSpace(vm.StatusText));
    }

    [Fact]
    public void MarkReady_ForPackageManager_TellsUsersWhereToEnterTheirPassword()
    {
        using var vm = CreateShown();
        vm.BeginApply();

        vm.MarkReady(opensPackageManagerTerminal: true);

        Assert.True(vm.CanConfirm);
        Assert.Equal(new LocalizationService().T(LocalizationKeys.LauncherUpdateReadyForPackageManager), vm.StatusText);
    }

    [Fact]
    public void Confirm_WhenReady_RaisesApply()
    {
        using var vm = CreateShown();
        var applied = 0;
        vm.ApplyRequested += () => applied++;
        vm.BeginApply();
        vm.MarkReady();

        vm.ConfirmCommand.Execute(null);

        Assert.Equal(1, applied);
    }

    [Fact]
    public void MarkFailed_ClearsCapabilityVerdictAndFallsBackToReleasePage()
    {
        using var vm = CreateShown();
        string? requestedUrl = null;
        vm.OpenReleasePageRequested += url => requestedUrl = url;
        vm.BeginApply();

        vm.MarkFailed();

        Assert.False(vm.IsApplying);
        Assert.False(vm.SupportsInAppApply);
        Assert.False(vm.IsInAppUnavailable);
        Assert.Empty(vm.InAppUnavailableNoticeText);
        Assert.Equal(new LocalizationService().T(LocalizationKeys.LauncherUpdateOpenReleasePage), vm.PrimaryActionText);

        vm.ConfirmCommand.Execute(null);
        Assert.Equal(LauncherProfiles.Cafe.GitHubReleasesPageUrl, requestedUrl);
        Assert.False(vm.IsVisible);
    }

    [Fact]
    public void Cancel_WhileApplying_RaisesCancelAndResets()
    {
        using var vm = CreateShown();
        var cancelled = 0;
        vm.CancelRequested += () => cancelled++;
        vm.BeginApply();

        vm.CancelCommand.Execute(null);

        Assert.Equal(1, cancelled);
        Assert.False(vm.IsVisible);
        Assert.False(vm.IsApplying);
    }

    [Fact]
    public void Show_WhenReopened_InAppConfirmCarriesLatestFiles()
    {
        using var vm = CreateShown();
        vm.CancelCommand.Execute(null);
        Assert.False(vm.IsVisible);

        ReleaseFile[] secondFiles = [MakeFile("Cafe.Launcher_v1.3.0.zip", 7000000)];
        IReadOnlyList<ReleaseFile>? requestedFiles = null;
        vm.SelfUpdateStartRequested += (_, files) => requestedFiles = files;
        vm.Show("1.3.0", secondFiles, LauncherUpdateInAppAvailability.Available);

        vm.ConfirmCommand.Execute(null);

        Assert.Equal(secondFiles, requestedFiles);
    }

    private sealed class ControlledUpdateService : ILauncherUpdateService
    {
        public TaskCompletionSource<string> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public bool WasRequested { get; private set; }

        public Task<LauncherUpdateCheckResult> CheckForUpdateAsync(string updateChannel, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> LoadReleaseNotesAsync(string version, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            WasRequested = true;
            return Result.Task;
        }
    }

    private static ReleaseFile MakeFile(string name, long size) =>
        new() { Name = name, Url = $"https://example.com/{name}", Size = size };

    private static ReleaseFile[] CreateFiles() =>
        [MakeFile("Cafe.Launcher_v1.2.0.zip", 5000000), MakeFile("Cafe.Launcher_Setup_v1.2.0.exe", 6000000)];
}
