using System.Diagnostics;
using System.Text.Json;

namespace Cafe.Launcher.Tests;

public sealed class DeveloperExperienceContractTests
{
    [Fact]
    public async Task GetFailedTestMethods_ReturnsDistinctFailingMethodsAndSkipsPassedOrMissingReports()
    {
        using var directory = TestDirectory.Create();
        var trxPath = Path.Combine(directory.Path, "Unit.trx");
        const string trx = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <TestDefinitions>
                <UnitTest name="Ns.DemoTests.First_Fails" id="id-1">
                  <TestMethod codeBase="Demo.dll" className="Ns.DemoTests" name="First_Fails" />
                </UnitTest>
                <UnitTest name="Ns.DemoTests.Second_Passes" id="id-2">
                  <TestMethod codeBase="Demo.dll" className="Ns.DemoTests" name="Second_Passes" />
                </UnitTest>
                <UnitTest name="Ns.DemoTests.Theory_CaseA" id="id-3">
                  <TestMethod codeBase="Demo.dll" className="Ns.DemoTests" name="Theory_Case" />
                </UnitTest>
                <UnitTest name="Ns.DemoTests.Theory_CaseB" id="id-4">
                  <TestMethod codeBase="Demo.dll" className="Ns.DemoTests" name="Theory_Case" />
                </UnitTest>
              </TestDefinitions>
              <Results>
                <UnitTestResult testId="id-1" outcome="Failed" />
                <UnitTestResult testId="id-2" outcome="Passed" />
                <UnitTestResult testId="id-3" outcome="Failed" />
                <UnitTestResult testId="id-4" outcome="NotExecuted" />
              </Results>
            </TestRun>
            """;
        await File.WriteAllTextAsync(trxPath, trx, TestContext.Current.CancellationToken);

        var command = $"$ErrorActionPreference = 'Stop'; . '{TestRepository.FromRepositoryRoot("scripts/TestRerun.ps1")}'; @(Get-FailedTestMethods -TrxPath '{trxPath}') | ConvertTo-Json -Compress";
        var (exitCode, stdout, stderr) = await RunPwshAsync(command);
        Assert.True(exitCode == 0, stderr);
        var methods = JsonSerializer.Deserialize<string[]>(stdout)!;
        Assert.NotNull(methods);

        Assert.Equal(
            ["Ns.DemoTests.First_Fails", "Ns.DemoTests.Theory_Case"],
            methods.Order(StringComparer.Ordinal).ToArray());

        var missing = await RunPwshAsync($"$ErrorActionPreference = 'Stop'; . '{TestRepository.FromRepositoryRoot("scripts/TestRerun.ps1")}'; @(Get-FailedTestMethods -TrxPath '{Path.Combine(directory.Path, "missing.trx")}').Count");
        Assert.Equal("0", missing.StdOut.Trim());
    }

    [Fact]
    public async Task GetFailedTestMethods_AndMethodFilterArguments_HandleTruncatedTrxAndMultipleMethods()
    {
        using var directory = TestDirectory.Create();
        var truncatedPath = Path.Combine(directory.Path, "Truncated.trx");
        await File.WriteAllTextAsync(truncatedPath, "<TestRun><TestDefinitions><UnitTest", TestContext.Current.CancellationToken);

        var scriptPath = TestRepository.FromRepositoryRoot("scripts/TestRerun.ps1");
        var command = $"$ErrorActionPreference = 'Stop'; . '{scriptPath}'; " +
            $"$m = @(Get-FailedTestMethods -TrxPath '{truncatedPath}'); " +
            "$a = Get-MethodFilterArguments -Method @('Ns.A.T1', 'Ns.B.T2', ' '); " +
            "Write-Output (@($m.Count, $a.Count, $a[0], $a[1], $a[2], $a[3]) -join '|')";
        var (exitCode, stdout, stderr) = await RunPwshAsync(command);
        Assert.True(exitCode == 0, stderr);
        var lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("0|4|--filter-method|Ns.A.T1|--filter-method|Ns.B.T2", lines);
    }

    [Fact]
    public void DebugSingleInstanceSuffix_SeparatesDevRunsFromProductionAndOtherDevInstances()
    {
#if DEBUG
        Assert.Equal("_Dev", Program.GetSingleInstanceSuffix());
        Assert.Equal("_Dev_vscode", Program.GetSingleInstanceSuffix("vscode"));
        Assert.Equal("_Dev_worktree_2", Program.GetSingleInstanceSuffix("worktree-2!"));
        Assert.Equal("_Dev", Program.GetSingleInstanceSuffix("  "));
        Assert.NotEqual(string.Empty, Program.GetSingleInstanceSuffix());

        // 生产互斥体名常量本身不得改变，安装器 AppMutex 契约依赖它。
        var source = File.ReadAllText(TestRepository.FromHostRoot("Program.cs"));
        Assert.Contains("private const string MutexName = @\"Local\\Cafe_Launcher_SI\";", source, StringComparison.Ordinal);
#endif
    }

    [Fact]
    public void VsCodeDebugAndTaskConfigs_UseExistingEntrypointsAndBuiltBinaryPath()
    {
        using var launch = JsonDocument.Parse(ReadRepoFile(".vscode/launch.json"));
        var configurations = launch.RootElement.GetProperty("configurations").EnumerateArray().ToArray();
        var launchConfig = configurations.First(c => c.GetProperty("request").GetString() == "launch");
        var relativeProgram = launchConfig.GetProperty("program").GetString()!;
        Assert.Equal(
            Path.GetFullPath(Path.Combine(TestRepository.Root, "src/Cafe.Launcher/bin/Debug/net10.0/Cafe.Launcher.dll")),
            Path.GetFullPath(relativeProgram.Replace("${workspaceFolder}", TestRepository.Root)));

        var programFileName = Path.GetFileName(launchConfig.GetProperty("program").GetString());
        Assert.Equal("Cafe.Launcher.dll", programFileName);
        Assert.Equal("build (launcher)", launchConfig.GetProperty("preLaunchTask").GetString());

        using var tasks = JsonDocument.Parse(ReadRepoFile(".vscode/tasks.json"));
        var taskLabels = tasks.RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("label").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(launchConfig.GetProperty("preLaunchTask").GetString(), taskLabels);
        Assert.Contains("build", taskLabels);
        Assert.Contains("build (updater)", taskLabels);
        Assert.Contains("dev: i18n", taskLabels);
        Assert.Contains("dev: updater", taskLabels);

        // launchSettings.json 必须与 dotnet run 调试保持一致的隔离实例环境变量。
        using var launchSettings = JsonDocument.Parse(ReadRepoFile("src/Cafe.Launcher/Properties/launchSettings.json"));
        var profiles = launchSettings.RootElement.GetProperty("profiles").EnumerateObject().ToArray();
        Assert.NotEmpty(profiles);
        Assert.All(profiles, profile =>
            Assert.True(profile.Value.GetProperty("environmentVariables").TryGetProperty("CAFE_LAUNCHER_DEV_INSTANCE", out _)));
    }

    [Fact]
    public void DevScripts_ExposeUpdaterAndFailedRerunWorkflows()
    {
        var build = ReadRepoFile("build.ps1");
        Assert.Contains("IncludeUpdater", build, StringComparison.Ordinal);
        Assert.Contains("Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj", build, StringComparison.Ordinal);
        Assert.All(build.Split('\n').Where(line => line.Contains(".csproj", StringComparison.Ordinal)),
            line => Assert.DoesNotContain('\\', line));

        var dev = ReadRepoFile("dev.ps1");
        Assert.Contains("'updater'", dev, StringComparison.Ordinal);
        Assert.Contains("*Updater*,*Update*,*SelfUpdate*", dev, StringComparison.Ordinal);

        var test = ReadRepoFile("test.ps1");
        Assert.Contains("-LastFailed", test, StringComparison.Ordinal);
        Assert.Contains("Get-FailedTestMethods", test, StringComparison.Ordinal);
        Assert.Contains("5m", test, StringComparison.Ordinal);
    }

    private static string ReadRepoFile(string relativePath) =>
        File.ReadAllText(TestRepository.FromRepositoryRoot(relativePath));

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunPwshAsync(string command)
    {
        var startInfo = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(command);

        using var process = Process.Start(startInfo)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}
