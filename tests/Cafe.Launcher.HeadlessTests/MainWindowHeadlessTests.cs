using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.HeadlessTests;

// MainWindowHeadlessTests 的共享核心（上下文构造与跨域 helper）。
// 各职责域的分卷见 MainWindowHeadlessTests.<域>.cs：Threading / Settings /
// SetupWizard / Banner / Toast / Motion / RemoteContent / Dialogs / WindowState / Golden。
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
        // 与 HeadlessTestHost.CreateContext 共用 DI 构造；executor 在日志注册前追加。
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
        // Apply the default M3 dynamic scheme so navigation selection visual
        // matches the real app's initialization behavior.
        provider.GetRequiredService<ThemeApplier>().ApplyScheme(
            Color.Parse("#FF2E7DF6"));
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

    private static void AssertControlInsideWindow(Control control, Window window)
    {
        var topLeft = control.TranslatePoint(default, window);
        Assert.NotNull(topLeft);
        Assert.True(control.Bounds.Width > 0);
        Assert.True(control.Bounds.Height > 0);
        Assert.True(topLeft.Value.X >= 0);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.X + control.Bounds.Width <= window.ClientSize.Width);
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= window.ClientSize.Height);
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

        public Button[] ButtonsFor(bool visibleOnly, params System.Windows.Input.ICommand[] commands) =>
            All<Button>().Where(b => (!visibleOnly || b.IsEffectivelyVisible) && commands.Any(c => ReferenceEquals(b.Command, c))).ToArray();

        public object? ThemeResource(string key) => Window.FindResource(Window.ActualThemeVariant, key);
        public Color ThemeColor(string key) => Assert.IsAssignableFrom<ISolidColorBrush>(ThemeResource(key)).Color;

        public void PressKey(Key key, PhysicalKey physicalKey)
        {
            Window.KeyPress(key, RawInputModifiers.None, physicalKey, "");
            Window.KeyRelease(key, RawInputModifiers.None, physicalKey, "");
            Flush();
        }

        public void ClickPoint(Point point)
        {
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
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
