using System.Text.RegularExpressions;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 发布元数据的唯一读取点：<c>VersionPrefix</c> 是版本号在本仓库中的唯一声明处，
/// 发布说明标题（<see cref="ReleaseChangelogContractTests"/>）与发布横幅文件名
/// （<see cref="ReleaseBannerContractTests"/>）均由此派生，确保两条契约对当前版本的认定始终一致。
/// </summary>
internal static class ProjectMetadata
{
    /// <summary>读取项目文件中声明的版本号（csproj 中的 <c>VersionPrefix</c>）。</summary>
    internal static string ReadVersionPrefix()
    {
        var project = File.ReadAllText(
            TestRepository.FromRepositoryRoot("src/Cafe.Launcher/Cafe.Launcher.csproj"));
        var match = Regex.Match(project, "<VersionPrefix>([^<]+)</VersionPrefix>");

        Assert.True(match.Success, "Cafe.Launcher.csproj must declare <VersionPrefix>.");
        return match.Groups[1].Value;
    }
}
