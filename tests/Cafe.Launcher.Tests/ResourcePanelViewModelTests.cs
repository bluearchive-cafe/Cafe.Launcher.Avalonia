using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class ResourcePanelViewModelTests
{
    private static readonly LauncherSettings CafeDirectSettings = new()
    {
        PatchUrlGroup = PatchUrlGroups.Cafe,
        ProxyMode = ProxyModes.Direct
    };

    [Fact]
    public async Task OpenResourcePanel_WhileStatusRequestPending_ShowsLoadingStateThenLoadedItems()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t =>
        {
            t.GateStatus = true;
            t.StatusJson = """{"text":{"official":{"version":"1.0.0"},"localized":{"version":"1.0.0"}},"voice":{"official":{"version":"2.0.0"},"localized":{"version":"2.1.0"}}}""";
            t.ConfigJson = """{"text":"cn","voice":"jp","media":"jp"}""";
        }, applyCafeSettings: true);

        var openTask = ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ctx.ViewModel.IsResourcePanelBusy
            && ctx.ViewModel.ProgressText == ctx.Localizer.T(LocalizationKeys.ResourcePanelLoading)
            && ctx.ViewModel.ResourcePanelItems.All(i => i.Status == ResourcePanelItemStatus.Loading));
        Assert.True(ctx.ViewModel.IsResourcePanelVisible);
        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);

        ctx.Transport.ReleaseStatus();
        await openTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(ctx.ViewModel.IsResourcePanelBusy);
        Assert.Equal("UIDTESTA", ctx.ViewModel.ResourcePanelUid);
        Assert.Equal("••••••TA", ctx.ViewModel.ResourcePanelUidText);
        Assert.Empty(ctx.ViewModel.ResourcePanelMessage);
        Assert.False(ctx.ViewModel.IsResourcePanelMessageError);

        var text = GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Text);
        Assert.Equal((ResourcePanelItemStatus.Ready, true, "CheckCircle", true), (text.Status, text.IsEnabled, text.StatusIconKind, text.IsVersionAligned));
        var voice = GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice);
        Assert.Equal((ResourcePanelItemStatus.Waiting, false, "ClockOutline", false), (voice.Status, voice.IsEnabled, voice.StatusIconKind, voice.IsVersionAligned));

        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);
        voice.IsEnabled = true;
        Assert.True(ctx.ViewModel.IsResourcePanelSaveEnabled);
        voice.IsEnabled = false;
        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);
        Assert.True(ctx.ViewModel.IsResourcePanelVisible);
    }

    [Fact]
    public async Task OpenResourcePanel_WhenSourceIsNotCafe_RaisesConfirmAndSkipsApi()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        ctx.ViewModel.ApplySettings(new LauncherSettings { PatchUrlGroup = PatchUrlGroups.Official });
        var confirmRequested = false;
        ctx.ViewModel.ResourcePanelSourceConfirmRequested += () => confirmRequested = true;

        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        Assert.True(confirmRequested);
        Assert.False(ctx.ViewModel.IsResourcePanelVisible);
        Assert.Equal((0, 0, 0), (ctx.Transport.StatusListCount, ctx.Transport.ConfigGetCount, ctx.Transport.ConfigSetCount));
    }

    [Fact]
    public async Task OpenResourcePanel_WhenUidMissing_ShowsManualInputAndSkipsApi()
    {
        using var ctx = await CreateContextAsync(applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);

        Assert.Equal((true, true, false, "", "", false, 0, 0),
            (ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelUidMissing, ctx.ViewModel.IsResourcePanelUidPresent,
             ctx.ViewModel.ResourcePanelUid, ctx.ViewModel.ResourcePanelUidText, ctx.ViewModel.IsResourcePanelSaveEnabled,
             ctx.Transport.StatusListCount, ctx.Transport.ConfigGetCount));
        Assert.True(ctx.ViewModel.IsUidPage);
        Assert.True(ctx.ViewModel.ShowUidInput);
        Assert.False(ctx.ViewModel.HasResourceData);
    }

    [Fact]
    public async Task OpenResourcePanel_WhenApiFails_MarksItemsFailedAndDisablesSave()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t => t.ConfigGetStatusCode = HttpStatusCode.InternalServerError, applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);

        Assert.False(ctx.ViewModel.IsResourcePanelBusy);
        Assert.True(ctx.ViewModel.IsResourcePanelMessageError);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResourcePanelLoadFailed), ctx.ViewModel.ResourcePanelMessage);
        Assert.All(ctx.ViewModel.ResourcePanelItems, item =>
            Assert.Equal((ResourcePanelItemStatus.Failed, "AlertCircle", ctx.Localizer.T(LocalizationKeys.ResourcePanelFailed), "--", "--"),
                (item.Status, item.StatusIconKind, item.StatusText, item.OfficialVersion, item.LocalizedVersion)));
        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);
        Assert.Equal((1, 1), (ctx.Transport.StatusListCount, ctx.Transport.ConfigGetCount));
    }

    [Fact]
    public async Task RefreshLocalizedText_AfterLanguageChange_RecomputesStatusTextFromItemStatus()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        var localizer = ctx.Localizer;
        localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
        ctx.ViewModel.RefreshLocalizedText();

        (ResourcePanelItemStatus Status, LocalizationKeys Key)[] cases =
        [
            (ResourcePanelItemStatus.Ready, LocalizationKeys.ResourcePanelReady),
            (ResourcePanelItemStatus.Waiting, LocalizationKeys.ResourcePanelWaiting),
            (ResourcePanelItemStatus.Unknown, LocalizationKeys.ResourcePanelUnknown),
            (ResourcePanelItemStatus.Loading, LocalizationKeys.ResourcePanelLoading),
            (ResourcePanelItemStatus.Failed, LocalizationKeys.ResourcePanelFailed)
        ];
        foreach (var (status, _) in cases)
        {
            foreach (var item in ctx.ViewModel.ResourcePanelItems) item.Status = status;
            localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
            ctx.ViewModel.RefreshLocalizedText();
            var chineseText = localizer.T(cases.First(c => c.Status == status).Key);
            Assert.All(ctx.ViewModel.ResourcePanelItems, item => Assert.Equal(chineseText, item.StatusText));

            localizer.SetLanguage(LauncherLanguages.English);
            ctx.ViewModel.RefreshLocalizedText();
            var englishText = localizer.T(cases.First(c => c.Status == status).Key);
            Assert.NotEqual(chineseText, englishText);
            Assert.All(ctx.ViewModel.ResourcePanelItems, item => Assert.Equal(englishText, item.StatusText));
        }
    }

    [Fact]
    public async Task SaveManualResourcePanelUid_WhenUidIsValid_PersistsUidSwitchesToCustomAndReloads()
    {
        using var ctx = await CreateContextAsync(applyCafeSettings: true);
        var editor = ctx.SavedSettings.Editor;
        var commits = new List<(string Uid, string Source)>();
        editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsEditor.Current))
            {
                commits.Add((editor.Current.ResourcePanelUid, editor.Current.ResourcePanelUidSource));
            }
        };

        await ctx.ViewModel.OpenPanelDirectlyAsync();
        ctx.ViewModel.ManualResourcePanelUid = " MANUALAA ";
        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);

        Assert.Equal(("MANUALAA", ResourcePanelUidSources.Custom), Assert.Single(commits));
        Assert.Equal(("MANUALAA", ResourcePanelUidSources.Custom, true, false, false, true),
            (ctx.ViewModel.ResourcePanelUid, ctx.ViewModel.SelectedResourcePanelUidSource, ctx.ViewModel.IsResourcePanelUidSourceCustom,
             ctx.ViewModel.IsResourcePanelUidMissing, ctx.ViewModel.IsResourcePanelUidEditing, ctx.ViewModel.IsResourcePanelUidPresent));
        Assert.Empty(ctx.ViewModel.ResourcePanelMessage);
        var saved = await ctx.SettingsService.ReadAsync();
        Assert.Equal(("MANUALAA", ResourcePanelUidSources.Custom, 1, 1),
            (saved.ResourcePanelUid, saved.ResourcePanelUidSource, ctx.Transport.StatusListCount, ctx.Transport.ConfigGetCount));
    }

    [Fact]
    public async Task SaveResourcePanel_WhenItemsToggled_SendsCnJpModesAndRaisesSuccessSnackbar()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Text).IsEnabled = true;
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled = false;
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Media).IsEnabled = true;
        var snackbars = new List<SnackbarMessage>();
        ctx.SnackbarService.MessageEnqueued += snackbars.Add;

        await ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);

        Assert.Equal("?uid=UIDTESTA&text=cn&voice=jp&media=cn", ctx.Transport.LastConfigSetQuery);
        Assert.Empty(ctx.ViewModel.ResourcePanelMessage);
        var snackbar = Assert.Single(snackbars);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResourcePanelSaved), snackbar.Message);
        Assert.Equal(MessageSeverity.Success, snackbar.Severity);
        Assert.False(ctx.ViewModel.IsResourcePanelBusy);
        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);
    }

    [Fact]
    public async Task SaveResourcePanel_WhenApiThrows_ReportsThroughErrorHandlingAndClearsBusy()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t => t.ConfigSetStatusCode = HttpStatusCode.InternalServerError, applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        ctx.ViewModel.ResourcePanelItems[0].IsEnabled = true;
        var snackbarCount = 0;
        ctx.SnackbarService.MessageEnqueued += _ => snackbarCount++;

        await ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);

        Assert.Equal((1, 0, true, 1, false),
            (ctx.Transport.ConfigSetCount, snackbarCount, ctx.ViewModel.IsResourcePanelMessageError, ctx.ErrorHandling.HandleErrorCount, ctx.ViewModel.IsResourcePanelBusy));
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResourcePanelSaveFailed), ctx.ViewModel.ResourcePanelMessage);
        Assert.Equal("Resource panel save failed.", ctx.ErrorHandling.LastContext);
        Assert.True(ctx.ViewModel.ResourcePanelItems[0].IsEnabled);
        Assert.True(ctx.ViewModel.IsResourcePanelSaveEnabled);
        ctx.Transport.ConfigSetStatusCode = null;
        await ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);
        Assert.False(ctx.ViewModel.HasUnsavedChanges);
        Assert.Empty(ctx.ViewModel.ResourcePanelMessage);
    }

    [Fact]
    public async Task UidSource_UsesSavedManualValueAndDoesNotPersistOrReloadUntilApplied()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", applyCafeSettings: true);
        await ctx.SavedSettings.SeedAsync(new LauncherSettings { ResourcePanelUid = "MANUALAA" });
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Transport.ConfigGetCount);

        ctx.ViewModel.BeginEditResourcePanelUidCommand.Execute(null);
        ctx.ViewModel.SelectedResourcePanelUidSource = ResourcePanelUidSources.Custom;
        Assert.Equal("MANUALAA", ctx.ViewModel.ManualResourcePanelUid);
        Assert.Equal("UIDTESTA", ctx.ViewModel.ResourcePanelUid);
        Assert.Equal(ResourcePanelUidSources.Auto, (await ctx.SettingsService.ReadAsync()).ResourcePanelUidSource);
        Assert.Equal(1, ctx.Transport.ConfigGetCount);
        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);

        Assert.Equal(ResourcePanelUidSources.Custom, (await ctx.SettingsService.ReadAsync()).ResourcePanelUidSource);
        Assert.True(ctx.ViewModel.IsResourcePanelUidSourceCustom);
        Assert.Equal("MANUALAA", ctx.ViewModel.ResourcePanelUid);
        Assert.Equal(2, ctx.Transport.ConfigGetCount);
        ctx.ViewModel.BeginEditResourcePanelUidCommand.Execute(null);
        ctx.ViewModel.SelectedResourcePanelUidSource = ResourcePanelUidSources.Auto;
        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);
        Assert.Equal("UIDTESTA", ctx.ViewModel.ResourcePanelUid);
        Assert.False(ctx.ViewModel.IsResourcePanelUidMissing);
    }

    [Fact]
    public async Task RefreshResourcePanel_AfterSuccessfulLoad_PreservesVersionsWhileLoadingAndAfterFailure()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t =>
        {
            t.StatusJson = """{"text":{"official":{"version":"1.0.0"},"localized":{"version":"1.0.0"}}}""";
            t.ConfigJson = """{"text":"cn","voice":"jp","media":"jp"}""";
        }, applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        var text = GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Text);
        Assert.Equal("1.0.0", text.OfficialVersion);

        ctx.Transport.ConfigGetStatusCode = HttpStatusCode.InternalServerError;
        ctx.Transport.GateStatus = true;
        var refreshTask = ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ctx.ViewModel.IsResourcePanelBusy && ctx.Transport.StatusListCount == 2);
        Assert.False(ctx.ViewModel.CanEditResources);
        Assert.Equal("1.0.0", text.OfficialVersion);

        ctx.Transport.ReleaseStatus();
        await refreshTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(("1.0.0", ResourcePanelItemStatus.Ready, true, false),
            (text.OfficialVersion, text.Status, ctx.ViewModel.IsResourcePanelMessageError, ctx.ViewModel.IsResourcePanelSaveEnabled));
        Assert.True(ctx.ViewModel.IsStale);
        Assert.False(ctx.ViewModel.CanEditResources);
        Assert.True(text.IsEnabled);
        ctx.Transport.ConfigGetStatusCode = null;
        await ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.CanEditResources);
        Assert.False(ctx.ViewModel.IsStale);
    }

    [Fact]
    public async Task Commands_AfterDispose_ObserveCancellationInsteadOfDisposedTokenSource()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", applyCafeSettings: true);
        ctx.ViewModel.Dispose();
        await ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Close_WhenPreferencesAreDirty_RequiresDiscardAndCancelPreservesDraft()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        var voice = GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice);
        voice.IsEnabled = true;

        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsResourcePanelVisible);
        Assert.True(ctx.ViewModel.DiscardChangesConfirm.IsVisible);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.True(voice.IsEnabled);
        Assert.True(ctx.ViewModel.HasUnsavedChanges);

        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        await ctx.ViewModel.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((false, false, false, 0), (ctx.ViewModel.IsResourcePanelVisible, voice.IsEnabled, ctx.ViewModel.HasUnsavedChanges, ctx.Transport.ConfigSetCount));
    }

    [Fact]
    public async Task Refresh_WhenPreferencesAreDirty_DoesNotLoadUntilDiscardIsConfirmed()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled = true;

        await ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Transport.ConfigGetCount);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.True(ctx.ViewModel.HasUnsavedChanges);

        await ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        await ctx.ViewModel.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((2, false, 0), (ctx.Transport.ConfigGetCount, ctx.ViewModel.HasUnsavedChanges, ctx.Transport.ConfigSetCount));
    }

    [Fact]
    public async Task ChangeSource_WhenPreferencesAreDirty_KeepsAppliedSourceUntilConfirmation()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled = true;

        ctx.ViewModel.BeginEditResourcePanelUidCommand.Execute(null);
        ctx.ViewModel.SelectedResourcePanelUidSource = ResourcePanelUidSources.Custom;
        Assert.False(ctx.ViewModel.DiscardChangesConfirm.IsVisible);
        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.DiscardChangesConfirm.IsVisible);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.Equal(ResourcePanelUidSources.Auto, (await ctx.SettingsService.ReadAsync()).ResourcePanelUidSource);
        Assert.True(ctx.ViewModel.HasUnsavedChanges);

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);
        await ctx.ViewModel.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((ResourcePanelUidSources.Custom, ResourcePanelUidSources.Custom, 0),
            (ctx.ViewModel.SelectedResourcePanelUidSource, (await ctx.SettingsService.ReadAsync()).ResourcePanelUidSource, ctx.Transport.ConfigSetCount));
    }

    [Fact]
    public async Task Close_WhenMissingUidHasUnsubmittedText_ProtectsTheInput()
    {
        using var ctx = await CreateContextAsync();
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        ctx.ViewModel.ManualResourcePanelUid = "UIDTESTB";
        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.DiscardChangesConfirm.IsVisible);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.Equal("UIDTESTB", ctx.ViewModel.ManualResourcePanelUid);
    }

    [Fact]
    public async Task SaveAnotherUid_WhenPreferencesAreDirty_ProtectsOldTargetAndNeverSubmitsItsDraft()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled = true;
        ctx.ViewModel.BeginEditResourcePanelUidCommand.Execute(null);
        ctx.ViewModel.SelectedResourcePanelUidSource = ResourcePanelUidSources.Custom;
        ctx.ViewModel.ManualResourcePanelUid = "UIDTESTB";
        Assert.False(ctx.ViewModel.IsResourcePanelSaveEnabled);

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.DiscardChangesConfirm.IsVisible);
        Assert.Equal("UIDTESTA", ctx.ViewModel.ResourcePanelUid);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.Equal("UIDTESTB", ctx.ViewModel.ManualResourcePanelUid);
        Assert.True(GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled);

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);
        await ctx.ViewModel.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(("UIDTESTB", "UIDTESTB", 0, false),
            (ctx.ViewModel.ResourcePanelUid, (await ctx.SettingsService.ReadAsync()).ResourcePanelUid, ctx.Transport.ConfigSetCount, ctx.ViewModel.HasUnsavedChanges));
    }

    [Fact]
    public async Task EscapeFromUidPage_ConfirmsOnlyUidEditsAndKeepsResourceDraft()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        var vm = ctx.ViewModel;
        await vm.OpenPanelDirectlyAsync();
        vm.ResourcePanelItems[1].IsEnabled = true;
        vm.BeginEditResourcePanelUidCommand.Execute(null);
        await vm.EscapeResourcePanelCommand.ExecuteAsync(null);
        Assert.False(vm.IsUidPage);
        Assert.False(vm.DiscardChangesConfirm.IsVisible);

        vm.BeginEditResourcePanelUidCommand.Execute(null);
        vm.SelectedResourcePanelUidSource = ResourcePanelUidSources.Custom;
        vm.ManualResourcePanelUid = "UIDTESTB";
        await vm.EscapeResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResourcePanelDiscardUid), vm.DiscardChangesConfirm.Message);
        vm.CancelDiscardChangesCommand.Execute(null);
        Assert.True(vm.IsUidPage);
        Assert.Equal("UIDTESTB", vm.ManualResourcePanelUid);
        await vm.EscapeResourcePanelCommand.ExecuteAsync(null);
        await vm.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.False(vm.IsUidPage);
        Assert.True(vm.IsResourcePanelVisible);
        Assert.Equal("UIDTESTA", vm.ResourcePanelUid);
        Assert.True(vm.ResourcePanelItems[1].IsEnabled);
        Assert.True(vm.SaveResourcePanelCommand.CanExecute(null));
        Assert.Equal(1, ctx.Transport.ConfigGetCount);
        Assert.Equal(ResourcePanelUidSources.Auto, (await ctx.SettingsService.ReadAsync()).ResourcePanelUidSource);
    }

    [Fact]
    public async Task ChangingUid_WhenLookupFails_NeverShowsPreviousSelectionsOrVersions()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t =>
        {
            t.ConfigJson = """{"text":"cn"}""";
            t.StatusJson = """{"text":{"official":{"version":"old"}}}""";
        });
        var vm = ctx.ViewModel;
        await vm.OpenPanelDirectlyAsync();
        Assert.True(vm.ResourcePanelItems[0].IsEnabled);
        vm.ToggleUidVisibilityCommand.Execute(null);
        Assert.Equal("UIDTESTA", vm.ResourcePanelUidText);
        vm.BeginEditResourcePanelUidCommand.Execute(null);
        Assert.False(vm.IsUidRevealed);
        vm.SelectedResourcePanelUidSource = ResourcePanelUidSources.Custom;
        vm.ManualResourcePanelUid = "UIDTESTB";
        vm.ToggleUidVisibilityCommand.Execute(null);
        ctx.Transport.ConfigGetStatusCode = HttpStatusCode.InternalServerError;
        await vm.ApplyUidCommand.ExecuteAsync(null);
        Assert.Equal("••••••TB", vm.ResourcePanelUidText);
        Assert.True(vm.IsResourcePanelMessageError);
        Assert.False(vm.HasResourceData);
        Assert.False(vm.IsStale);
        Assert.False(vm.CanEditResources);
        Assert.All(vm.ResourcePanelItems, item => Assert.Equal((false, "--", "--"),
            (item.IsEnabled, item.OfficialVersion, item.LocalizedVersion)));
    }

    [Fact]
    public async Task ReopeningPanel_HidesUidAndCollapsesVersionDetails()
    {
        using var ctx = await CreateContextAsync("UIDTESTA");
        var vm = ctx.ViewModel;
        await vm.OpenPanelDirectlyAsync();
        vm.ToggleUidVisibilityCommand.Execute(null);
        vm.ToggleVersionDetailsCommand.Execute(null);
        Assert.True(vm.ShowVersionDetails);
        Assert.True(vm.IsUidRevealed);
        await vm.CloseResourcePanelCommand.ExecuteAsync(null);
        Assert.False(vm.IsUidRevealed);
        await vm.OpenPanelDirectlyAsync();
        Assert.False(vm.ShowVersionDetails);
        Assert.Equal("••••••TA", vm.ResourcePanelUidText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task CloseWhileLoading_CancelsTheLoadAndHidesThePanel(HttpStatusCode? configFailure)
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t =>
        {
            t.GateStatus = true;
            t.ConfigGetStatusCode = configFailure;
        });
        var load = ctx.ViewModel.OpenPanelDirectlyAsync();
        await WaitUntilAsync(() => ctx.Transport.ConfigGetCount == 1);

        Assert.True(ctx.ViewModel.CloseResourcePanelCommand.CanExecute(null));
        Assert.False(ctx.ViewModel.RefreshResourcePanelCommand.CanExecute(null));
        await ctx.ViewModel.RefreshResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Transport.StatusListCount);

        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal((false, false, ""), (ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelBusy, ctx.ViewModel.ResourcePanelMessage));
        await load.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((1, 1), (ctx.Transport.ConfigGetCount, ctx.Transport.StatusListCount));

        ctx.Transport.ReleaseStatus();
        await WaitUntilAsync(() => !ctx.ViewModel.IsResourcePanelBusy);
        Assert.Equal((false, "", true, true),
            (ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.ResourcePanelMessage,
             ctx.ViewModel.CloseResourcePanelCommand.CanExecute(null), ctx.ViewModel.RefreshResourcePanelCommand.CanExecute(null)));
    }

    [Fact]
    public async Task CloseWhileSaving_AsksForDiscardConfirmationThenCancelsTheSave()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t => t.GateConfigSet = true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        var voice = GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice);
        voice.IsEnabled = true;
        var snackbarCount = 0;
        ctx.SnackbarService.MessageEnqueued += _ => snackbarCount++;

        var save = ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ctx.Transport.ConfigSetCount == 1);
        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        Assert.Equal((true, true, true, true),
            (ctx.ViewModel.DiscardChangesConfirm.IsVisible, ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelBusy, voice.IsEnabled));

        await ctx.ViewModel.DiscardChangesConfirm.ConfirmCommand.ExecuteAsync(null);
        await save.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((false, false, false, false, 0, false),
            (ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelBusy, voice.IsEnabled, ctx.ViewModel.IsResourcePanelSaveEnabled, snackbarCount, ctx.ViewModel.IsResourcePanelMessageError));
    }

    [Fact]
    public async Task CloseWhileSaving_WhenDiscardIsCancelled_KeepsSavingAndThenSucceeds()
    {
        using var ctx = await CreateContextAsync("UIDTESTA", t => t.GateConfigSet = true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        GetItem(ctx.ViewModel, ResourcePanelResourceCodes.Voice).IsEnabled = true;

        var save = ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ctx.Transport.ConfigSetCount == 1);
        await ctx.ViewModel.CloseResourcePanelCommand.ExecuteAsync(null);
        ctx.ViewModel.CancelDiscardChangesCommand.Execute(null);
        Assert.Equal((false, true, true), (ctx.ViewModel.DiscardChangesConfirm.IsVisible, ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelBusy));

        ctx.Transport.ReleaseConfigSet();
        await save.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((true, false, "", false),
            (ctx.ViewModel.IsResourcePanelVisible, ctx.ViewModel.IsResourcePanelBusy, ctx.ViewModel.ResourcePanelMessage, ctx.ViewModel.IsResourcePanelSaveEnabled));
    }

    [Fact]
    public async Task SaveManualUid_WhenDataLoadFails_MarksItemsFailed()
    {
        using var ctx = await CreateContextAsync(
            configure: t => t.ConfigGetStatusCode = HttpStatusCode.InternalServerError,
            applyCafeSettings: true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        ctx.ViewModel.ManualResourcePanelUid = "ABCDEFGH";

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);

        Assert.False(ctx.ViewModel.IsResourcePanelBusy);
        Assert.True(ctx.ViewModel.IsResourcePanelMessageError);
        Assert.All(ctx.ViewModel.ResourcePanelItems, item => Assert.Equal(ResourcePanelItemStatus.Failed, item.Status));
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("ABCDEFGHI")]
    [InlineData("abcdefgh")]
    [InlineData("ABCD1234")]
    [InlineData("ABCD-EFG")]
    public async Task SaveManualResourcePanelUid_WhenFormatInvalid_ShowsErrorAndSkipsApi(string invalidUid)
    {
        using var ctx = await CreateContextAsync(applyCafeSettings: true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        ctx.ViewModel.ManualResourcePanelUid = invalidUid;

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResourcePanelUidInvalidFormat), ctx.ViewModel.UidError);
        Assert.Empty(ctx.Transport.RequestedUris);
        Assert.Equal("", ctx.ViewModel.ResourcePanelUid);
    }

    [Fact]
    public async Task SaveManualResourcePanelUid_WhenUidHasSurroundingWhitespace_TrimsAndPersists()
    {
        using var ctx = await CreateContextAsync(applyCafeSettings: true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();
        ctx.ViewModel.ManualResourcePanelUid = "  ABCDEFGH  ";

        await ctx.ViewModel.ApplyUidCommand.ExecuteAsync(null);

        Assert.Equal("ABCDEFGH", ctx.ViewModel.ResourcePanelUid);
        Assert.Equal("ABCDEFGH", ctx.ViewModel.ManualResourcePanelUid);
        Assert.Equal(ResourcePanelUidSources.Custom, ctx.ViewModel.SelectedResourcePanelUidSource);
        Assert.Equal(1, ctx.Transport.StatusListCount);
        Assert.Equal(1, ctx.Transport.ConfigGetCount);
    }

    [Fact]
    public async Task SaveResourcePanel_WhenUidMissing_PromptsForManualUidWithoutCallingApi()
    {
        using var ctx = await CreateContextAsync(applyCafeSettings: true);
        await ctx.ViewModel.OpenPanelDirectlyAsync();

        await ctx.ViewModel.SaveResourcePanelCommand.ExecuteAsync(null);

        Assert.True(ctx.ViewModel.IsResourcePanelUidMissing);
        Assert.Empty(ctx.Transport.RequestedUris);
        Assert.False(ctx.ViewModel.SaveResourcePanelCommand.CanExecute(null));
    }

    [Fact]
    public async Task BeginAndCancelEditResourcePanelUid_WhenModified_ExitsEditingWithoutUnsavedWarning()
    {
        using var ctx = await CreateContextAsync(cookieUid: "ABCDEFGH", applyCafeSettings: true);
        await ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);

        ctx.ViewModel.BeginEditResourcePanelUidCommand.Execute(null);
        Assert.True(ctx.ViewModel.IsResourcePanelUidEditing);
        ctx.ViewModel.ManualResourcePanelUid = "ZZZZZZZZ";
        Assert.True(ctx.ViewModel.HasUnsavedChanges);

        ctx.ViewModel.CancelEditResourcePanelUidCommand.Execute(null);

        Assert.False(ctx.ViewModel.IsResourcePanelUidEditing);
        Assert.False(ctx.ViewModel.HasUnsavedChanges);
    }

    [Fact]
    public async Task Commands_WhenBusy_DisableRefreshSourceSwitchAndManualUidSave()
    {
        using var ctx = await CreateContextAsync(
            cookieUid: "ABCDEFGH",
            configure: t => t.GateStatus = true,
            applyCafeSettings: true);

        var openTask = ctx.ViewModel.OpenResourcePanelCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ctx.ViewModel.IsResourcePanelBusy);

        Assert.False(ctx.ViewModel.RefreshResourcePanelCommand.CanExecute(null));
        Assert.False(ctx.ViewModel.BeginEditResourcePanelUidCommand.CanExecute(null));
        Assert.False(ctx.ViewModel.ApplyUidCommand.CanExecute(null));

        ctx.Transport.ReleaseStatus();
        await openTask;

        Assert.True(ctx.ViewModel.RefreshResourcePanelCommand.CanExecute(null));
        Assert.True(ctx.ViewModel.BeginEditResourcePanelUidCommand.CanExecute(null));
        Assert.True(ctx.ViewModel.ApplyUidCommand.CanExecute(null));
    }

    private static ResourcePanelItem GetItem(ResourcePanelViewModel vm, string code) => vm.ResourcePanelItems.First(i => i.Code == code);

    private static Task WaitUntilAsync(Func<bool> condition) =>
        TestWait.UntilAsync(condition, TimeSpan.FromSeconds(5), "Resource panel state did not settle.");

    private static async Task<TestContext> CreateContextAsync(
        string? cookieUid = null, Action<GatedResourcePanelTransport>? configure = null, bool applyCafeSettings = false)
    {
        var tempDir = TestDirectory.Create();
        var cookiePath = Path.Combine(tempDir, "Library");
        if (cookieUid is not null) await BestHttpCookieLibraryFixture.WriteUidAsync(cookiePath, cookieUid);

        var savedSettings = new SavedSettingsTestRig(Path.Combine(tempDir, "settings.json"));
        var uidService = new ResourcePanelUidService(LauncherProfiles.BlueArchiveJapan, new BestHttpCookieLibraryService(), savedSettings.SettingsService, savedSettings.Writer, cookiePath);
        var transport = new GatedResourcePanelTransport();
        configure?.Invoke(transport);
        var apiClient = new ResourcePanelApiClient(LauncherProfiles.Cafe, transport);
        var localizer = new LocalizationService();
        var snackbarService = new SnackbarService();
        var errorHandling = new RecordingErrorDiagnostics();
        var service = new ResourcePanelService(uidService, apiClient, new LocalDiagnostics());
        var vm = new ResourcePanelViewModel(service, localizer, snackbarService, errorHandling, new LocalDiagnostics());
        if (applyCafeSettings) vm.ApplySettings(CafeDirectSettings);
        return new TestContext(vm, transport, savedSettings, apiClient, snackbarService, errorHandling, service, localizer, tempDir);
    }

    private sealed record TestContext(
        ResourcePanelViewModel ViewModel, GatedResourcePanelTransport Transport, SavedSettingsTestRig SavedSettings,
        ResourcePanelApiClient ApiClient, SnackbarService SnackbarService, RecordingErrorDiagnostics ErrorHandling,
        ResourcePanelService Service, LocalizationService Localizer, TestDirectory TempDir) : IDisposable
    {
        public LauncherSettingsService SettingsService => SavedSettings.SettingsService;

        public void Dispose()
        {
            ViewModel.Dispose();
            SavedSettings.Dispose();
            TempDir.Dispose();
        }
    }

    private sealed class GatedResourcePanelTransport : IRemoteHttpTransport
    {
        private readonly TaskCompletionSource statusGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource configSetGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool GateStatus { get; set; }
        public bool GateConfigSet { get; set; }
        public string StatusJson { get; set; } = "{}";
        public string ConfigJson { get; set; } = "{}";
        public HttpStatusCode? ConfigGetStatusCode { get; set; }
        public HttpStatusCode? ConfigSetStatusCode { get; set; }
        public List<Uri> RequestedUris { get; } = [];
        public int StatusListCount => RequestedUris.Count(u => u.AbsolutePath == "/status/list");
        public int ConfigGetCount => RequestedUris.Count(u => u.AbsolutePath == "/config/get");
        public int ConfigSetCount => RequestedUris.Count(u => u.AbsolutePath == "/config/set");
        public string? LastConfigSetQuery => RequestedUris.LastOrDefault(u => u.AbsolutePath == "/config/set")?.Query;
        public void ReleaseStatus() => statusGate.TrySetResult();
        public void ReleaseConfigSet() => configSetGate.TrySetResult();

        public async Task<T?> GetJsonAsync<T>(Uri uri, JsonTypeInfo<T> jsonTypeInfo, RemoteRequestOptions? options = null, CancellationToken cancellationToken = default)
        {
            RequestedUris.Add(uri);
            var json = uri.AbsolutePath switch
            {
                "/status/list" => GateStatus ? await AwaitStatusAsync(cancellationToken) : StatusJson,
                "/config/get" when ConfigGetStatusCode is { } code => throw new HttpRequestException($"stub transport answered {code}", null, code),
                "/config/get" => ConfigJson,
                _ => throw new HttpRequestException("stub transport answered NotFound", null, HttpStatusCode.NotFound)
            };
            return JsonSerializer.Deserialize(json, jsonTypeInfo);
        }

        private async Task<string> AwaitStatusAsync(CancellationToken ct)
        {
            await statusGate.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            return StatusJson;
        }

        public async Task<RemoteBody> GetStreamAsync(Uri uri, RemoteRequestOptions? options = null, CancellationToken cancellationToken = default)
        {
            RequestedUris.Add(uri);
            if (uri.AbsolutePath == "/config/set")
            {
                if (ConfigSetStatusCode is { } code) throw new HttpRequestException($"stub transport answered {code}", null, code);
                if (GateConfigSet) await configSetGate.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
            var bytes = "{}"u8.ToArray();
            return new RemoteBody(new MemoryStream(bytes), bytes.LongLength);
        }
    }
}
