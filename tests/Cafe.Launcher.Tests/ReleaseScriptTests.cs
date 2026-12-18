using System.Diagnostics;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class ReleaseScriptTests
{
    [Fact]
    public void ReleaseScript_SkipsVersionCommitWhenProjectVersionIsAlreadyCommitted()
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("release.ps1"));

        Assert.Contains(
            "git -C $ScriptDir diff --cached --quiet -- @releaseVersionFiles",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Version already committed; using HEAD",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($stagedDiffExitCode -eq 1)",
            script,
            StringComparison.Ordinal);
        Assert.Contains("git commit release version files", script, StringComparison.Ordinal);
        Assert.Contains("\"commit\", \"--only\"", script, StringComparison.Ordinal);
        Assert.EndsWith("exit 0", script.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseScript_UpdatesArchVersionFilesBeforeCreatingTheTag()
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("release.ps1"));

        Assert.Contains("ConvertTo-ArchPackageVersion", script, StringComparison.Ordinal);
        Assert.Contains("_realver=$newVersion", script, StringComparison.Ordinal);
        Assert.Contains("pkgver=$archPackageVersion", script, StringComparison.Ordinal);
        Assert.Contains("#tag=v$newVersion", script, StringComparison.Ordinal);
        Assert.Contains("$ArchPkgbuildRelativePath", script, StringComparison.Ordinal);
        Assert.Contains("$ArchSrcinfoRelativePath", script, StringComparison.Ordinal);
        Assert.Contains("if ($archVersionChanged)", script, StringComparison.Ordinal);
        Assert.Contains("'(?m)^pkgrel=\\S+$', 'pkgrel=1'", script, StringComparison.Ordinal);
        Assert.Contains("\"`tpkgrel = 1\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleasePush_OverwritesOnlyTheExpectedTagAndUpdatesTheBranchAtomically()
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("release.ps1"));
        var preflight = script.IndexOf("Get-ReleasePushArguments", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < script.IndexOf("Write-Step \"Checking release notes\"", StringComparison.Ordinal));
        Assert.Contains("if (-not $SkipPush -and -not $DryRun)", script, StringComparison.Ordinal);
        Assert.Contains("Invoke-External \"git\" $pushArguments", script, StringComparison.Ordinal);

        // 仅在空临时目录的本地仓库之间推送，禁止继承调用者的工作树、索引或远程配置。
        using var directory = TestDirectory.Create();
        var start = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = directory.Path,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-Command",
                """
                $ErrorActionPreference = 'Stop'
                $PSNativeCommandUseErrorActionPreference = $true
                . $env:RELEASE_HELPER
                git init --bare origin.git
                git init -b main local
                git -C local remote add origin (Resolve-Path origin.git).Path
                git -C local config user.name 'Release Test'
                git -C local config user.email 'test@example.invalid'
                git -C local commit --allow-empty -m first
                git -C local tag -a v1 -m first
                $push = Get-ReleasePushArguments -Repository local -TagName v1
                git @push

                try {
                    Get-ReleasePushArguments -Repository local -TagName v1
                    throw 'Expected a tag conflict'
                } catch {
                    if ($_.Exception.Message -notlike '*Remote tag v1 already exists*') { throw }
                }
                $first = git -C local rev-parse HEAD
                $push = Get-ReleasePushArguments -Repository local -TagName v1 -Force
                git -C local commit --allow-empty -m second
                git -C local tag -f -a v1 -m second
                $second = git -C local rev-parse HEAD
                $tag = git -C local rev-parse refs/tags/v1

                # Another publisher has changed the tag since preflight.
                git -C origin.git update-ref refs/tags/v1 $first
                function Assert-RejectedPush($arguments, $branch, $remoteTag) {
                    $PSNativeCommandUseErrorActionPreference = $false
                    git @arguments
                    if ($LASTEXITCODE -eq 0) { throw 'Expected a rejected push' }
                    if ((git -C origin.git rev-parse refs/heads/main) -ne $branch) { throw 'Branch changed' }
                    if ((git -C origin.git rev-parse refs/tags/v1) -ne $remoteTag) { throw 'Tag changed' }
                }
                Assert-RejectedPush $push $first $first
                $retry = Get-ReleasePushArguments -Repository local -TagName v1 -Force
                git @retry
                if ((git -C origin.git rev-parse refs/heads/main) -ne $second) { throw 'Branch did not advance' }
                if ((git -C origin.git rev-parse refs/tags/v1) -ne $tag) { throw 'Wrong tag object' }

                # The lease for the tag must never allow rewinding main.
                git -C local branch old $first
                git -C local switch old
                git -C local branch -M main
                git -C local tag -f -a v1 -m third
                $rewind = Get-ReleasePushArguments -Repository local -TagName v1 -Force
                Assert-RejectedPush $rewind $second $tag
                exit 0
                """
            }
        };
        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
        }
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(directory.Path, "empty.gitconfig");
        start.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        start.Environment["RELEASE_HELPER"] = TestRepository.FromRepositoryRoot("scripts/ReleasePush.ps1");
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (OperatingSystem.IsWindows())
        {
            // Git 在 Windows 上把对象文件标为只读，恢复属性后交由 TestDirectory 统一回收。
            foreach (var file in Directory.EnumerateFiles(directory.Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }

        Assert.True(process.ExitCode == 0, $"{await stdout}\n{await stderr}");
    }

    [Fact]
    public void Release_RequiresMaintainedChangelog()
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("release.ps1"));
        var workflow = File.ReadAllText(TestRepository.FromRepositoryRoot(".github/workflows/release.yml"));

        Assert.Contains("Get-Content -LiteralPath $ChangelogFile -Raw", script, StringComparison.Ordinal);
        Assert.Contains("does not contain the expected heading", script, StringComparison.Ordinal);
        Assert.Contains("Copy-Item \"CHANGELOG_RELEASE.md\" \"changelog.md\"", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("New-ReleaseChangelog", script, StringComparison.Ordinal);
        Assert.DoesNotContain("New-ReleaseChangelog", workflow, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("build.ps1")]
    [InlineData("test.ps1")]
    [InlineData("coverage.ps1")]
    [InlineData("verify.ps1")]
    public void ValidationScripts_ProjectArgumentsUseCrossPlatformSeparators(string fileName)
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot(fileName));
        var projectLines = script.Split('\n').Where(line => line.Contains(".csproj", StringComparison.Ordinal));
        Assert.NotEmpty(projectLines);
        Assert.All(projectLines, line => Assert.DoesNotContain('\\', line));
    }

    [Fact]
    public void VerifyScript_RestoresTheReleaseRuntimeForTheCurrentHost()
    {
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("verify.ps1"));

        Assert.Contains("if ($IsWindows)", script, StringComparison.Ordinal);
        Assert.Contains("elseif ($IsMacOS)", script, StringComparison.Ordinal);
        Assert.Contains("'linux-x64'", script, StringComparison.Ordinal);
        Assert.Contains("-r $releaseRid", script, StringComparison.Ordinal);
        Assert.DoesNotContain("-r win-x64", script, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseChangelog_BannerWhenPresent_UsesTaggedSourceRepository()
    {
        var changelog = File.ReadAllText(TestRepository.FromRepositoryRoot("CHANGELOG_RELEASE.md"));
        var bannerReferences = changelog
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("/docs/assets/release-banners/", StringComparison.Ordinal))
            .ToArray();

        Assert.All(bannerReferences, reference => Assert.Contains(
            "https://raw.githubusercontent.com/bluearchive-cafe/Cafe.Launcher.Avalonia/v",
            reference,
            StringComparison.Ordinal));
        Assert.DoesNotContain("/releases/download/", changelog, StringComparison.Ordinal);
    }

}
