using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class FileSizeFormatterTests
{
    [Theory]
    [InlineData(0, "0B")]
    [InlineData(1, "1B")]
    [InlineData(1023, "1023B")]
    [InlineData(1024, "1KB")]
    [InlineData(1536, "1.5KB")]
    [InlineData(1048576, "1MB")]
    [InlineData(1073741824, "1GB")]
    [InlineData(1099511627776, "1TB")]
    [InlineData(-1, "0B")]
    public void Format_WhenGivenBytes_ReturnsExpectedString(long bytes, string expected)
    {
        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(expected, FileSizeFormatter.Format(bytes));
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
        }
    }

    [Fact]
    public void Format_WhenCurrentCultureUsesCommaDecimalSeparator_ReturnsLocalizedDecimalSeparator()
    {
        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("1,5KB", FileSizeFormatter.Format(1536));
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
        }
    }

    [Theory]
    [InlineData(0, "0", "B")]
    [InlineData(1, "1", "B")]
    [InlineData(1536, "1.5", "KB")]
    [InlineData(1073741824, "1", "GB")]
    [InlineData(1_140_416_350, "1.06", "GB")]
    [InlineData(-1, "0", "B")]
    public void FormatParts_WhenGivenBytes_SplitsTheValueFromTheUnit(long bytes, string expectedValue, string expectedUnit)
    {
        // 界面把单位排成小字，因此数值与单位必须是两段：单一字符串会让单位跟着数字一起放大。
        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var (value, unit) = FileSizeFormatter.FormatParts(bytes);
            Assert.Equal(expectedValue, value);
            Assert.Equal(expectedUnit, unit);
            Assert.Equal($"{value}{unit}", FileSizeFormatter.Format(bytes));
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
        }
    }

    [Theory]
    [InlineData("1024", 1024)]
    [InlineData("0", 0)]
    [InlineData("", 0)]
    [InlineData("not-a-number", 0)]
    [InlineData("-1", -1)]
    [InlineData("9223372036854775807", 9223372036854775807)]
    public void ParseSize_WhenGivenString_ReturnsExpectedLong(string value, long expected)
    {
        Assert.Equal(expected, FileSizeFormatter.ParseSize(value));
    }

    [Theory]
    [InlineData("10GB", 10L * 1024 * 1024 * 1024)]
    [InlineData("10 GB", 10L * 1024 * 1024 * 1024)]
    [InlineData("1.5GB", 1610612736L)]
    [InlineData("1024", 1024L)]
    public void TryParseHumanReadable_WhenGivenValidString_ReturnsBytes(string value, long expected)
    {
        Assert.True(FileSizeFormatter.TryParseHumanReadable(value, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("10 GB trailing")]
    [InlineData("9223372036854775808")]
    [InlineData("999999999999999999999GB")]
    public void TryParseHumanReadable_WhenGivenInvalidString_ReturnsFalse(string value)
    {
        Assert.False(FileSizeFormatter.TryParseHumanReadable(value, out var parsed));
        Assert.Equal(0, parsed);
    }
}
