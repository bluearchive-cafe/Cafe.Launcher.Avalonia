using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal partial class GameOperationsViewModel
{
    private readonly GameMigrationService? migration;
    private readonly SettingsEditor? migrationEditor;
    private CancellationTokenSource? migrationCancellation;
    private MigrationEstimate? pendingMigration;

    [ObservableProperty] private MessageSeverity migrationSeverity;
    public bool HasMigrationStatus => MigrationStatus.Length != 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMigrationStatus))] private string migrationStatus = "";
    [ObservableProperty] private double migrationProgress;
    [ObservableProperty] private bool deleteMigratedFiles = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChooseMigration))] private bool isMigrating;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChooseMigration))] private bool awaitingMigration;

    public bool CanChooseMigration => !IsMigrating && !AwaitingMigration;

    [RelayCommand]
    private void CancelMigration()
    {
        if (migrationCancellation != null)
        {
            migrationCancellation.Cancel();
            return;
        }
        pendingMigration = null;
        MigrationSeverity = MessageSeverity.Info;
        AwaitingMigration = false;
        MigrationStatus = localizer.T(LocalizationKeys.MigrationCancelled);
    }

    [RelayCommand]
    private Task ChooseMigrationAsync() => RunMigrationAsync(null);

    [RelayCommand]
    private Task ConfirmMigrationAsync() =>
        pendingMigration is { } plan ? RunMigrationAsync(plan) : Task.CompletedTask;

    private async Task RunMigrationAsync(MigrationEstimate? plan)
    {
        if (IsMigrating) return;
        MigrationSeverity = MessageSeverity.Info;
        AwaitingMigration = false;
        pendingMigration = null;
        if (migrationEditor?.IsDirty == true || !CanUninstallGame || IsInstallPathBusy || IsInstallPreparing || IsDownloadRunning
            || IsGameSessionActive || journey.IsShuttingDown || Uninstall.IsVisible
            || currentSnapshot is not { LocalGame.Kind: LocalInstallationStateKind.Valid } snapshot
            || migration == null || settingsService == null || PickInstallPathAsync == null
            || (plan != null && !GamePathValidator.PathComparer.Equals(plan.Source, GameManagementPath)))
        {
            MigrationSeverity = MessageSeverity.Warning;
            MigrationStatus = localizer.T(LocalizationKeys.MigrationBusy);
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        migrationCancellation = cancellation;
        IsMigrating = true;
        shell.IsBusy = true;
        MigrationProgress = 0;
        MigrationStatus = localizer.T(LocalizationKeys.MigrationChecking);
        var committed = false;
        try
        {
            var source = snapshot.LocalGame.GamePath;
            if (await executor.FindRunningGameProcessesAsync(snapshot, token) is not { Count: 0 })
            {
                MigrationSeverity = MessageSeverity.Warning;
                MigrationStatus = localizer.T(LocalizationKeys.MigrationBusy);
                return;
            }

            if (plan == null)
            {
                var target = await PickInstallPathAsync(source);
                if (string.IsNullOrWhiteSpace(target))
                {
                    MigrationStatus = localizer.T(LocalizationKeys.MigrationCancelled);
                    return;
                }
                var estimate = await Task.Run(() => migration.EstimateAsync(source, target, snapshot.Settings, token), token);
                token.ThrowIfCancellationRequested();
                MigrationStatus = localizer.F(LocalizationKeys.MigrationPlan, source, target, FileSizeFormatter.Format(estimate.Bytes),
                    FileSizeFormatter.Format(estimate.Available));
                if (estimate.Bytes > estimate.Available)
                {
                    MigrationSeverity = MessageSeverity.Warning;
                    MigrationStatus += Environment.NewLine + localizer.T(LocalizationKeys.MigrationSpace);
                    return;
                }
                DeleteMigratedFiles = true;
                pendingMigration = estimate;
                AwaitingMigration = true;
                return;
            }

            MigrationStatus = localizer.T(LocalizationKeys.MigrationCopy);
            var last = -1;
            void Report(double value)
            {
                if ((int)value == last) return;
                last = (int)value;
                Dispatcher.UIThread.Post(() =>
                {
                    if (migrationCancellation == cancellation) MigrationProgress = value;
                });
            }

            async Task<bool> CanCommitAsync() =>
                await executor.FindRunningGameProcessesAsync(snapshot, token) is { Count: 0 }
                && migrationEditor?.IsDirty != true && !executor.IsDownloadRunning && !journey.IsShuttingDown && !IsGameSessionActive;

            async Task<bool> SourceSavedAsync()
            {
                var (saved, readable) = await settingsService.ReadForEditingAsync();
                return readable && GamePathValidator.PathComparer.Equals(saved.GamePath, snapshot.Settings.GamePath);
            }

            async Task<bool> TargetActiveAsync()
            {
                var (saved, readable) = await settingsService.ReadForEditingAsync(token);
                return readable && GamePathValidator.PathComparer.Equals(saved.GamePath, plan.Target)
                    && await CanCommitAsync();
            }

            var cleaning = localizer.T(LocalizationKeys.MigrationCleaning);
            void ReportCleanup(double value)
            {
                if (value == 0 && last != 0)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (migrationCancellation == cancellation && !committed) MigrationStatus = cleaning;
                    });
                }
                Report(value);
            }

            var release = DeleteMigratedFiles;
            var left = await Task.Run(() => migration.MoveAsync(plan, snapshot.Settings, Report, CanCommitAsync,
                SourceSavedAsync, token, release ? TargetActiveAsync : null, release ? ReportCleanup : null), token);
            committed = true;
            MigrationSeverity = left.Count > 0 ? MessageSeverity.Warning : MessageSeverity.Success;
            MigrationStatus = left.Count > 0
                ? localizer.F(LocalizationKeys.MigrationLeft, plan.Target, source, left.Count, string.Join(Environment.NewLine, left))
                : localizer.F(release ? LocalizationKeys.MigrationCleaned : LocalizationKeys.MigrationDone, plan.Target);
            await RefreshAndReportAsync(GameOperationsRefreshMode.SkipPersistedResume);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !committed)
        {
            MigrationStatus = localizer.T(LocalizationKeys.MigrationCancelled);
        }
        catch (Exception)
        {
            if (committed) return;
            MigrationSeverity = MessageSeverity.Error;
            MigrationStatus = localizer.T(LocalizationKeys.MigrationFailed);
        }
        finally
        {
            migrationCancellation = null;
            IsMigrating = false;
            shell.IsBusy = false;
        }
    }
}
