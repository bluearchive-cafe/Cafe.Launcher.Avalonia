using System.ComponentModel;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class SetupWizardViewModelTests
{
    private static readonly TimeSpan GateSettleBudget = TimeSpan.FromSeconds(5);

    private static SetupWizardViewModel CreateViewModel(
        Func<AgreementDocuments.Content>? agreementLoader = null,
        LocalizationService? localizer = null,
        GameInstallationPath? installationPath = null,
        ILocalInstallationStateStore? store = null)
    {
        if (localizer is null)
        {
            localizer = new LocalizationService();
            localizer.SetLanguage(LauncherLanguages.English);
        }
        return new(
            localizer,
            installationPath ?? new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
            store ?? new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
            new LocalDiagnostics(),
            new StubFilePickerService(),
            agreementLoader: agreementLoader);
    }

    private static string TempNewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    private static void AdvanceToGamePath(SetupWizardViewModel vm)
    {
        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        for (var i = 0; i < 3; i++) vm.NextCommand.Execute(null);
    }

    private static void AdvanceToAgreement(SetupWizardViewModel vm)
    {
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
    }

    [Fact]
    public void InitialState_AndBasicStepNavigation()
    {
        var vm = CreateViewModel();
        Assert.Equal(0, vm.Step);
        Assert.Equal("Step 1 of 7", vm.StepProgress);
        Assert.True(vm.IsFirstStep);
        Assert.False(vm.IsLastStep);
        Assert.False(vm.CanGoPrevious);
        Assert.True(vm.CanGoNext);

        vm.PreviousCommand.Execute(null);
        Assert.Equal(0, vm.Step);

        vm.NextCommand.Execute(null);
        Assert.Equal(1, vm.Step);
        Assert.False(vm.IsAgreementStep);
        Assert.True(vm.CanGoPrevious);
        Assert.False(vm.IsFirstStep);
        Assert.True(vm.CanGoNext);

        vm.PreviousCommand.Execute(null);
        Assert.Equal(0, vm.Step);
        Assert.True(vm.IsFirstStep);
        Assert.False(vm.CanGoPrevious);

        vm.GoToStepCommand.Execute(2);
        Assert.Equal(0, vm.Step);
    }

    [Fact]
    public void AgreementStep_GatesNavigationAndHandlesDocumentLoadStatus()
    {
        var vm = CreateViewModel(() => new AgreementDocuments.Content("terms", LoadError: null));
        AdvanceToAgreement(vm);
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        Assert.False(vm.CanGoNext);

        vm.MarkAgreementRead();
        Assert.True(vm.HasReadAgreement);
        Assert.True(vm.IsAgreementAvailable);
        Assert.False(vm.IsAgreementAccepted);
        Assert.False(vm.CanGoNext);

        vm.IsAgreementAccepted = true;
        Assert.True(vm.CanGoNext);

        var broken = CreateViewModel(() => new AgreementDocuments.Content(string.Empty, "missing terms asset"));
        AdvanceToAgreement(broken);
        broken.MarkAgreementRead();
        Assert.False(broken.HasReadAgreement);
        Assert.False(broken.IsAgreementAvailable);
        Assert.False(broken.CanGoNext);
        Assert.Contains("missing terms asset", broken.AgreementMarkdown, StringComparison.Ordinal);
        Assert.Equal(2, broken.Step);
    }

    [Fact]
    public async Task CompleteCommand_WithoutAcceptingAgreement_DoesNotApply()
    {
        var vm = CreateViewModel();
        var applied = false;
        vm.SettingsApplied += _ => { applied = true; return Task.CompletedTask; };
        await vm.CompleteCommand.ExecuteAsync(null);
        Assert.False(applied);
    }

    [Fact]
    public void NextCommand_FirstEntryToGamePathStepWithEmptyGamePath_FillsDefaultGamePath()
    {
        var installationPath = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan);
        var vm = CreateViewModel(installationPath: installationPath);
        AdvanceToGamePath(vm);
        Assert.Equal(3, vm.Step);
        Assert.Equal(installationPath.GetDefaultGamePath(), vm.GamePath);
    }

    [Fact]
    public void GamePathStep_WhenGamePathWasAlreadySetOrCleared_DoesNotOverwriteItOnReentry()
    {
        var vm = CreateViewModel();
        using var existingPath = TestDirectory.Create();
        vm.GamePath = existingPath;
        AdvanceToGamePath(vm);

        Assert.Equal(existingPath, vm.GamePath);
        vm.GamePath = "";
        vm.PreviousCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        vm.NextCommand.Execute(null);
        Assert.Equal("", vm.GamePath);
    }

    [Fact]
    public async Task StepSequence_AdvancesThroughAllStepsAndStopsAtReview()
    {
        var vm = CreateViewModel();
        Assert.Equal(0, vm.Step);
        Assert.True(vm.IsFirstStep);
        Assert.False(vm.IsLastStep);
        Assert.False(vm.IsAgreementStep);

        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        vm.NextCommand.Execute(null);
        Assert.Equal(1, vm.Step);
        Assert.False(vm.IsAgreementStep);

        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        Assert.True(vm.IsAgreementStep);

        vm.NextCommand.Execute(null);
        Assert.Equal(3, vm.Step);

        vm.GamePath = TempNewPath();
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.AvailableForInstallation);
        for (var expected = 4; expected <= 6; expected++)
        {
            vm.NextCommand.Execute(null);
            Assert.Equal(expected, vm.Step);
        }
        Assert.True(vm.IsLastStep);
        vm.NextCommand.Execute(null);
        Assert.Equal(6, vm.Step);

        vm.GoToStepCommand.Execute(0);
        Assert.Equal(0, vm.Step);
        Assert.True(vm.IsFirstStep);
    }

    [Fact]
    public async Task GamePathStep_WithEmptyPath_BlocksNext()
    {
        var vm = CreateViewModel();
        AdvanceToGamePath(vm);
        vm.GamePath = "";
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.NotSelected);
        vm.NextCommand.Execute(null);

        Assert.Equal(3, vm.Step);
        Assert.Equal("Step 4 of 7", vm.StepProgress);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public async Task CanGoNext_GamePathStepWithNotInstalledPath_ReturnsTrue()
    {
        using var path = TestDirectory.Create();
        var vm = CreateViewModel();
        vm.GamePath = path;
        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.AvailableForInstallation);
        Assert.True(vm.IsGamePathReady);
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public async Task CanGoNext_GamePathStepWithNotWritablePath_ReturnsFalse()
    {
        using var root = TestDirectory.Create();
        var blocker = Path.Combine(root, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var vm = CreateViewModel();
        vm.GamePath = Path.Combine(blocker, LauncherProfiles.BlueArchiveJapan.RootFolderName, LauncherProfiles.BlueArchiveJapan.GameFolderName);
        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.NotWritable);
        Assert.True(vm.IsGamePathNotWritable);
        Assert.False(vm.IsGamePathReady);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public async Task LastStep_ShowsSummaryDisplayNames()
    {
        var vm = CreateViewModel();
        vm.Language = LauncherLanguages.Japanese;
        vm.PatchUrlGroup = PatchUrlGroups.Cafe;
        vm.ProxyMode = ProxyModes.System;
        using var directory = TestDirectory.Create();
        vm.GamePath = directory.Sub("Game");
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.AvailableForInstallation);
        await AdvanceToLastStep(vm);

        Assert.NotNull(vm.LanguageDisplayName);
        Assert.NotNull(vm.DownloadSourceDisplayName);
        Assert.NotNull(vm.ProxyDisplayName);
        var items = vm.SummaryItems;
        Assert.Equal(4, items.Count);
        Assert.Equal([1, 4, 3, 5], items.Select(i => i.EditStep).ToArray());
        Assert.Equal(["Translate", "CloudDownload", "FolderSearch", "SwapHorizontal"], items.Select(i => i.Icon.ToString()).ToArray());
        Assert.Equal([false, true, true, true], items.Select(i => i.HasDivider).ToArray());
        Assert.All(items, i => { Assert.False(string.IsNullOrWhiteSpace(i.Label)); Assert.False(string.IsNullOrWhiteSpace(i.EditLabel)); Assert.Same(vm.GoToStepCommand, i.EditCommand); });
        Assert.Equal([vm.LanguageDisplayName, vm.DownloadSourceDisplayName, vm.GamePathDisplay, vm.ProxyDisplayName], items.Select(i => i.Value).ToArray());
    }

    [Fact]
    public void GamePathDisplay_HandlesShortAndLongPathsWithNotification()
    {
        var vm = CreateViewModel();
        vm.GamePath = @"D:\Test\Path";
        Assert.Equal(@"D:\Test\Path", vm.GamePathDisplay);

        var changes = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.GamePathDisplay)) changes++; };
        vm.GamePath = @"E:\" + new string('a', 80) + @"\YostarGames\BlueArchive_JP";
        Assert.Equal(1, changes);
        Assert.Contains(PathMiddleEllipsis.Ellipsis, vm.GamePathDisplay);
    }

    [Fact]
    public async Task CompleteCommand_RaisesSettingsApplied()
    {
        var vm = CreateViewModel();
        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        LauncherSettings? captured = null;
        vm.SettingsApplied += s => { captured = s; return Task.CompletedTask; };
        var defaults = LauncherSettings.CreateDefaults();
        vm.Language = LauncherLanguages.Japanese;
        vm.PatchUrlGroup = PatchUrlGroups.Cafe;
        vm.ProxyMode = ProxyModes.System;
        vm.GamePath = @"D:\Games\Path";

        await vm.CompleteCommand.ExecuteAsync(null);

        Assert.NotNull(captured);
        Assert.Equal(LauncherLanguages.Japanese, captured!.Language);
        Assert.Equal(PatchUrlGroups.Cafe, captured.PatchUrlGroup);
        Assert.Equal(ProxyModes.System, captured.ProxyMode);
        Assert.Contains("BlueArchive_JP", captured.GamePath, StringComparison.Ordinal);
        Assert.Equal(defaults.UpdateChannel, captured.UpdateChannel);
        Assert.Equal(defaults.LogLevel, captured.LogLevel);
        Assert.Equal(defaults.ShowRemoteContentCard, captured.ShowRemoteContentCard);
        Assert.Equal(LauncherAgreement.CurrentVersion, captured.AcceptedAgreementVersion);
    }

    [Fact]
    public async Task SkipCommand_RespectsAgreementAcceptance()
    {
        var vm = CreateViewModel();
        LauncherSettings? captured = null;
        var exitRequested = false;
        vm.SettingsApplied += s => { captured = s; return Task.CompletedTask; };
        vm.AgreementExitRequested += () => exitRequested = true;

        await vm.SkipCommand.ExecuteAsync(null);
        Assert.True(exitRequested);
        Assert.Null(captured);

        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        vm.Language = LauncherLanguages.Japanese;
        await vm.SkipCommand.ExecuteAsync(null);
        Assert.NotNull(captured);
        Assert.Equal(LauncherLanguages.Auto, captured!.Language);
        Assert.Equal(LauncherAgreement.CurrentVersion, captured.AcceptedAgreementVersion);
    }

    [Fact]
    public async Task ConsentUpdateMode_PreservesBaselineOnCompleteAndExitsOnSkip()
    {
        var vm = CreateViewModel();
        var baseline = LauncherSettings.CreateDefaults();
        baseline.Language = LauncherLanguages.Japanese;
        baseline.GamePath = @"D:\Saved\BlueArchive_JP";
        baseline.PatchUrlGroup = PatchUrlGroups.Cafe;
        baseline.ProxyMode = ProxyModes.System;
        baseline.AcceptedAgreementVersion = "2020-01-01";
        LauncherSettings? captured = null;
        var exitRequested = false;
        vm.SettingsApplied += s => { captured = s; return Task.CompletedTask; };
        vm.AgreementExitRequested += () => exitRequested = true;

        vm.PrepareForAgreementUpdate(baseline);
        Assert.True(vm.IsConsentUpdateMode);
        Assert.True(vm.IsLastStep);
        Assert.Equal(2, vm.Step);
        Assert.False(vm.CanGoPrevious);
        Assert.False(vm.CanSkip);
        Assert.Equal("Step 1 of 1", vm.StepProgress);

        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        await vm.CompleteCommand.ExecuteAsync(null);
        Assert.NotNull(captured);
        Assert.Equal((LauncherLanguages.Japanese, @"D:\Saved\BlueArchive_JP", PatchUrlGroups.Cafe, ProxyModes.System, LauncherAgreement.CurrentVersion),
            (captured!.Language, captured.GamePath, captured.PatchUrlGroup, captured.ProxyMode, captured.AcceptedAgreementVersion));

        await vm.SkipCommand.ExecuteAsync(null);
        Assert.True(exitRequested);
    }

    [Fact]
    public void Defaults_AgreementVersion_BrowseAndRecommendations()
    {
        Assert.False(LauncherAgreement.IsCurrent(null));
        Assert.False(LauncherAgreement.IsCurrent("2020-01-01"));
        Assert.True(LauncherAgreement.IsCurrent(LauncherAgreement.CurrentVersion));

        var vm = CreateViewModel();
        var defaults = LauncherSettings.CreateDefaults();
        Assert.Equal((defaults.Language, defaults.PatchUrlGroup, defaults.ProxyMode), (vm.Language, vm.PatchUrlGroup, vm.ProxyMode));

        var original = vm.GamePath;
        vm.BrowseGamePathCommand.Execute(null);
        Assert.Equal(original, vm.GamePath);

        vm.Language = LauncherLanguages.SimplifiedChinese;
        var cafe = Assert.Single(vm.DownloadSources, i => i.Code == PatchUrlGroups.Cafe);
        Assert.True(cafe.IsRecommended);
        Assert.NotEmpty(cafe.RecommendationReason);
    }

    [Fact]
    public async Task GamePathStatus_WhenStateFilesAreValid_IsValidInstallationAndCanGoNext()
    {
        using var gamePath = TestDirectory.Create();
        var normalized = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(gamePath);
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan);
        Directory.CreateDirectory(normalized);
        await store.CommitAsync(normalized, CreateCommit());
        var vm = CreateViewModel(store: store);
        vm.GamePath = gamePath;

        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.ValidInstallation);
        Assert.True(vm.IsGamePathReady);
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public async Task GamePathStatus_WhenOnlyManifestExists_IsCorruptedWithLocalizedPresentation()
    {
        using var gamePath = TestDirectory.Create();
        var normalized = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(gamePath);
        Directory.CreateDirectory(normalized);
        await File.WriteAllTextAsync(Path.Combine(normalized, "manifest.json"), "{}");
        var localizer = new LocalizationService();
        var vm = CreateViewModel(localizer: localizer);
        vm.GamePath = gamePath;

        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.CorruptedInstallation);

        Assert.False(vm.IsGamePathReady);
        Assert.False(vm.CanGoNext);
        Assert.Equal(localizer.T(LocalizationKeys.SetupWizardGamePathStatusTitle), vm.GamePathPresentation.Title);
        Assert.Equal(localizer.T(LocalizationKeys.SetupWizardGamePathCorrupted), vm.GamePathPresentation.Description);
    }

    [Fact]
    public async Task GamePathStatus_WhenStateFileIsLocked_IsInaccessibleAndCannotGoNext()
    {
        using var gamePath = TestDirectory.Create();
        var normalized = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(gamePath);
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan);
        Directory.CreateDirectory(normalized);
        await store.CommitAsync(normalized, CreateCommit());
        await using var locked = new FileStream(Path.Combine(normalized, "manifest.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var vm = CreateViewModel(store: store);
        vm.GamePath = gamePath;

        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.Inaccessible);
        Assert.False(vm.IsGamePathReady);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public async Task GamePathStatus_WhenPathCannotBeNormalized_IsInaccessibleAndCannotGoNext()
    {
        var vm = CreateViewModel();
        vm.GamePath = "\0";
        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.Inaccessible);
        Assert.False(vm.IsGamePathReady);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public async Task GamePathStatus_WhenChecking_CannotGoNextAndUpdatesWhenReadCompletes()
    {
        using var gamePath = TestDirectory.Create();
        var normalized = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(gamePath);
        Directory.CreateDirectory(normalized);
        var tempFilesWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan, async (_, ct) => { tempFilesWritten.TrySetResult(); await releaseCommit.Task.WaitAsync(ct); });
        var commitTask = store.CommitAsync(normalized, CreateCommit());
        await tempFilesWritten.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var vm = CreateViewModel(store: store);
        vm.GamePath = gamePath;

        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.Checking);
        Assert.False(vm.CanGoNext);

        releaseCommit.TrySetResult();
        await commitTask.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.ValidInstallation);
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public async Task GamePathStatus_WhenOldReadIsCancelled_DoesNotOverwriteNewPathStatus()
    {
        using var oldGamePath = TestDirectory.Create();
        using var newGamePath = TestDirectory.Create();
        var normalizedOld = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(oldGamePath);
        Directory.CreateDirectory(normalizedOld);
        var tempFilesWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan, async (_, ct) => { tempFilesWritten.TrySetResult(); await releaseCommit.Task.WaitAsync(ct); });
        var commitTask = store.CommitAsync(normalizedOld, CreateCommit());
        await tempFilesWritten.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var vm = CreateViewModel(store: store);
        vm.GamePath = oldGamePath;
        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.Checking);

        vm.GamePath = newGamePath;
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.AvailableForInstallation);
        releaseCommit.TrySetResult();
        await commitTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SetupWizardGamePathStatus.AvailableForInstallation, vm.GamePathStatus);
    }

    [Fact]
    public async Task RefreshLocalizedText_RaisesPropertyChangedAndIsNoLongerSelfSubscribed()
    {
        var localizer = new LocalizationService();
        var vm = CreateViewModel(localizer: localizer);
        vm.GamePath = TempNewPath();
        AdvanceToGamePath(vm);
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.AvailableForInstallation);
        var changed = new List<string>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SetupWizardViewModel.GamePathStatusText)) changed.Add(e.PropertyName!); };

        localizer.SetLanguage(LauncherLanguages.Japanese);
        Assert.Empty(changed);
        vm.RefreshLocalizedText();
        Assert.NotEmpty(changed);
    }

    [Fact]
    public async Task GamePathStatus_WhenClearedDuringUncooperativeRead_IgnoresLateResult()
    {
        var result = new TaskCompletionSource<LocalInstallationState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new BlockingInstallationStateStore { DelayedResult = result.Task };
        using var vm = CreateViewModel(store: store);
        vm.GamePath = TempNewPath();
        AdvanceToGamePath(vm);
        await store.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var pending = vm.PendingGamePathStatus;

        vm.GamePath = "";
        Assert.True(store.ProbeToken.IsCancellationRequested);
        result.SetResult(new LocalInstallationState { Kind = LocalInstallationStateKind.Valid });
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SetupWizardGamePathStatus.NotSelected, vm.GamePathStatus);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public async Task Dispose_WhileGamePathProbeInFlight_CancelsTheProbeToken()
    {
        var store = new BlockingInstallationStateStore();
        var vm = CreateViewModel(store: store);
        vm.GamePath = TempNewPath();
        AdvanceToGamePath(vm);
        await store.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        vm.Dispose();
        Assert.True(store.ProbeToken.IsCancellationRequested);
    }

    [Fact]
    public async Task CompleteCommand_WhenSettingsAppliedThrows_RoutesFailureToErrorHandling()
    {
        var errorHandling = new RecordingErrorHandlingService();
        var localizer = new LocalizationService();
        var vm = new SetupWizardViewModel(
            localizer,
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
            new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
            new LocalDiagnostics(),
            new StubFilePickerService(),
            errorHandling: errorHandling);
        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        vm.GamePath = TempNewPath();
        vm.SettingsApplied += _ => throw new IOException("disk full");

        await vm.CompleteCommand.ExecuteAsync(null);

        var handled = Assert.Single(errorHandling.Handled);
        Assert.Equal("Setup wizard settings save failed.", handled.Context);
        Assert.IsType<IOException>(handled.Exception);
        Assert.Equal(localizer.F(LocalizationKeys.SettingsSaveFailed, "disk full"), handled.Options?.ToastMessage);
    }

    [Fact]
    public async Task NavigationCommands_AtFirstAndLastStep_StayWithinBounds()
    {
        using var vm = CreateViewModel();
        Assert.Equal(0, vm.Step);
        Assert.False(vm.CanGoPrevious);

        vm.PreviousCommand.Execute(null);
        Assert.Equal(0, vm.Step);

        vm.GamePath = TempNewPath();
        await AdvanceToLastStep(vm);
        var lastStep = vm.Step;

        vm.NextCommand.Execute(null);

        Assert.Equal(lastStep, vm.Step);
        Assert.True(vm.IsLastStep);
    }

    [Fact]
    public void GoToStepCommand_WhenTargetOutOfRangeOrForward_IgnoresRequest()
    {
        using var vm = CreateViewModel();
        vm.NextCommand.Execute(null); // Step 1
        Assert.Equal(1, vm.Step);

        vm.GoToStepCommand.Execute(-1);
        Assert.Equal(1, vm.Step);

        vm.GoToStepCommand.Execute(2);
        Assert.Equal(1, vm.Step);

        vm.GoToStepCommand.Execute(99);
        Assert.Equal(1, vm.Step);

        vm.GoToStepCommand.Execute(0);
        Assert.Equal(0, vm.Step);
    }

    [Fact]
    public void GoToStepCommand_InConsentUpdateMode_IgnoresBackwardJump()
    {
        using var vm = CreateViewModel();
        vm.PrepareForAgreementUpdate(new LauncherSettings());
        var agreementStep = vm.Step;

        vm.GoToStepCommand.Execute(0);
        vm.PreviousCommand.Execute(null);
        vm.NextCommand.Execute(null);

        Assert.Equal(agreementStep, vm.Step);
    }

    [Fact]
    public void IsAgreementAccepted_WhenUncheckedAfterAccepting_ReLocksNextAndSkip()
    {
        using var vm = CreateViewModel();
        vm.NextCommand.Execute(null); // Step 1
        vm.NextCommand.Execute(null); // Step 2 (Agreement)
        Assert.True(vm.IsAgreementStep);

        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        Assert.True(vm.CanGoNext);
        Assert.True(vm.CanSkip);

        vm.IsAgreementAccepted = false;

        Assert.False(vm.CanGoNext);
        Assert.False(vm.CanSkip);
        vm.NextCommand.Execute(null);
        Assert.True(vm.IsAgreementStep);
    }

    [Fact]
    public async Task GamePathStep_WhenPathIsWhitespaceOnly_BlocksNext()
    {
        using var vm = CreateViewModel();
        vm.GamePath = "   ";
        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        vm.NextCommand.Execute(null); // Step 1
        vm.NextCommand.Execute(null); // Step 2 (Agreement)
        vm.NextCommand.Execute(null); // Step 3 (GamePath)

        vm.GamePath = "   \t  ";
        await WaitForGamePathStatusAsync(vm, SetupWizardGamePathStatus.NotSelected);

        Assert.True(vm.IsGamePathEmpty);
        Assert.False(vm.CanGoNext);
        vm.NextCommand.Execute(null);
        Assert.Equal(3, vm.Step);
    }

    private static async Task WaitForGamePathStatusAsync(SetupWizardViewModel vm, SetupWizardGamePathStatus expected)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, e) => { if (e.PropertyName == nameof(SetupWizardViewModel.GamePathStatus) && vm.GamePathStatus == expected) completion.TrySetResult(); };
        vm.PropertyChanged += handler;
        try { if (vm.GamePathStatus != expected) await completion.Task.WaitAsync(TimeSpan.FromSeconds(2)); }
        finally { vm.PropertyChanged -= handler; }
    }

    private static async Task AdvanceToLastStep(SetupWizardViewModel vm)
    {
        vm.MarkAgreementRead();
        vm.IsAgreementAccepted = true;
        await TestWait.UntilAsync(() => vm.IsLastStep || vm.CanGoNext, GateSettleBudget, "向导门控未在 5 秒预算内就绪。");
        for (var guard = 0; !vm.IsLastStep && guard < 100; guard++)
        {
            if (vm.CanGoNext) vm.NextCommand.Execute(null);
            else await TestWait.UntilAsync(() => vm.IsLastStep || vm.CanGoNext, GateSettleBudget, "向导门控未在 5 秒预算内就绪。");
        }
        Assert.True(vm.IsLastStep, "向导未在上限步数内推进到末步。");
    }

    private static LocalInstallationStateCommit CreateCommit() => new(
        "1.2.3", "manifest.json", "BlueArchive", ["--test"], [new LocalInstallationFile("BlueArchive.exe", 4, "1234")]);

    private sealed class BlockingInstallationStateStore : ILocalInstallationStateStore
    {
        public Task<LocalInstallationState>? DelayedResult { get; init; }
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ProbeToken { get; private set; }

        public async Task<LocalInstallationState> ReadAsync(string gamePath, CancellationToken cancellationToken = default)
        {
            ProbeToken = cancellationToken;
            ReadStarted.TrySetResult();
            if (DelayedResult is not null)
            {
                return await DelayedResult;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Probe cancellation was not observed.");
        }

        public Task<LocalInstallationState> CommitAsync(string gamePath, LocalInstallationStateCommit commit, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocalInstallationState> DeleteAsync(string gamePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
