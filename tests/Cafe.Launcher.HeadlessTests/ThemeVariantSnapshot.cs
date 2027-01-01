namespace Cafe.Launcher.HeadlessTests;

/// <summary>
/// 把 <see cref="Application.RequestedThemeVariant"/> 置为指定值，并在释放时还原为进入前的值。
/// </summary>
/// <remarks>
/// 在创建窗口之前选择明暗模式，确保动态画刷与主题字典使用相同变体。
/// </remarks>
internal sealed class ThemeVariantSnapshot : IDisposable
{
    private readonly Application application;
    private readonly ThemeVariant? previous;
    private bool disposed;

    private ThemeVariantSnapshot(Application application, ThemeVariant variant)
    {
        this.application = application;
        previous = application.RequestedThemeVariant;
        application.RequestedThemeVariant = variant;
    }

    /// <summary>
    /// 记下当前变体并改为 <paramref name="variant"/>。无头宿主未起时直接失败：那说明调用点
    /// 本身写错了，静默返回空快照只会把问题挪到更难读的地方。
    /// </summary>
    public static ThemeVariantSnapshot Capture(ThemeVariant variant)
    {
        var application = Application.Current
            ?? throw new InvalidOperationException("Headless application is not initialised.");
        return new ThemeVariantSnapshot(application, variant);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        application.RequestedThemeVariant = previous;
    }
}
