using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Tests;

public sealed class LauncherVersionParserTests
{
    [Theory]
    [InlineData("1.7.0", false)]
    [InlineData("2.0.0-nexon", false)]
    [InlineData("1.3.0-fix", false)]
    [InlineData("2.0.0-codename.1", false)]
    [InlineData("2.0.0+beta.1", false)]
    [InlineData("2.0.0+build-1", false)]
    [InlineData("2.0.0-alpha", true)]
    [InlineData("2.0.0-alpha.1", true)]
    [InlineData("2.0.0-beta.8", true)]
    [InlineData("2.0.0-BETA.1", true)]
    [InlineData("2.0.0-beta1", true)]
    [InlineData("2.0.0-rc.2", true)]
    [InlineData("2.0.0-RC-1", true)]
    public void IsPrereleaseVersion_ClassifiesTestKeywordsSeparatelyFromCodenames(string version, bool expected)
    {
        Assert.Equal(expected, LauncherVersionParser.IsPrereleaseVersion(version));
    }

    [Theory]
    [InlineData("2.0.0-beta.1", "2.0.0-nexon", -1)]
    [InlineData("2.0.0-alpha.1", "2.0.0-nexon", -1)]
    [InlineData("2.0.0-nexon", "2.0.0", -1)]
    [InlineData("2.0.0-nexon", "2.0.0-nexon.1", -1)]
    [InlineData("2.0.0", "2.0.0-nexon", 1)]
    [InlineData("2.0.1-alpha.1", "2.0.0-nexon", 1)]
    [InlineData("2.0.0+nexon", "2.0.0", 0)]
    public void Compare_OrdersCodenameReleasesBetweenTestPreviewsAndBareRelease(string left, string right, int expectedSign)
    {
        Assert.True(LauncherVersionParser.TryParse(left, out var leftVersion));
        Assert.True(LauncherVersionParser.TryParse(right, out var rightVersion));

        Assert.Equal(expectedSign, Math.Sign(LauncherVersionParser.Compare(leftVersion, rightVersion)));
    }
}
