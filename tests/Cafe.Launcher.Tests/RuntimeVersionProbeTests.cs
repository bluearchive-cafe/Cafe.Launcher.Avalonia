using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class RuntimeVersionProbeTests
{
    [Fact]
    public async Task ProbeAsync_WhenRuntimeResponds_ReturnsParsedVersion()
    {
        var dotnetPath = FindDotnet();
        Assert.SkipUnless(dotnetPath is not null, "needs a dotnet executable on PATH");

        var result = await RuntimeVersionProbe.ProbeAsync(
            dotnetPath!,
            "--version",
            TimeSpan.FromSeconds(60));

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Version);
        Assert.Matches("""\d+(\.\d+)+""", result.Version);
    }

    [Fact]
    public async Task ProbeAsync_WhenExecutableDoesNotExist_ReturnsNull()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), "cafe-launcher-probe-missing", "umu-run");

        var result = await RuntimeVersionProbe.ProbeAsync(
            missingPath,
            "--version",
            TimeSpan.FromSeconds(30));

        Assert.Equal(RuntimeProbeFailureKind.ProcessStartFailed, result.FailureKind);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ProbeAsync_WhenProcessExitsNonZero_ReturnsNull()
    {
        var dotnetPath = FindDotnet();
        Assert.SkipUnless(dotnetPath is not null, "needs a dotnet executable on PATH");

        // dotnet muxer 遇到未知命令时会直接以退出码 1 退出且不触碰文件系统，
        // 可作为损坏的 "umu-run --version" 的确定性替代品。
        var result = await RuntimeVersionProbe.ProbeAsync(
            dotnetPath!,
            "this-is-not-a-dotnet-command",
            TimeSpan.FromSeconds(60));

        Assert.Equal(RuntimeProbeFailureKind.NonZeroExit, result.FailureKind);
        Assert.NotEqual(0, result.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(result.StandardError));
    }

    [Fact]
    public async Task ProbeAsync_WhenTimeoutElapses_ReturnsNullInsteadOfHanging()
    {
        using var tempDir = TestDirectory.Create();
        string hangingExecutable;
        if (OperatingSystem.IsWindows())
        {
            hangingExecutable = Path.Combine(tempDir, "hang.cmd");
            await File.WriteAllTextAsync(hangingExecutable, "@echo off\r\nping -n 30 127.0.0.1 >nul\r\n");
        }
        else
        {
            hangingExecutable = Path.Combine(tempDir, "hang.sh");
            await File.WriteAllTextAsync(hangingExecutable, "#!/bin/sh\nsleep 30\n");
            File.SetUnixFileMode(
                hangingExecutable,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // 使用不会自行退出的子进程覆盖超时路径，避免用快速探测（如 "dotnet --version"）
        // 与极短超时预算产生竞态。
        var result = await RuntimeVersionProbe.ProbeAsync(
            hangingExecutable,
            "--version",
            TimeSpan.FromMilliseconds(200));

        Assert.Equal(RuntimeProbeFailureKind.TimedOut, result.FailureKind);
    }

    [Fact]
    public void ParseVersion_WithDottedVersionInFirstLine_ExtractsVersionToken()
    {
        Assert.Equal("1.4.4", RuntimeVersionProbe.ParseVersion("umu-launcher 1.4.4\n", ""));
        Assert.Equal("9.0", RuntimeVersionProbe.ParseVersion("wine-9.0\n", ""));
    }

    [Fact]
    public void ParseVersion_WhenOutputHasNoVersionToken_KeepsTheWholeFirstLine()
    {
        Assert.Equal("some custom runtime build", RuntimeVersionProbe.ParseVersion("some custom runtime build\n", ""));
    }

    [Fact]
    public void ParseVersion_WithBothOutputStreams_PrefersStdoutAndFallsBackToStderr()
    {
        Assert.Equal("10.0", RuntimeVersionProbe.ParseVersion("", "wine-10.0\n"));
        Assert.Null(RuntimeVersionProbe.ParseVersion("", ""));
    }

    [Fact]
    public void Describe_WithNonZeroProbeEvidence_IncludesCommandExitCodeAndStderr()
    {
        var result = new RuntimeProbeResult(
            RuntimeProbeFailureKind.NonZeroExit,
            ExitCode: 17,
            StandardError: "runtime is broken");

        var description = result.Describe("/usr/bin/umu-run", "--version");

        Assert.Contains("Command: \"/usr/bin/umu-run\" --version", description, StringComparison.Ordinal);
        Assert.Contains("ExitCode: 17", description, StringComparison.Ordinal);
        Assert.Contains("StandardError: runtime is broken", description, StringComparison.Ordinal);
    }

    private static string? FindDotnet() =>
        ExecutableLocator.FindInPath(OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
}
