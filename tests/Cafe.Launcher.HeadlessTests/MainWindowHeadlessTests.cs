using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.HeadlessTests;

// MainWindowHeadlessTests 的共享核心（上下文构造与跨域 helper）。
// 各职责域的分卷见 MainWindowHeadlessTests.<域>.cs：Threading / Settings /
// SetupWizard / Dialogs / GameOperations / Uninstall / WindowState。
public sealed partial class MainWindowHeadlessTests
{
    private static readonly (string Code, Type SectionType)[] SettingsSections =
    [
        (SettingsCategoryCodes.General, typeof(SettingsGeneralSection)),
        (SettingsCategoryCodes.Game, typeof(SettingsGameSection)),
        (SettingsCategoryCodes.DownloadNetwork, typeof(SettingsDownloadNetworkSection)),
        (SettingsCategoryCodes.Appearance, typeof(SettingsAppearanceSection)),
        (SettingsCategoryCodes.Advanced, typeof(SettingsAdvancedSection)),
        (SettingsCategoryCodes.About, typeof(SettingsAboutSection))
    ];

    private static TestContext CreateContext(
        IGameOperationExecutor? executor = null,
        Action<IServiceCollection>? configure = null)
    {
        // 无头拆卸用尽力清理：窗口关闭与句柄释放是异步的。
        var directory = TestDirectory.Create(TestDirectoryCleanup.BestEffort);
        // 复用 HeadlessTestHost.CreateServiceProvider 构造 DI 容器；executor 在日志注册前追加。
        var provider = HeadlessTestHost.CreateServiceProvider(directory, services =>
        {
            if (executor is not null)
            {
                services.AddSingleton(executor);
            }

            configure?.Invoke(services);
        });
        var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        // 无头窗口不启动宿主，显式交付一份本地快照后才允许打开设置。
        viewModel.Settings.Editor.ApplySnapshot(viewModel.Settings.Editor.GetSavedSnapshot());
        viewModel.Shell.ApplyLanguage(
            LauncherLanguages.English,
            hasSnapshot: false);
        // 应用默认的 M3 动态配色方案，使导航选中态的视觉表现与真实应用初始化一致。
        provider.GetRequiredService<ThemeApplier>().ApplyScheme(
            Color.Parse("#FF2E7DF6"), isDark: Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
        var window = new MainWindow { DataContext = viewModel };
        window.ConfigureViewModel(viewModel);
        return new TestContext(directory, provider, window, viewModel);
    }

    private static void OpenSettings(TestContext context, string? category = null)
    {
        context.Window.Show();
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        if (category is not null)
        {
            context.ViewModel.Settings.SelectedCategory = category;
        }

        context.Flush();
    }

    private static void FitCompactDesktop(TestContext context)
    {
        context.Window.SetRenderScaling(2);
        context.Window.ApplyGeometry(new WindowGeometry(default, 1300, 754),
            new WindowWorkArea(new PixelRect(0, 0, 1920, 1000), 2));
        context.Flush();
        Assert.Equal(new Size(960, 500), context.Window.ClientSize);
    }

    private static Rect WindowBounds(TestContext context, Control control) =>
        new(control.TranslatePoint(default, context.Window)!.Value, control.Bounds.Size);

    private static void AssertHit(TestContext context, Control control)
    {
        // 输入命中依据合成器的上一帧；缩放、滚动或切换表面后先提交新帧。
        context.Window.UpdateLayout();
        context.Flush();
        using var frame = context.Window.CaptureRenderedFrame();
        var bounds = WindowBounds(context, control);
        Assert.True(new Rect(context.Window.ClientSize).Contains(bounds), $"{control.Name}: {bounds}");
        var hit = Assert.IsAssignableFrom<Visual>(context.Window.InputHitTest(bounds.Center));
        Assert.True(hit.GetSelfAndVisualAncestors().Contains(control),
            $"{control.Name} {control.Classes} {bounds} hit {hit.GetType().Name} at {bounds.Center}");
    }

    private sealed record TestContext(
        TestDirectory Directory,
        ServiceProvider Provider,
        MainWindow Window,
        MainWindowViewModel ViewModel) : IDisposable
    {
        public void Flush() => Dispatcher.UIThread.RunJobs();
        public void ShowAndFlush() { Window.Show(); Flush(); }
        public void SetSize(double width, double height) { Window.Width = width; Window.Height = height; }

        public IEnumerable<T> All<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>();
        public T Single<T>() where T : Visual => All<T>().Single();
        public T Single<T>(Func<T, bool> predicate) where T : Visual => All<T>().Single(predicate);
        public T ByClass<T>(string className) where T : Control => Single<T>(c => c.Classes.Contains(className));
        public T ByName<T>(string name) where T : Control => Single<T>(c => c.Name == name);
        public T ByAutomationName<T>(string name) where T : Control => Single<T>(c => AutomationProperties.GetName(c) == name);
        public Button ByCommand(System.Windows.Input.ICommand command) => Single<Button>(b => ReferenceEquals(b.Command, command));

        public void PressKey(Key key, PhysicalKey physicalKey)
        {
            Window.KeyPress(key, RawInputModifiers.None, physicalKey, "");
            Window.KeyRelease(key, RawInputModifiers.None, physicalKey, "");
            Flush();
        }

        /// <summary>拆卸顺序即所有权顺序：先关窗（停掉绑定与后台操作），再放容器，最后删目录。</summary>
        public void Dispose()
        {
            Window.Close();
            Provider.Dispose();
            Directory.Dispose();
        }
    }
}
