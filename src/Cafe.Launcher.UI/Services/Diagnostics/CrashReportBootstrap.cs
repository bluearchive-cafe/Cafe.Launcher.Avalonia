using System;
using System.Globalization;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core;

namespace Cafe.Launcher.UI.Services.Diagnostics;

/// <summary>
/// 独立崩溃报告程序的快照解析与区域性应用逻辑。
/// 刻意不依赖 Avalonia 与 DI：当主应用生命周期已不可信时，崩溃报告这一兜底界面仍必须可达，
/// 且这部分路径适合直接进行单元测试。
/// </summary>
public static class CrashReportBootstrap
{
    /// <summary>
    /// 解析位于 <paramref name="snapshotPath"/> 的快照。当快照缺失、不可读或格式损坏时，
    /// 返回「快照不可用」占位报告，确保崩溃报告界面始终有内容可展示。
    /// </summary>
    public static CrashReport Resolve(string? snapshotPath, LauncherBuildIdentity? buildIdentity = null) =>
        CrashReportStore.TryRead(snapshotPath) ?? CreateUnreadableReport(buildIdentity);

    /// <summary>
    /// 应用快照中捕获的 UI 区域性。名称缺失或无效时保持中性语言资源，
    /// 确保崩溃报告窗口不会因区域性解析失败而无法显示。
    /// </summary>
    public static void ApplyCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return;
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
            // 捕获的区域性无效时，回退使用中性英文资源。
        }
    }

    /// <summary>创建无法从磁盘读取快照时展示的占位报告。</summary>
    private static CrashReport CreateUnreadableReport(LauncherBuildIdentity? buildIdentity = null) => CrashReport.Build(
        "CR-UNAVAILABLE",
        DateTimeOffset.UtcNow,
        "CrashReportMode",
        Environment.OSVersion.ToString(),
        nameof(InvalidOperationException),
        "The crash snapshot could not be read. Open the log directory for any diagnostics that were saved.",
        buildIdentity);
}
