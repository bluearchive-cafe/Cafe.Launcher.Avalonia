using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Tests;

public sealed class UpdateHelperCommandTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly Regex UpdaterAssemblyName = new(
        @"<AssemblyName>(?<name>[^<]+)</AssemblyName>",
        RegexOptions.Compiled);

    /// <summary>
    /// helper 的文件名是同一条字面量链：启动器在自己旁边找
    /// <see cref="UpdateHelperCommand.HelperExecutableName"/>，updater 工程按 AssemblyName 产出它，
    /// win-x64 打包步骤把它放进同一个目录。任何一环脱钩都不会编译失败，只会让每台 Windows
    /// 机器都失去应用内更新——静默退化成发布页，比报错更难发现。
    /// </summary>
    [Fact]
    public void HelperExecutableName_MatchesTheUpdaterProjectAndTheWindowsPackagingStep()
    {
        var updaterProject = File.ReadAllText(
            TestRepository.FromRepositoryRoot("src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"));
        var distributionScript = File.ReadAllText(
            TestRepository.FromRepositoryRoot("scripts/Build-Distribution.ps1"));
        var assemblyName = AssemblyNameOf(updaterProject);

        Assert.Equal(UpdateHelperCommand.HelperExecutableName, $"{assemblyName}.exe");
        Assert.Contains(
            "src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj",
            distributionScript,
            StringComparison.Ordinal);
        // helper 只随 win-x64 包发布，且落到与启动器同一份发布目录里——IsAvailable 找的就是那里。
        Assert.Contains("if ($rid -eq \"win-x64\")", distributionScript, StringComparison.Ordinal);
        Assert.Contains(
            "Invoke-Checked \"dotnet\" @(\"publish\", $updaterProject, \"-c\", \"Release\", \"-r\", \"win-x64\", \"-o\", $publishDir)",
            distributionScript,
            StringComparison.Ordinal);
        // 安装版收编整份发布目录，因此 helper 也随安装包落地。
        Assert.Contains(
            "Source: \"{#PUBLISH_GLOB}\"",
            File.ReadAllText(TestRepository.FromRepositoryRoot("installer/windows/Cafe.Launcher.iss")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsRelease_PublishesNativeAotExecutablesBeforePackagingBothWindowsArtifacts()
    {
        foreach (var projectPath in new[]
        {
            "src/Cafe.Launcher/Cafe.Launcher.csproj",
            "src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"
        })
        {
            var project = XDocument.Load(TestRepository.FromRepositoryRoot(projectPath));
            var release = Assert.Single(project.Root!.Elements("PropertyGroup"),
                group => (string?)group.Attribute("Condition") == "'$(Configuration)' == 'Release'");
            var publishAot = Assert.Single(release.Elements("PublishAot"));
            Assert.Equal("true", publishAot.Value);
            Assert.Equal("'$(RuntimeIdentifier)' == 'win-x64'", (string?)publishAot.Attribute("Condition"));
        }

        var workflow = File.ReadAllText(TestRepository.FromRepositoryRoot(".github/workflows/release.yml"));
        var windowsPackages = workflow.Split("      - name: Build Windows packages", StringSplitOptions.None)[1]
            .Split("      - name: Upload Windows packages", StringSplitOptions.None)[0];
        Assert.Matches(
            @"(?s)Build-Distribution\.ps1 -Rids win-x64.*New-WindowsInstaller\.ps1",
            windowsPackages);
    }

    private static string AssemblyNameOf(string projectFile)
    {
        var match = UpdaterAssemblyName.Match(projectFile);
        Assert.True(match.Success, "Cafe.Launcher.Updater.csproj 必须声明 <AssemblyName>。");
        return match.Groups["name"].Value;
    }

    [Fact]
    public void UpdaterCore_IsSharedThroughProjectReferencesInsteadOfSourceLinks()
    {
        var appReferences = ProjectReferencesOf(
            "src/Cafe.Launcher/Cafe.Launcher.csproj");
        var updaterReferences = ProjectReferencesOf(
            "src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj");
        var testProjectPath = TestRepository.FromRepositoryRoot(
            "tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj");
        var testProject = XDocument.Load(testProjectPath);
        var testReferences = ProjectReferencesOf(
            "tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj");

        Assert.Contains(
            @"..\Cafe.Launcher.Updater.Core\Cafe.Launcher.Updater.Core.csproj",
            appReferences);
        Assert.Contains(
            @"..\Cafe.Launcher.Updater.Core\Cafe.Launcher.Updater.Core.csproj",
            updaterReferences);
        Assert.Contains(
            @"..\..\src\Cafe.Launcher.Updater.Core\Cafe.Launcher.Updater.Core.csproj",
            testReferences);

        var productionSourceLinks = testProject
            .Descendants("Compile")
            .Select(element => element.Attribute("Include")?.Value)
            .OfType<string>()
            .Where(include => include.Contains(
                @"src\Cafe.Launcher.Updater\",
                StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Empty(productionSourceLinks);
    }

    private static string[] ProjectReferencesOf(string projectRelativePath) =>
        XDocument
            .Load(TestRepository.FromRepositoryRoot(projectRelativePath))
            .Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .OfType<string>()
            .ToArray();

    [Fact]
    public void AppImageHelperExecutableName_MatchesTheUpdaterProjectAndTheAppImagePackagingStep()
    {
        var project = File.ReadAllText(
            TestRepository.FromRepositoryRoot("src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"));
        var script = File.ReadAllText(TestRepository.FromRepositoryRoot("scripts/Build-Distribution.ps1"));

        Assert.Equal(UpdateHelperCommand.LinuxHelperExecutableName, AssemblyNameOf(project));
        Assert.Contains($"$appImageHelper = Join-Path $appBinDir \"{UpdateHelperCommand.LinuxHelperExecutableName}\"",
            script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LauncherUpdateTarget.WindowsInstaller, "installer")]
    [InlineData(LauncherUpdateTarget.WindowsPortable, "portable")]
    [InlineData(LauncherUpdateTarget.LinuxAppImage, "appimage")]
    public void ModeName_MapsSupportedTargets(LauncherUpdateTarget target, string expected)
    {
        Assert.Equal(expected, UpdateHelperCommand.ModeName(target));
    }

    [Theory]
    [InlineData(LauncherUpdateTarget.ExternalDownload)]
    public void ModeName_WhenTargetHasNoApplyMode_Throws(LauncherUpdateTarget target)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateHelperCommand.ModeName(target));
    }

    [Theory]
    [InlineData(LauncherUpdateTarget.WindowsInstaller)]
    [InlineData(LauncherUpdateTarget.WindowsPortable)]
    [InlineData(LauncherUpdateTarget.LinuxAppImage)]
    public void BuildArguments_RoundTripsThroughTheHelperParser(LauncherUpdateTarget target)
    {
        var installDirectory = OperatingSystem.IsWindows() ? @"C:\opt\app" : "/opt/app";
        var arguments = UpdateHelperCommand.BuildArguments(
            target,
            packagePath: "/opt/downloads/pkg",
            installDirectory: installDirectory,
            executableName: "Cafe.Launcher.exe",
            parentProcessId: 4242,
            expectedSha256: Sha,
            logPath: "/opt/data/update-apply.log");

        Assert.Equal(UpdaterArguments.ApplyCommand, arguments[0]);
        Assert.Equal(
            UpdaterArguments.CurrentProtocolVersion.ToString(CultureInfo.InvariantCulture),
            arguments[Array.IndexOf(arguments, UpdaterArguments.ProtocolVersionOption) + 1]);
        Assert.True(UpdaterArguments.TryParse(arguments, out var parsed, out var error), error);
        Assert.NotNull(parsed);
        Assert.Equal(UpdateHelperCommand.ModeName(target), parsed!.Mode.ToString().ToLowerInvariant());
        Assert.Equal("/opt/downloads/pkg", parsed.PackagePath);
        Assert.Equal(installDirectory, parsed.InstallDirectory);
        Assert.Equal("Cafe.Launcher.exe", parsed.ExecutableName);
        Assert.Equal(4242, parsed.ParentProcessId);
        Assert.Equal(Sha, parsed.ExpectedSha256);
        Assert.Equal("/opt/data/update-apply.log", parsed.LogPath);
    }
}
