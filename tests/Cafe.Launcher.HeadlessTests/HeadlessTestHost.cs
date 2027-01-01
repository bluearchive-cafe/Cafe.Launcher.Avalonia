using Cafe.Launcher.Composition;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

/// <summary>
/// 无头测试共享支撑：真实 DI 上下文构造、纯色 PNG 造图与有界 UI 等待。
/// </summary>
internal static class HeadlessTestHost
{
    /// <summary>无头测试默认使用的本地当前时间。</summary>
    internal static readonly DateTime DefaultLocalNow = new(2026, 12, 7);

    /// <summary>
    /// 构造共享 DI 容器：注册真实 AddLauncherServices，数据根与日志均落在
    /// <paramref name="directory"/> 中。<paramref name="configure"/> 在日志注册前执行，
    /// 用于追加或覆盖服务（例如注入测试用 IGameOperationExecutor）。
    /// MainWindowHeadlessTests 的上下文构造也复用此方法。
    /// </summary>
    public static ServiceProvider CreateServiceProvider(
        TestDirectory directory,
        Action<ServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLauncherServices(launcherDataRoot: directory.DataRoot);
        services.AddSingleton<IMaintenanceNotificationCoordinator, NoOpMaintenanceNotificationCoordinator>();
        // Golden screenshots use the standard product name throughout the year.
        services.AddSingleton(new PresentationEnvironment
        {
            GetLocalNow = static () => DefaultLocalNow,
            // 无头测试绝不能拉起真实系统浏览器（例如点击横幅/资讯链接按钮时）；
            // 需要断言目标 URL 的测试会自行覆盖此委托。
            OpenExternalUrl = static _ => { }
        });
        configure?.Invoke(services);
        services.AddSingleton(_ => new UnifiedLogger(directory.Sub("logs")));
        return services.BuildServiceProvider();
    }

    /// <summary>渲染纯色 Border 并保存为 PNG，造出尺寸可控的源图。</summary>
    public static void WriteSolidPng(string path, IBrush brush, int width, int height)
    {
        var border = new Border { Width = width, Height = height, Background = brush };
        border.Measure(new Size(width, height));
        border.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(border);
        using var stream = File.Create(path);
        bitmap.Save(stream, new PngBitmapEncoderOptions());
    }

    /// <summary>
    /// 有界轮询等待：每轮先泵一次 UI 线程（InvokeAsync + 轮询间隔）再评估条件，
    /// 条件满足即返回；超时抛 TimeoutException（failureMessage 用于说明被等待的语义）。
    /// 计时与超时语义在 <see cref="TestWait"/>，这里只补 UI 调度那一半。
    /// </summary>
    public static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        string? failureMessage = null)
    {
        await PumpUiThreadAsync();
        await TestWait.UntilAsync(
            condition,
            timeout,
            failureMessage,
            tickAsync: PumpUiThreadAsync);
    }

    private static async ValueTask PumpUiThreadAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(static () => { });
        await Task.Delay(TestWait.PollInterval);
    }

    private sealed class NoOpMaintenanceNotificationCoordinator : IMaintenanceNotificationCoordinator
    {
        public void RequestSync(LauncherSettings settings) { }
        public void RequestSync(MaintenanceWindow? window, bool enabled) { }
    }
}
