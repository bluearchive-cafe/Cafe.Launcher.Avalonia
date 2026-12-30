using System;

namespace Cafe.Launcher.Core.Constants;

/// <summary>
/// 用户协议与隐私政策共用的同意版本。取两份文档中较晚的更新日期，
/// 同日再次实质修订时追加 -r2、-r3 等，以便重新征询已同意前一版的用户。
/// </summary>
public static class LauncherAgreement
{
    public const string CurrentVersion = "2027-01-01";

    /// <summary>报告已落盘的同意版本是否为当前版本。</summary>
    public static bool IsCurrent(string? acceptedVersion) =>
        string.Equals(acceptedVersion, CurrentVersion, StringComparison.Ordinal);
}
