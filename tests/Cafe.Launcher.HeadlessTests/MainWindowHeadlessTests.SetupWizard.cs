using System.ComponentModel;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Features.SetupWizard;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static SetupWizardViewModel OpenSetupWizard(TestContext context, int advanceSteps = 0, bool acceptAgreement = false)
    {
        context.Window.Show();
        context.ViewModel.Dialogs.ShowSetupWizard();
        var wizard = context.ViewModel.Dialogs.SetupWizard;
        if (acceptAgreement) AcceptAgreement(wizard);
        for (var i = 0; i < advanceSteps; i++) wizard.NextCommand.Execute(null);
        context.Flush();
        return wizard;
    }

    [AvaloniaFact]
    public void SetupWizard_AgreementStep_ShowsEmbeddedDocumentsAndGatesCheckbox()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context, advanceSteps: 2);
        Assert.True(wizard.IsAgreementStep);

        var viewer = context.Single<RemoteMarkdownView>(c => c.IsEffectivelyVisible);
        Assert.Equal(wizard.AgreementMarkdown, viewer.Markdown);

        var checkbox = context.ByAutomationName<CheckBox>(context.ViewModel.Shell.I18n["agreementCheckbox"]);
        Assert.False(checkbox.IsEnabled);
        Assert.False(GetWizardNextButton(context.Window, context.ViewModel).IsEnabled);

        wizard.MarkAgreementRead();
        context.Flush();
        Assert.True(checkbox.IsEnabled);

        checkbox.IsChecked = true;
        context.Flush();
        Assert.True(wizard.IsAgreementAccepted);
        Assert.True(GetWizardNextButton(context.Window, context.ViewModel).IsEnabled);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenGamePathStatusChanges_UpdatesStatusLineAndNextAvailability()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var wizard = OpenSetupWizard(context);

        var installationBasePath = Path.Combine(context.Directory.Path, "available-installation");
        wizard.GamePath = installationBasePath;
        AcceptAgreement(wizard);
        for (var i = 0; i < 3; i++) wizard.NextCommand.Execute(null);
        context.Flush();

        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        context.Flush();
        var statusLine = GetWizardGamePathStatus(context.Window);
        var nextButton = GetWizardNextButton(context.Window, context.ViewModel);
        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePathAvailable"], statusLine.Text);
        Assert.True(wizard.CanGoNext);
        Assert.True(nextButton.IsEnabled);

        var corruptedPath = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(
            Path.Combine(context.Directory.Path, "corrupted-installation"));
        Directory.CreateDirectory(corruptedPath);
        await File.WriteAllTextAsync(Path.Combine(corruptedPath, LauncherPaths.ManifestFileName), "{}");
        wizard.GamePath = corruptedPath;
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.CorruptedInstallation);
        context.Flush();

        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePathCorrupted"], statusLine.Text);
        Assert.False(wizard.CanGoNext);
        Assert.False(nextButton.IsEnabled);
    }

    [AvaloniaFact]
    public void SetupWizard_WhenEscapeIsPressed_RequiresExitConfirmation()
    {
        using var context = CreateContext();
        OpenSetupWizard(context);

        Assert.True(context.ViewModel.TryHandleEscape());
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.True(context.ViewModel.Dialogs.SetupWizardExitConfirm.IsVisible);

        Assert.True(context.ViewModel.TryHandleEscape());
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.False(context.ViewModel.Dialogs.SetupWizardExitConfirm.IsVisible);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenSkipped_HidesOverlay()
    {
        using var context = CreateContext();
        LauncherSettings? applied = null;
        context.ViewModel.Dialogs.SetupWizard.SettingsApplied += settings =>
        {
            applied = settings;
            context.ViewModel.Dialogs.IsSetupWizardVisible = false;
            return Task.CompletedTask;
        };
        var wizard = OpenSetupWizard(context, acceptAgreement: true);

        await wizard.SkipCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.NotNull(applied);
        Assert.Equal("auto", applied!.Language);
        Assert.Equal(LauncherAgreement.CurrentVersion, applied.AcceptedAgreementVersion);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenCompleted_BuildsSettingsAndHidesOverlay()
    {
        using var context = CreateContext();
        LauncherSettings? applied = null;
        context.ViewModel.Dialogs.SetupWizard.SettingsApplied += settings =>
        {
            applied = settings;
            context.ViewModel.Dialogs.IsSetupWizardVisible = false;
            return Task.CompletedTask;
        };
        var wizard = OpenSetupWizard(context, advanceSteps: 3, acceptAgreement: true);

        wizard.GamePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "YostarGames", "BlueArchive_JP");
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        for (var i = 0; i < 3; i++) { wizard.NextCommand.Execute(null); context.Flush(); }
        Assert.True(wizard.IsLastStep);

        await wizard.CompleteCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.NotNull(applied);
        Assert.Contains(@"BlueArchive_JP", applied!.GamePath);
        Assert.Equal(LauncherAgreement.CurrentVersion, applied.AcceptedAgreementVersion);
    }

    [AvaloniaFact]
    public void SetupWizardOverlay_DetachReattachAndAgreementRead_ManageSubscriptionsWithoutLeaks()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.ViewModel.Dialogs.ShowSetupWizard();
        var wizard = context.ViewModel.Dialogs.SetupWizard;
        wizard.Step = 0;

        var overlay = new SetupWizardOverlay { DataContext = context.ViewModel };
        Assert.False(overlay.IsAgreementLayoutSubscribed);

        var host = new Window { Width = 960, Height = 640, Content = overlay };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            wizard.Step = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsAgreementLayoutSubscribed);

            var step2 = overlay.FindControl<Control>("WizardStep2")!;
            var step4 = overlay.FindControl<Control>("WizardStep4")!;
            Assert.True(step2.IsVisible);

            host.Content = null;
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            wizard.Step = 4;
            Dispatcher.UIThread.RunJobs();
            Assert.True(step2.IsVisible);
            Assert.False(step4.IsVisible);

            host.Content = overlay;
            Dispatcher.UIThread.RunJobs();
            Assert.True(step4.IsVisible);
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            wizard.Step = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsAgreementLayoutSubscribed);

            wizard.MarkAgreementRead();
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsAgreementLayoutSubscribed);
        }
        finally
        {
            host.Close();
        }
    }

    private static void AcceptAgreement(SetupWizardViewModel wizard) { wizard.MarkAgreementRead(); wizard.IsAgreementAccepted = true; }

    private static TextBlock GetWizardGamePathStatus(MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("wizard-game-path-status"));

    private static Button GetWizardNextButton(MainWindow window, MainWindowViewModel viewModel) =>
        window.GetVisualDescendants().OfType<Button>().Single(c => ReferenceEquals(c.Command, viewModel.Dialogs.SetupWizard.NextCommand));

    private static async Task WaitForGamePathStatusAsync(SetupWizardViewModel viewModel, SetupWizardGamePathStatus expectedStatus)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(SetupWizardViewModel.GamePathStatus) && viewModel.GamePathStatus == expectedStatus)
                completion.TrySetResult();
        };
        viewModel.PropertyChanged += handler;
        try
        {
            if (viewModel.GamePathStatus != expectedStatus)
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { viewModel.PropertyChanged -= handler; }
    }
}
