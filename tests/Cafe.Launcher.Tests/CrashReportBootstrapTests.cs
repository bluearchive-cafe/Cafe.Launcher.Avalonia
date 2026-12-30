using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class CrashReportBootstrapTests : IDisposable
{
    private readonly TestDirectory tempDirectory = TestDirectory.Create();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplyCulture_WhenCultureNameIsAbsent_KeepsTheActiveCulture(string? cultureName)
    {
        using var culture = new CultureScope();
        var expected = CultureInfo.CurrentUICulture;

        CrashReportBootstrap.ApplyCulture(cultureName);

        Assert.Equal(expected, CultureInfo.CurrentUICulture);
    }

    [Fact]
    public void ApplyCulture_WhenCultureNameIsInvalid_KeepsTheActiveCulture()
    {
        using var culture = new CultureScope();
        var expected = CultureInfo.CurrentUICulture;

        // 双连字符让名字在两个全球化栈上都格式非法：ICU（Linux）对「格式合法但未知」
        // 的名字会以默认数据宽容地创建文化（"xx-INVALID" 在 Linux 因此不抛异常），
        // 只有格式非法的名字才跨平台抛 CultureNotFoundException，真正进入捕获分支。
        CrashReportBootstrap.ApplyCulture("xx--INVALID");

        Assert.Equal(expected, CultureInfo.CurrentUICulture);
    }

    [Fact]
    public void ApplyCulture_WhenCultureNameIsValid_AppliesItToTheCurrentAndDefaultThread()
    {
        using var culture = new CultureScope();

        CrashReportBootstrap.ApplyCulture("ja-JP");

        var expected = CultureInfo.GetCultureInfo("ja-JP");
        Assert.Equal(expected, CultureInfo.CurrentUICulture);
        Assert.Equal(expected, CultureInfo.DefaultThreadCurrentUICulture);
    }

    [Fact]
    public void Resolve_WhenSnapshotIsMissing_ReturnsTheUnreadableReport()
    {
        var report = CrashReportBootstrap.Resolve(Path.Combine(tempDirectory, "missing.json"));

        Assert.Equal("CR-UNAVAILABLE", report.Id);
    }

    [Fact]
    public void Resolve_WhenSnapshotIsMalformed_ReturnsTheUnreadableReport()
    {
        var path = Path.Combine(tempDirectory, "garbage.json");
        File.WriteAllText(path, "{not json");

        Assert.Equal("CR-UNAVAILABLE", CrashReportBootstrap.Resolve(path).Id);
    }

    [Fact]
    public void Resolve_WhenRequiredMemberIsMissing_ReturnsTheUnreadableReport()
    {
        var path = Path.Combine(tempDirectory, "missing-member.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 1,
              "occurredAt": "2026-09-08T13:47:02Z",
              "source": "Main",
              "appVersion": "1.2.3",
              "buildSha": "0123456789abcdef0123456789abcdef01234567",
              "operatingSystem": "Test OS",
              "uiCulture": "en",
              "exceptionType": "System.InvalidOperationException",
              "technicalDetails": "no id member"
            }
            """);

        Assert.Equal("CR-UNAVAILABLE", CrashReportBootstrap.Resolve(path).Id);
    }

    [Fact]
    public void Resolve_WhenSnapshotWasPersisted_ReturnsTheStoredReport()
    {
        var store = new CrashReportStore(TestDataRoot.ForDirectory(tempDirectory));
        var stored = store.Create(CrashOrigin.Main, new InvalidOperationException("persisted"));

        var resolved = CrashReportBootstrap.Resolve(stored.SnapshotPath);

        Assert.Equal(stored.Id, resolved.Id);
        Assert.Equal(stored.SnapshotPath, resolved.SnapshotPath);
        Assert.Equal(stored.TechnicalDetails, resolved.TechnicalDetails);
    }

    [Fact]
    public void Resolve_WhenSnapshotDeclaresNullUiCulture_StillYieldsAReportTheReporterCanShow()
    {
        // System.Text.Json 不会在反序列化时强制校验非空标注，因此包含 "uiCulture": null
        // 的快照仍会反序列化成功并把 null 传给区域应用逻辑。独立崩溃报告器必须能安全处理该情况，
        // 避免尚未显示窗口就异常退出。
        var path = Path.Combine(tempDirectory, "null-culture.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 1,
              "id": "CR-NULL-CULTURE",
              "occurredAt": "2026-09-08T13:47:02Z",
              "source": "Main",
              "appVersion": "1.2.3",
              "buildSha": "0123456789abcdef0123456789abcdef01234567",
              "operatingSystem": "Test OS",
              "uiCulture": null,
              "exceptionType": "System.InvalidOperationException",
              "technicalDetails": "null culture"
            }
            """);

        var report = CrashReportBootstrap.Resolve(path);
        using (var culture = new CultureScope())
        {
            CrashReportBootstrap.ApplyCulture(report.UiCulture);
        }

        Assert.Equal("CR-NULL-CULTURE", report.Id);
    }

    public void Dispose()
    {
        tempDirectory.Dispose();
    }
}
