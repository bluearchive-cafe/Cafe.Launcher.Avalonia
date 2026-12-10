using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;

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
                // M5: golden screenshots need real rendering (Skia) to capture
                // pixel-accurate baselines (spec §9).
                UseHeadlessDrawing = false
            })
            .UseSkia();
}
