namespace Cafe.Launcher.Tests;

/// <summary>
/// 校验面向用户的发布说明正文不包含内部开发术语，贡献者向的技术细节应置于末尾折叠附录中。
/// </summary>
public sealed class ReleaseChangelogContractTests
{
    /// <summary>
    /// 仅对贡献者有意义的内部词汇清单，按禁用原因分组，便于后续新增词条时按同一标准判定。
    /// </summary>
    private static readonly string[] InternalTerminology = new[]
    {
        // 审计与工程流程
        "审计",
        "台账",
        "findings",
        "覆盖率",
        "工程质量",
        // 测试内部
        "单元测试",
        "集成测试",
        "测试守卫",
        "回归测试",
        "xUnit",
        "Headless",
        "WaitAsync",
        // 架构与实现
        "模态",
        "AppDomain",
        "Dispatcher",
        "依赖注入",
        "构造期",
        "调用点",
        "重构",
        // 构建流水线
        "workflow",
        "GitHub Actions",
    };

    [Fact]
    public void Changelog_HasSingleVersionHeading_MatchingProjectVersion()
    {
        var headings = Regex.Matches(ReadChangelog(), @"(?m)^## v[^\r\n]+")
            .Select(match => match.Value)
            .ToArray();

        var expected = new[] { $"## v{ProjectMetadata.ReadVersionPrefix()}" };

        Assert.Equal(expected, headings);
    }

    [Fact]
    public void Changelog_UsesUserFacingTerminologyOnly()
    {
        var userFacingNotes = RemoveFoldedTechnicalAppendix(ReadChangelog());

        foreach (var term in InternalTerminology)
        {
            Assert.False(
                userFacingNotes.Contains(term, StringComparison.OrdinalIgnoreCase),
                $"CHANGELOG_RELEASE.md is user-facing: the internal term '{term}' must not appear. See docs/dev/release.md.");
        }
    }

    /// <summary>
    /// 上述术语豁免仅在技术附录保持折叠、位于面向用户的正文之后且不会吞并正文时才成立。
    /// </summary>
    [Fact]
    public void Changelog_TechnicalAppendix_IsOneFoldedBlockAtTheEnd()
    {
        var changelog = ReadChangelog();

        Assert.Equal(1, CountOccurrences(changelog, TechnicalAppendixOpen));
        Assert.Equal(1, CountOccurrences(changelog, TechnicalAppendixClose));

        var openIndex = changelog.IndexOf(TechnicalAppendixOpen, StringComparison.Ordinal);
        var closeIndex = changelog.IndexOf(TechnicalAppendixClose, StringComparison.Ordinal);
        var warningIndex = changelog.IndexOf("> [!WARNING]", StringComparison.Ordinal);

        Assert.True(openIndex > warningIndex, "The folded technical appendix must follow the user-facing notes.");
        Assert.True(
            string.IsNullOrWhiteSpace(changelog[(closeIndex + TechnicalAppendixClose.Length)..]),
            "The folded technical appendix must end the file.");

        var userFacingNotes = changelog[..openIndex];
        Assert.Contains("> [!WARNING]", userFacingNotes, StringComparison.Ordinal);
    }

    private const string TechnicalAppendixOpen = "<details>";
    private const string TechnicalAppendixClose = "</details>";

    private static string RemoveFoldedTechnicalAppendix(string changelog)
    {
        var openIndex = changelog.LastIndexOf(TechnicalAppendixOpen, StringComparison.Ordinal);
        if (openIndex < 0)
        {
            return changelog;
        }

        var closeIndex = changelog.IndexOf(TechnicalAppendixClose, openIndex, StringComparison.Ordinal);
        if (closeIndex < 0)
        {
            return changelog;
        }

        return string.Concat(
            changelog.AsSpan(0, openIndex),
            changelog.AsSpan(closeIndex + TechnicalAppendixClose.Length));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string ReadChangelog() => File.ReadAllText(TestRepository.FromRepositoryRoot("CHANGELOG_RELEASE.md"));

}
