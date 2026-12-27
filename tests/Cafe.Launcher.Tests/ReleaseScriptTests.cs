using System.Diagnostics;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class ReleaseScriptTests
{
    [Fact]
    public async Task ReleaseVersion_CommitOnlyCommitsReleaseFilesAndSkipsWhenUnchanged()
    {
        using var directory = TestDirectory.Create();
        var helper = TestRepository.FromRepositoryRoot("scripts/ReleaseVersion.ps1");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $PSNativeCommandUseErrorActionPreference = $false
            . '{{helper}}'
            git init -b main repo | Out-Null
            git -C repo config user.name 'Release Test'
            git -C repo config user.email 'test@example.invalid'
            Set-Content repo/version.txt '1.0.0'
            Set-Content repo/notes.txt 'keep'
            git -C repo add version.txt notes.txt
            git -C repo commit -m init | Out-Null

            # Unrelated file is already staged by the developer: release commit must not include it.
            Set-Content repo/notes.txt 'staged by user'
            git -C repo add notes.txt
            Set-Content repo/version.txt '1.0.1'
            $first = Commit-ReleaseVersionFiles -Repository repo -CommitMessage 'bump' -RelativePaths @('version.txt')
            if ($first -ne 'committed') { throw "Expected committed, got $first" }
            $uncommittedNotes = git -C repo diff --cached --name-only
            if ($uncommittedNotes -ne 'notes.txt') { throw "Staged user file was lost or committed: $uncommittedNotes" }

            $second = Commit-ReleaseVersionFiles -Repository repo -CommitMessage 'bump' -RelativePaths @('version.txt')
            if ($second -ne 'already-committed') { throw "Expected already-committed, got $second" }
            exit 0
            """;

        var (exitCode, stdout, stderr) = await RunPwshScriptAsync(script);
        Assert.True(exitCode == 0, $"Exit={exitCode}\n{stdout}\n{stderr}");
    }

    [Fact]
    public async Task ReleaseVersion_ComputesSemVerStampsArchAndValidatesChangelog()
    {
        using var directory = TestDirectory.Create();
        var helper = TestRepository.FromRepositoryRoot("scripts/ReleaseVersion.ps1");
        var pkgbuild = Path.Combine(directory.Path, "PKGBUILD");
        var srcinfo = Path.Combine(directory.Path, ".SRCINFO");
        var changelog = Path.Combine(directory.Path, "CHANGELOG_RELEASE.md");

        await File.WriteAllTextAsync(pkgbuild,
            "_realver=1.6.1\npkgver=1.6.1\npkgrel=2\nsource=(\"$pkgname-source::git+https://example.git#tag=v$_realver\")\n",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(srcinfo,
            "pkgbase = cafe-launcher\n\tpkgver = 1.6.1\n\tpkgrel = 2\n\tsource = cafe-launcher-source::git+https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia.git#tag=v1.6.1\n",
            TestContext.Current.CancellationToken);

        var script = $$"""
            $ErrorActionPreference = 'Stop'
            . '{{helper}}'
            if ((Resolve-ReleaseVersion -CurrentVersion '1.6.1' -VersionBump 'patch') -ne '1.6.2') { throw 'patch failed' }
            if ((Resolve-ReleaseVersion -CurrentVersion '1.6.1-beta.2' -VersionBump 'minor') -ne '1.7.0') { throw 'minor failed' }
            if ((Resolve-ReleaseVersion -CurrentVersion '1.6.1' -VersionBump '1.6.1-rc.1') -ne '1.6.1-rc.1') { throw 'explicit failed' }
            if ((ConvertTo-ArchPackageVersion '1.6.1-beta.2') -ne '1.6.1beta.2') { throw 'arch semver failed' }

            foreach ($testVersion in @('v2.0.0-beta.1', '2.0.0-alpha', '2.0.0-RC.2')) {
                if (-not (Test-ReleasePrereleaseVersion $testVersion)) { throw "expected prerelease: $testVersion" }
            }
            foreach ($stableVersion in @('v2.0.0', '2.0.0-nexon', '2.0.0-fix', '2.0.0+build-1')) {
                if (Test-ReleasePrereleaseVersion $stableVersion) { throw "expected stable: $stableVersion" }
            }

            Set-ArchPackageVersion -Version '1.6.2-beta.1' -PkgbuildPath '{{pkgbuild}}' -SrcinfoPath '{{srcinfo}}'
            $pkg = Get-Content -Raw '{{pkgbuild}}'
            $info = Get-Content -Raw '{{srcinfo}}'
            if ($pkg -notmatch '_realver=1\.6\.2-beta\.1' -or $pkg -notmatch 'pkgver=1\.6\.2beta\.1' -or $pkg -notmatch 'pkgrel=1') { throw "PKGBUILD mismatch:`n$pkg" }
            if ($info -notmatch 'pkgver = 1\.6\.2beta\.1' -or $info -notmatch 'pkgrel = 1' -or $info -notmatch '#tag=v1\.6\.2-beta\.1') { throw "SRCINFO mismatch:`n$info" }

            # Same version keeps pkgrel; missing heading fails.
            Set-ArchPackageVersion -Version '1.6.2-beta.1' -PkgbuildPath '{{pkgbuild}}' -SrcinfoPath '{{srcinfo}}'
            Set-Content -LiteralPath '{{changelog}}' -Value "## v1.6.2-beta.1`nnotes"
            $notes = Assert-ReleaseChangelog -ChangelogPath '{{changelog}}' -NewVersion '1.6.2-beta.1'
            try {
                Assert-ReleaseChangelog -ChangelogPath '{{changelog}}' -NewVersion '9.9.9' | Out-Null
                throw 'Expected missing heading to throw'
            } catch {
                if ($_.Exception.Message -notmatch 'does not contain the expected heading') { throw }
            }
            exit 0
            """;

        var (exitCode, stdout, stderr) = await RunPwshScriptAsync(script);
        Assert.True(exitCode == 0, $"Exit={exitCode}\n{stdout}\n{stderr}");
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

        Assert.Contains("Assert-ReleaseChangelog", script, StringComparison.Ordinal);
        Assert.Contains("Copy-Item \"CHANGELOG_RELEASE.md\" \"changelog.md\"", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("New-ReleaseChangelog", script, StringComparison.Ordinal);
        Assert.DoesNotContain("New-ReleaseChangelog", workflow, StringComparison.Ordinal);
        Assert.Contains("Test-ReleasePrereleaseVersion -Version $tagName", script, StringComparison.Ordinal);
        Assert.Contains("Test-ReleasePrereleaseVersion -Version $env:Release_Tag", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("contains(github.ref_name, '-')", workflow, StringComparison.Ordinal);

        // actions/checkout defaults to clean: true, so checking out after downloading release
        // artifacts wipes artifacts/distribution and changelog*.md before action-gh-release runs.
        var checkoutIndex = workflow.IndexOf("      - name: Checkout release channel helper", StringComparison.Ordinal);
        var downloadIndex = workflow.IndexOf("      - name: Download platform packages", StringComparison.Ordinal);
        Assert.True(checkoutIndex >= 0 && downloadIndex > checkoutIndex,
            "Release job must check out before downloading artifacts so actions/checkout does not wipe staged release files.");
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunPwshScriptAsync(string command)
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
        foreach (var key in startInfo.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            startInfo.Environment.Remove(key);
        }
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        startInfo.Environment["GIT_ALLOW_PROTOCOL"] = "file";

        using var process = Process.Start(startInfo)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        return (process.ExitCode, await stdoutTask, await stderrTask);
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
