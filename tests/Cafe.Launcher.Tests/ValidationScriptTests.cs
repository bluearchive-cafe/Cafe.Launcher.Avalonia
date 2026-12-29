using System.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class ValidationScriptTests
{
    [Fact]
    public async Task PackageLockSnapshot_RestoresPreVerifyBytes_WhenRidRestoreRewritesOrFails()
    {
        using var directory = TestDirectory.Create();
        var src = Path.Combine(directory.Path, "src", "Demo");
        var obj = Path.Combine(directory.Path, "obj", "Demo");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(obj);

        var lockPath = Path.Combine(src, "packages.lock.json");
        var objLockPath = Path.Combine(obj, "packages.lock.json");
        var originalBytes = "{\"dependencies\":{\"net10.0\":{}}}\n"u8.ToArray();
        await File.WriteAllBytesAsync(lockPath, originalBytes, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(objLockPath, "{\"dependencies\":{}}", TestContext.Current.CancellationToken);

        var helper = TestRepository.FromRepositoryRoot("scripts/PackageLockSnapshot.ps1");
        var objRoot = Path.Combine(directory.Path, "obj");
        var lines = new[]
        {
            "$ErrorActionPreference = 'Stop'",
            $". '{helper}'",
            $"$snapshot = Save-PackageLockSnapshot -RootDirectories @('{src}', '{objRoot}')",
            $"Set-Content -LiteralPath '{lockPath}' -Value '{{\"dependencies\":{{\"net10.0/win-x64\":{{}}}}}}' -Encoding utf8",
            "try { exit 7 } finally { Restore-PackageLockSnapshot -Snapshot $snapshot }",
        };
        var command = string.Join('\n', lines);

        var (exitCode, stdout, stderr) = await RunPwshAsync(command);
        Assert.True(exitCode == 7, $"Expected the failing exit code to survive finally. Exit={exitCode}\n{stdout}\n{stderr}");
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(lockPath, TestContext.Current.CancellationToken));
        Assert.Equal("{\"dependencies\":{}}", await File.ReadAllTextAsync(objLockPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void VerifyAndCoverageScripts_GuardDeveloperWorkflowSideEffects()
    {
        var verify = File.ReadAllText(TestRepository.FromRepositoryRoot("verify.ps1"));
        var finallyIndex = verify.IndexOf("finally", StringComparison.Ordinal);
        var restoreIndex = verify.IndexOf("Restore-PackageLockSnapshot -Snapshot $lockSnapshot", StringComparison.Ordinal);
        Assert.True(finallyIndex >= 0 && restoreIndex > finallyIndex, "verify.ps1 must restore the lock snapshot inside finally.");
        Assert.Contains("src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj", verify, StringComparison.Ordinal);
        Assert.Contains("dotnet publish $updaterProject -c Release -r $releaseRid", verify, StringComparison.Ordinal);
        Assert.Contains("Cafe.Launcher.Updater.exe", verify, StringComparison.Ordinal);

        var coverage = File.ReadAllText(TestRepository.FromRepositoryRoot("coverage.ps1"));
        var baselineGate = coverage.IndexOf("if ($IsWindows) {", StringComparison.Ordinal);
        var baselineCheck = coverage.IndexOf("if ($lineRatio -lt $lineBaseline -or $branchRatio -lt $branchBaseline)", StringComparison.Ordinal);
        Assert.True(baselineGate >= 0 && baselineCheck > baselineGate, "coverage.ps1 must enforce ratchet baselines only on Windows.");
    }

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
