using System;
using System.Globalization;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 在启动时仅捕获一次进程级 <see cref="CultureInfo.CurrentCulture"/> 与
/// <see cref="CultureInfo.CurrentUICulture"/>，以便后续选择 &quot;auto&quot; 时恢复真实的系统区域性。
/// </summary>
public sealed class SystemCultureSnapshot
{
    private bool captured;

    /// <summary>用于格式化（数字、日期、货币）的区域性。</summary>
    public CultureInfo Culture { get; private set; } = CultureInfo.CurrentCulture;

    /// <summary>用于资源查找（UI 文本）的区域性。</summary>
    public CultureInfo UiCulture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>
    /// 记录当前区域性快照。后续重复调用为空操作，防止延迟初始化路径覆盖真实的启动期系统快照。
    /// </summary>
    public void Capture()
    {
        if (captured) return;

        Culture = CultureInfo.CurrentCulture;
        UiCulture = CultureInfo.CurrentUICulture;
        captured = true;
    }

    /// <summary>
    /// 将已保存的区域性恢复到当前线程。
    /// 若调用方还需同步线程默认区域性，应自行设置（如 <see cref="LocalizationService.SetLanguage"/>）。
    /// </summary>
    public void Restore()
    {
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = UiCulture;
    }
}
