using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed partial class GameOperationsViewModelTests
{
    [Fact]
    public void MigrationProgress_EmptyOrPartialCopy_IsFinite()
    {
        Assert.Equal(0d, GameMigrationService.CopyProgress(0, 0));
        Assert.Equal(25d, GameMigrationService.CopyProgress(1, 2));
        Assert.Equal(100d, GameMigrationService.CopyProgress(4, 2));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("keep")]
    [InlineData("empty")]
    [InlineData("changed")]
    [InlineData("replaced")]
    [InlineData("redirected")]
    [InlineData("copyFailure")]
    [InlineData("cancel")]
    [InlineData("running")]
    [InlineData("corrupt")]
    [InlineData("occupied")]
    [InlineData("same")]
    [InlineData("nested")]
    [InlineData("space")]
    [InlineData("save")]
    [InlineData("interrupt")]
    [InlineData("link")]
    public async Task Migration_OnlyReleasesVerifiedOriginalsAfterCommit(string scenario)
    {
        var profile = LauncherProfiles.BlueArchiveJapan;
        var paths = new GameInstallationPath(profile);
        var store = new LocalInstallationStateStore(profile);
        var data = TestDataRoot.ForDirectory(NextDataRoot());
        using var rig = new SavedSettingsTestRig(data);
        var source = paths.NormalizeGamePath(NextDataRoot());
        var target = scenario switch
        {
            "same" => source,
            "nested" => paths.NormalizeGamePath(Path.Combine(source, "other")),
            _ => paths.NormalizeGamePath(NextDataRoot())
        };
        Directory.CreateDirectory(Path.Combine(source, "bin"));
        var file = Path.Combine(source, "bin", "game.exe");
        File.WriteAllText(file, "123456789");
        var personal = Path.Combine(source, "personal.txt");
        if (scenario != "empty") File.WriteAllText(personal, "private");
        Directory.CreateDirectory(Path.Combine(source, "StreamingAssets"));
        File.WriteAllText(Path.Combine(source, "StreamingAssets", "extra.bin"), "download");
        var hash = await new Crc64Service().ComputeFileAsync(file);
        var local = await store.CommitAsync(source, new("1.0", "basis", "game.exe", [],
            [new("bin/game.exe", 9, hash)]));
        var saved = await rig.SeedAsync(new LauncherSettings { GamePath = source });
        var space = new DiskSpaceService();
        if (scenario == "space") space.GetAvailableBytesOverride = _ => 1;
        var service = new GameMigrationService(profile, data, paths, store, space, rig.Writer);
        var ctx = CreateContext(settingsService: rig.SettingsService, migration: service);
        using var vm = ctx.ViewModel;
        vm.ApplySnapshot(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready, LocalGame = local, Settings = saved
        });
        vm.PickInstallPathAsync = _ => Task.FromResult<string?>(target);
        if (scenario == "occupied")
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "keep"), "keep");
        }
        if (scenario == "link")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetDirectoryName(target)!)!);
            TestSymlinks.CreateDirectorySymbolicLinkOrSkip(Path.GetDirectoryName(target)!, source);
        }

        await vm.ChooseMigrationCommand.ExecuteAsync(null);
        Assert.Equal(source, (await rig.SettingsService.ReadAsync()).GamePath);
        Assert.Equal(scenario is not ("same" or "nested" or "space" or "occupied" or "link"), vm.AwaitingMigration);
        if (scenario == "success")
        {
            var estimate = await service.EstimateAsync(source, target, saved, CancellationToken.None);
            Assert.Contains(FileSizeFormatter.Format(estimate.Bytes), vm.MigrationStatus);
            Assert.Contains(FileSizeFormatter.Format(estimate.Available), vm.MigrationStatus);
        }
        Assert.True(vm.DeleteMigratedFiles);
        if (scenario == "keep") vm.DeleteMigratedFiles = false;
        if (scenario == "copyFailure")
        {
            var parent = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(Path.GetDirectoryName(parent)!);
            File.WriteAllText(parent, "blocked");
        }
        var copied = Path.Combine(target, "bin", "game.exe");
        var originalPresentAtCommit = false;
        rig.Editor.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(rig.Editor.Current) || rig.Editor.Current.GamePath != target) return;
            originalPresentAtCommit = File.Exists(file);
            if (scenario == "changed")
            {
                var previous = File.GetLastWriteTimeUtc(file);
                File.WriteAllText(file, "changed01");
                File.SetLastWriteTimeUtc(file, previous);
            }
            if (scenario == "replaced")
            {
                File.Move(copied, copied + ".bak");
                File.WriteAllText(copied, "replaced1");
            }
            if (scenario == "redirected")
            {
                var folder = Path.GetDirectoryName(copied)!;
                Directory.Move(folder, folder + ".bak");
                TestSymlinks.CreateDirectorySymbolicLinkOrSkip(folder, Path.GetDirectoryName(file)!);
            }
        };
        if (scenario == "running") ctx.Backend.FindRunningGameResult = ["game.exe"];
        if (scenario == "corrupt") File.WriteAllText(file, "987654321");
        if (scenario == "save")
        {
            File.Delete(data.GameSettingsPath);
            Directory.CreateDirectory(data.GameSettingsPath);
        }
        if (scenario == "interrupt")
        {
            using var stop = new CancellationTokenSource();
            var plan = await service.EstimateAsync(source, target, saved, stop.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.MoveAsync(plan, saved,
                _ => stop.Cancel(), () => Task.FromResult(true), () => Task.FromResult(true), stop.Token));
        }
        else if (scenario == "cancel") vm.CancelMigrationCommand.Execute(null);
        else await vm.ConfirmMigrationCommand.ExecuteAsync(null);

        Assert.False(ctx.Shell.IsBusy);
        Assert.Equal(scenario is not ("success" or "empty"), File.Exists(file));
        if (scenario != "empty") Assert.Equal("private", File.ReadAllText(personal));
        if (scenario is "success" or "keep" or "empty" or "changed" or "replaced" or "redirected")
        {
            Assert.True(originalPresentAtCommit);
            Assert.Equal(scenario != "empty", Directory.Exists(source));
            Assert.Equal(scenario == "keep", File.Exists(Path.Combine(source, "StreamingAssets", "extra.bin")));
            if (scenario is "changed" or "replaced" or "redirected")
            {
                Assert.Contains(Path.Combine("bin", "game.exe"), vm.MigrationStatus);
                Assert.Equal(scenario == "changed" ? "changed01" : "123456789", File.ReadAllText(file));
            }
            Assert.Equal(target, (await rig.SettingsService.ReadAsync()).GamePath);
            Assert.Equal(LocalInstallationStateKind.Valid, (await store.ReadAsync(target)).Kind);
            Assert.Equal(scenario == "replaced" ? "replaced1" : "123456789", File.ReadAllText(copied));
            Assert.Equal("download", File.ReadAllText(Path.Combine(target, "StreamingAssets", "extra.bin")));
            Assert.False(File.Exists(Path.Combine(target, "personal.txt")));
        }
        else
        {
            Assert.Equal(source, rig.Editor.Current.GamePath);
            if (scenario == "occupied") Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "keep")));
            else if (scenario != "same") Assert.False(Directory.Exists(target));
            if (scenario is "save" or "corrupt" or "interrupt")
                Assert.Empty(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(target)!));
        }
    }
}
