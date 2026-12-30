using System.Globalization;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 恢复测试可能改写的全部四个进程级区域性槽位。与仅保存当前线程槽位的生产类型
/// <c>SystemCultureSnapshot</c> 不同，此类还会恢复 <c>ApplyCulture</c> 写入的默认线程槽位。
/// 传入可选参数时会在构造阶段预先应用目标区域性（及其对应的默认线程槽位）。
/// </summary>
internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo savedCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo savedUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? savedDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public CultureScope(string? culture = null, string? uiCulture = null)
    {
        if (culture is not null) { CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(culture); }
        if (uiCulture is not null) { CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(uiCulture); }
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = savedCulture;
        CultureInfo.CurrentUICulture = savedUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = savedDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
    }
}
