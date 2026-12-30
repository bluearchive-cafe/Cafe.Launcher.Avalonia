using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class VersionComparerTests
{
    [Theory]
    [InlineData("1.7.3", "1.7.2", 1)]
    [InlineData("1.7.2", "1.7.3", -1)]
    [InlineData("1.7.2", "1.7.2", 0)]
    [InlineData("1.7", "1.7.0", 0)]
    [InlineData("1.bad.1", "1.0.2", -1)]
    public void Compare_UsesExistingNumericSegmentBehavior(string left, string right, int expected)
    {
        Assert.Equal(expected, VersionComparer.Compare(left, right));
    }

    [Theory]
    // 预发布版本小于正式版本
    [InlineData("1.0.0-beta.1", "1.0.0", -1)]
    [InlineData("1.0.0", "1.0.0-beta.1", 1)]
    // 相同的预发布版本
    [InlineData("1.0.0-beta.1", "1.0.0-beta.1", 0)]
    // 预发布标签内按数值比较数字后缀
    [InlineData("1.0.0-beta.2", "1.0.0-beta.1", 1)]
    [InlineData("1.0.0-beta.11", "1.0.0-beta.2", 1)]
    // 按 ASCII 字典序比较：alpha < beta
    [InlineData("1.0.0-alpha.1", "1.0.0-beta.1", -1)]
    // 按 SemVer 第 11 节规则：纯数字标识小于字母标识
    [InlineData("1.0.0-1", "1.0.0-alpha", -1)]
    // 预发布字段更多者版本更高
    [InlineData("1.0.0-beta.1.fix", "1.0.0-beta.1", 1)]
    // 相同的正式版本
    [InlineData("1.0.0", "1.0.0", 0)]
    // 主版本号更高时，即便带预发布后缀也仍然更高
    [InlineData("2.0.0-beta.1", "1.9.9", 1)]
    public void Compare_HandlesPreReleaseSuffixes(string left, string right, int expected)
    {
        Assert.Equal(expected, VersionComparer.Compare(left, right));
    }

    [Fact]
    public void Compare_WhenSegmentsContainSignsOrWhitespace_TreatsThemAsNonNumericRegardlessOfCulture()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.PositiveSign = "n";

        try
        {
            CultureInfo.CurrentCulture = culture;
            Assert.Equal(0, VersionComparer.Compare("1.n2.0", "1.0.0"));
            Assert.Equal(0, VersionComparer.Compare("1. 2.0", "1.0.0"));
            Assert.Equal(1, VersionComparer.Compare("1.0.0-n2", "1.0.0-2"));
            Assert.Equal(1, VersionComparer.Compare("1.0.0-beta. 2", "1.0.0-beta.2"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}
