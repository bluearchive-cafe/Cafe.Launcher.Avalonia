[assembly: AvaloniaTestApplication(typeof(Cafe.Launcher.HeadlessTests.HeadlessTestAppBuilder))]
// 显式锁定 PerTest 隔离语义，确保每个无头测试拥有独立的 Avalonia 应用会话状态。
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerTest)]

namespace Cafe.Launcher.HeadlessTests;

public static class HeadlessTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<Cafe.Launcher.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                // 基准截图需要真实渲染（Skia）以捕获像素精确的画面，因此禁用无头空绘制。
                UseHeadlessDrawing = false
            })
            .UseSkia();
}
