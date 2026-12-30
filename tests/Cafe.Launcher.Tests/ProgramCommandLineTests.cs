using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class ProgramCommandLineTests
{
    [Fact]
    public void ResolveDataRootWithFallback_WhenRootResolutionFails_DegradesToTempRoot()
    {
        var root = Program.ResolveDataRootWithFallback(
            () => throw new IOException("data root is unavailable"));

        Assert.Equal(
            Path.Combine(Path.GetTempPath(), LauncherDataRoot.TempFolderName),
            root.Root);
    }

    [Fact]
    public void ResolveDataRootWithFallback_WhenRootResolutionSucceeds_UsesTheResolvedRoot()
    {
        using var directory = TestDirectory.Create();
        var expected = new LauncherDataRoot(directory.Sub("data"));

        var root = Program.ResolveDataRootWithFallback(() => expected);

        Assert.Equal(expected.Root, root.Root);
    }

    [Fact]
    public void ResolveDataRootAndReportStore_WhenRootResolutionFails_DegradesToTempRoot()
    {
        // 守卫：数据根解析失败不得在崩溃处理就位前逸出 Main；
        // 快照存储退化为临时根，报告路径仍然可用。
        var (root, store) = Program.ResolveDataRootAndReportStore(
            () => throw new IOException("data root is unavailable"));

        Assert.Equal(
            Path.Combine(Path.GetTempPath(), LauncherDataRoot.TempFolderName),
            root.Root);
        Assert.Equal(LauncherProfiles.BlueArchiveJapan.RuntimeId, root.GameId);
        Assert.Equal(root.CrashReportsDirectory, store.PrimaryDirectory);
    }

    [Fact]
    public void ResolveDataRootAndReportStore_WhenRootResolutionSucceeds_UsesTheResolvedRoot()
    {
        using var directory = TestDirectory.Create();
        var expected = new LauncherDataRoot(directory.Sub("data"));

        var (root, store) = Program.ResolveDataRootAndReportStore(() => expected);

        Assert.Equal(expected.Root, root.Root);
        Assert.Equal(expected.CrashReportsDirectory, store.PrimaryDirectory);
    }

    [Fact]
    public void TryHandleCommandLine_WhenVersionRequested_WritesVersionAndExits()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var handled = Program.TryHandleCommandLine(["--version"], output);

        Assert.True(handled);
        Assert.False(string.IsNullOrWhiteSpace(output.ToString()));
    }

    [Fact]
    public void TryHandleCommandLine_WhenArgumentIsUnknown_DoesNotHandleIt()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var handled = Program.TryHandleCommandLine(["--unknown"], output);

        Assert.False(handled);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public void TryHandleCommandLine_WhenLaunchGameRequested_DoesNotSwallowIt()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var handled = Program.TryHandleCommandLine([Program.LaunchGameArgument], output);

        // --launch-game 必须进入正常启动路径，不能被短路的命令行输出吞掉。
        Assert.False(handled);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public void HasLaunchGameArgument_WithMixedArguments_MatchesExactArgumentOnly()
    {
        Assert.True(Program.HasLaunchGameArgument([Program.LaunchGameArgument]));
        Assert.True(Program.HasLaunchGameArgument(["--other", Program.LaunchGameArgument]));
        Assert.False(Program.HasLaunchGameArgument([]));
        Assert.False(Program.HasLaunchGameArgument(["--launch-games"]));
        Assert.False(Program.HasLaunchGameArgument(["--Launch-Game"]));
        Assert.False(Program.HasLaunchGameArgument(["launch-game"]));
    }

    [Fact]
    public void DetectFirstLaunch_RequiresBothSettingsFilesToBeMissing()
    {
        using var directory = TestDirectory.Create();
        var root = directory.DataRoot;

        Assert.True(Program.DetectFirstLaunch(root));

        Directory.CreateDirectory(Path.GetDirectoryName(root.GameSettingsPath)!);
        File.WriteAllText(root.GameSettingsPath, """{"schemaVersion":1,"gamePath":"D:\\Game"}""");
        Assert.False(Program.DetectFirstLaunch(root));

        File.Delete(root.GameSettingsPath);
        File.WriteAllText(root.SettingsPath, """{"schemaVersion":1}""");
        Assert.False(Program.DetectFirstLaunch(root));

        File.WriteAllText(root.GameSettingsPath, """{"schemaVersion":1}""");
        Assert.False(Program.DetectFirstLaunch(root));
    }

    [Fact]
    public void ResolveProcessDataRoot_BindsActiveGameIdForFirstLaunchDetection()
    {
        var root = Program.ResolveProcessDataRoot();

        Assert.Equal(LauncherProfiles.BlueArchiveJapan.RuntimeId, root.GameId);
        _ = Program.DetectFirstLaunch(root);
    }
}
