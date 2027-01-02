using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task SettingsGame_MigrationPreview_CanCancelBeforeWriting()
    {
        using var files = TestDirectory.Create();
        using var context = CreateContext(new StubGameOperationExecutor());
        var paths = context.Provider.GetRequiredService<IGameInstallationPath>();
        var store = context.Provider.GetRequiredService<ILocalInstallationStateStore>();
        var source = paths.NormalizeGamePath(files.Sub("source"));
        var target = paths.NormalizeGamePath(files.Sub("destination"));
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "game.exe"), "");
        var local = await store.CommitAsync(source, new("1.0", "basis", "game.exe", [],
            [new("game.exe", 0, "0")]));
        var vm = context.ViewModel;
        vm.Shell.IsBusy = false;
        vm.Operations.ApplySnapshot(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready,
            Settings = new LauncherSettings { GamePath = source },
            LocalGame = local
        });
        vm.Operations.PickInstallPathAsync = _ => Task.FromResult<string?>(target);
        OpenSettings(context, SettingsCategoryCodes.Game);
        var section = context.Single<SettingsGameSection>();
        var buttons = section.GetVisualDescendants().OfType<Button>();
        var choose = buttons.Single(b => b.Command == vm.Operations.ChooseMigrationCommand);
        Assert.True(choose.IsEffectivelyEnabled);
        Assert.Equal(vm.Shell.I18n[LocalizationKeys.MigrationTitle], AutomationProperties.GetName(choose));
        choose.Command!.Execute(null);
        await vm.Operations.ChooseMigrationCommand.ExecutionTask!;
        context.Flush();
        Assert.Contains(target, vm.Operations.MigrationStatus);
        var release = section.GetVisualDescendants().OfType<SettingCheckBox>()
            .Single(row => row.Title == vm.Shell.I18n[LocalizationKeys.MigrationDelete]);
        Assert.True(release.IsVisible);
        Assert.True(release.IsChecked);
        release.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = false;
        context.Flush();
        Assert.False(vm.Operations.DeleteMigratedFiles);
        Assert.True(buttons.Single(b => b.Command == vm.Operations.ConfirmMigrationCommand).IsVisible);
        buttons.Single(b => b.Command == vm.Operations.CancelMigrationCommand && b.IsVisible).Command!.Execute(null);
        Assert.False(vm.Operations.AwaitingMigration);
        Assert.False(Directory.Exists(target));
    }
}
