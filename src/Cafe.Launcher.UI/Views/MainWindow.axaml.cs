using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Views;

internal partial class MainWindow : Window
{
    private SystemTrayService? systemTray;
    private MainWindowViewModel? configuredViewModel;
    private readonly DispatcherTimer playTimeTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    private void RefreshPlayTime(object? sender, EventArgs args)
    {
        configuredViewModel?.RefreshPlayTimeIfVisible();
    }

    private void OnPlayTimeButtonPointerEnter(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (configuredViewModel is { } vm && vm.ModalHost.IsBaseLayerInteractive)
            vm.Tools.PlayTimeHoverExpanded = true;
    }

    private void OnPlayTimeButtonPointerLeave(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (configuredViewModel is { } vm)
            vm.Tools.PlayTimeHoverExpanded = false;
    }
    private readonly OperationSurfaceAnimator operationSurfaceAnimator;
    private readonly WindowFilePickerService? filePickerService;
    private readonly WindowMetricsService? windowMetrics;
    private readonly Size preferredMinimum;
    private readonly Cafe.Launcher.Core.Services.Diagnostics.ILauncherDiagnostics? diagnostics;

    /// <summary>
    /// 无参公共构造：Avalonia 运行时 XAML 加载器可达性要求（AVLN3001，缺失即构建错误），
    /// 无头测试也经此获得无服务实例。生产入口（App.axaml.cs）一律使用注入构造。
    /// </summary>
    public MainWindow() : this(null, null)
    {
    }

    /// <summary>生产入口注入文件选取与窗口度量服务，并在本构造器中挂接本窗口。</summary>
    public MainWindow(
        WindowFilePickerService? filePickerService,
        WindowMetricsService? windowMetrics,
        Cafe.Launcher.Core.Services.Diagnostics.ILauncherDiagnostics? diagnostics = null)
    {
        InitializeComponent();
        OverlayFocusBehavior.RememberFocusWhenCovered(MainContentLayer);
        preferredMinimum = new Size(MinWidth, MinHeight);
        Opened += OnWorkAreaChanged;
        ScalingChanged += OnWorkAreaChanged;
        Screens.Changed += OnWorkAreaChanged;
        this.filePickerService = filePickerService;
        this.windowMetrics = windowMetrics;
        this.diagnostics = diagnostics;
        operationSurfaceAnimator = new OperationSurfaceAnimator(diagnostics);
        filePickerService?.Attach(this);
        windowMetrics?.Attach(this);
        PointerPressed += OnPointerPressed;
        KeyDown += OnKeyDown;
        Activated += OnActivated;
        Opened += PlayShellEntranceOnce;
        InitializeVideoBackground();
#if VIDEO_RETENTION_TEST
        Opened += StartVideoRetentionTest;
#endif
    }

    /// <summary>播放一次性整壳淡入动画；窗口从首帧起即保持可交互。</summary>
    private void PlayShellEntranceOnce(object? sender, EventArgs e)
    {
        Opened -= PlayShellEntranceOnce;
        RetireOperationSurfaceEntranceAnchor();
        RetireShellEntranceAnchor();
        var viewModel = configuredViewModel ?? DataContext as MainWindowViewModel;
        if (viewModel is not { IsMotionEnabled: true })
        {
            return;
        }

        // 在首个渲染帧之前压暗，再进入动画，避免“先全亮一帧再变暗”的闪白。
        ShellRoot.Opacity = 0;
        Dispatcher.UIThread.Post(
            () => ShellRoot.Classes.Add("motion-enter"),
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 底部操作表面的 motion-enter 仅作一次性入场锚点。入场窗期（Normal 档时长，
    /// 自窗口打开起必已覆盖入场全程）结束后摘除该类，避免运行期开启动效偏好时
    /// motion-bottom.motion-enabled.motion-enter 选择器重新匹配而重放入场。
    /// 摘除时同时恢复不透明度并把上升位移归零：若窗口在首帧渲染前被遮挡/合成暂停，动画
    /// 可能只应用了起势帧（Opacity=0、Y=+12）就随摘类停止且不回退，表面会不可见或整体
    /// 渲染在布局位置之下、底缘溢出客户区被窗口裁切。复位对正在升入或已落定的动画均无副作用。
    /// </summary>
    private void RetireOperationSurfaceEntranceAnchor()
    {
        var timer = new DispatcherTimer { Interval = MotionTokens.Medium1Duration };
        timer.Tick += (sender, _) =>
        {
            if (sender is DispatcherTimer oneShot)
            {
                oneShot.Stop();
            }

            RetireOperationSurfaceEntranceAnchorNow();
        };
        timer.Start();
    }

    /// <summary>摘除操作表面入场锚点类，恢复不透明度并把上升位移归零；可重复调用（幂等）。</summary>
    private void RetireOperationSurfaceEntranceAnchorNow()
    {
        OperationSurface.Classes.Remove("motion-enter");
        OperationSurface.Opacity = 1;
        if (OperationSurface.RenderTransform is TranslateTransform entranceTranslate)
        {
            entranceTranslate.Y = 0;
        }
    }

    /// <summary>
    /// 壳层 motion-enter 与操作表面锚点同理，仅作一次性入场。入场窗期（快速档
    /// 时长）结束后摘除，避免运行期重启动效偏好时 motion-shell.motion-enabled.motion-enter
    /// 选择器重新匹配而重放整壳淡入。
    /// </summary>
    private void RetireShellEntranceAnchor()
    {
        var timer = new DispatcherTimer { Interval = MotionTokens.Short3Duration };
        timer.Tick += (sender, _) =>
        {
            if (sender is DispatcherTimer oneShot)
            {
                oneShot.Stop();
            }

            RetireShellEntranceAnchorNow();
        };
        timer.Start();
    }

    /// <summary>
    /// 摘除壳层入场锚点类并恢复透明度。PlayShellEntranceOnce 在入场前把 ShellRoot.Opacity
    /// 压到 0，摘类移除动画后若不显式回到 1，壳层会停留在全透明（如入场窗期内关闭动效）。
    /// 可重复调用（幂等）。
    /// </summary>
    private void RetireShellEntranceAnchorNow()
    {
        ShellRoot.Classes.Remove("motion-enter");
        ShellRoot.Opacity = 1;
    }

    public void ConfigureViewModel(MainWindowViewModel viewModel)
    {
        UnconfigureViewModel();
        configuredViewModel = viewModel;
        playTimeTimer.Tick += RefreshPlayTime;
        playTimeTimer.Start();
        viewModel.Operations.MinimizeRequested += MinimizeToTray;
        viewModel.Operations.ExitRequested += ExitAfterLaunch;
        viewModel.Operations.ShowRequested += ShowWindow;
        viewModel.WindowChrome.MinimizeRequested += MinimizeWindow;
        viewModel.WindowChrome.MinimizeToTrayRequested += MinimizeToTray;
        viewModel.WindowChrome.CloseRequested += PerformClose;
        viewModel.WindowChrome.ShutdownRequested += RequestShutdown;
        viewModel.WindowChrome.RestoreRequested += ShowWindow;
        viewModel.Background.PreviousWallpaperFadingOut += FadeOutPreviousWallpaper;
        viewModel.Background.PropertyChanged += OnVideoBackgroundSettingChanged;
        viewModel.Operations.PropertyChanged += OnOperationsPropertyChanged;
        viewModel.PropertyChanged += OnRootMotionPreferenceChanged;
        PropertyChanged += OnCarouselWindowPropertyChanged;
        SyncCarouselWindowVisibility();
        UpdateVideoBackground();
    }

    /// <summary>
    /// 壁纸交叉淡化：旧图先整层写入覆盖区（不经过过渡，避免“反向淡入”），
    /// 随后一次性淡出；取消令牌保证降动效切换立即停止。
    /// </summary>
    private void FadeOutPreviousWallpaper(IImage previousImage, CancellationToken cancellationToken)
    {
        BackgroundCrossFade.Source = previousImage;
        BackgroundCrossFade.Opacity = 1;

        var fadeOut = new Animation
        {
            Duration = MotionTokens.Medium1Duration,
            Easing = MotionResourceLookup.GetEasing(
                "Launcher.Motion.Easing.StandardDecelerate",
                static () => new SplineEasing { X1 = 0, Y1 = 0, X2 = 0, Y2 = 1 }),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters = { new Setter { Property = Visual.OpacityProperty, Value = 1d } },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters = { new Setter { Property = Visual.OpacityProperty, Value = 0d } },
                },
            },
        };
        _ = RunPreviousWallpaperFadeAsync(fadeOut, previousImage, cancellationToken);
    }

    /// <summary>
    /// 淡出结束（完成或被取消）后立即摘除旧图引用，并把释放权归还 ViewModel：只有视图
    /// 确认 Source 已置空（Background.OnWallpaperOverlayReleased），ViewModel 才释放位图。
    /// 视觉树残留已释放位图时，渲染帧读取 Image.Source 的 PixelSize 会抛
    /// ObjectDisposedException 使进程崩溃。仅当覆盖层仍归属本次旧图时才清理，
    /// 避免竞态清掉快速连续切换时新一轮写入的旧图。
    /// </summary>
    private async Task RunPreviousWallpaperFadeAsync(
        Animation fadeOut,
        IImage previousImage,
        CancellationToken cancellationToken)
    {
        try
        {
            await fadeOut.RunAsync(BackgroundCrossFade, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 降动效切换或新一轮淡化取消本段动画；清理仍需进行，落入 finally。
        }
        finally
        {
            if (ReferenceEquals(BackgroundCrossFade.Source, previousImage))
            {
                BackgroundCrossFade.Source = null;
                BackgroundCrossFade.Opacity = 1;
            }

            configuredViewModel?.Background.OnWallpaperOverlayReleased(previousImage);
        }
    }

    private void OnOperationsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GameOperationsViewModel.PanelMode))
        {
            return;
        }

        // PanelMode 是 setter 里最先抛出的属性：同步执行会在 IsXxxPanelVisible 绑定刷新前
        // 测量（此刻旧状态仍可见，量得的是旧自然高度）。统一推迟一拍，让新状态的可见性
        // 先落位再测量；后台线程变更本就须经 Dispatcher 汇入，同走此路径。
        Dispatcher.UIThread.Post(
            () => operationSurfaceAnimator.Transition(
                OperationSurface,
                configuredViewModel is { IsMotionEnabled: true },
                RetireOperationSurfaceEntranceAnchorNow));
    }

    private void OnRootMotionPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsMotionEnabled))
        {
            return;
        }

        UpdateVideoPlayback();

        // 运行期关闭动效时立即结算壳层入场：入场动画随选择器失配被移除，必须同步清掉
        // 锚点类并恢复本地透明度，否则壳层停留在 PlayShellEntranceOnce 写入的透明度 0。
        // 摘类同时保证之后重开动效时 motion-shell 选择器不会重新匹配而重放入场。
        if (configuredViewModel is { IsMotionEnabled: false })
        {
            RetireShellEntranceAnchorNow();
        }

        operationSurfaceAnimator.Settle(OperationSurface);
    }

    protected override void OnClosed(EventArgs e)
    {
        Screens.Changed -= OnWorkAreaChanged;
        ScalingChanged -= OnWorkAreaChanged;
        Opened -= OnWorkAreaChanged;
        UnconfigureViewModel();
        filePickerService?.Detach(this);
        windowMetrics?.Detach(this);
        base.OnClosed(e);
    }

    private void UnconfigureViewModel()
    {
        if (configuredViewModel is not { } viewModel)
        {
            return;
        }

        playTimeTimer.Stop();
        playTimeTimer.Tick -= RefreshPlayTime;
        viewModel.Background.PreviousWallpaperFadingOut -= FadeOutPreviousWallpaper;
        viewModel.Background.PropertyChanged -= OnVideoBackgroundSettingChanged;
        RemoveVideoBackground();
        viewModel.Operations.MinimizeRequested -= MinimizeToTray;
        viewModel.Operations.ExitRequested -= ExitAfterLaunch;
        viewModel.Operations.ShowRequested -= ShowWindow;
        viewModel.WindowChrome.MinimizeRequested -= MinimizeWindow;
        viewModel.WindowChrome.MinimizeToTrayRequested -= MinimizeToTray;
        viewModel.WindowChrome.CloseRequested -= PerformClose;
        viewModel.WindowChrome.ShutdownRequested -= RequestShutdown;
        viewModel.WindowChrome.RestoreRequested -= ShowWindow;
        viewModel.Operations.PropertyChanged -= OnOperationsPropertyChanged;
        viewModel.PropertyChanged -= OnRootMotionPreferenceChanged;
        PropertyChanged -= OnCarouselWindowPropertyChanged;
        operationSurfaceAnimator.Settle(OperationSurface);
        viewModel.RemoteContent.SetWindowVisible(false);
        viewModel.WindowChrome.SetWindowVisible(false);
        viewModel.RemoteContent.SetBannerPointerOver(false);
        viewModel.RemoteContent.SetBannerFocusWithin(false);

        configuredViewModel = null;
    }

    private void OnBannerPointerEntered(object? sender, PointerEventArgs e) =>
        configuredViewModel?.RemoteContent.SetBannerPointerOver(true);

    private void OnBannerPointerExited(object? sender, PointerEventArgs e) =>
        configuredViewModel?.RemoteContent.SetBannerPointerOver(false, hideControls: true);

    private void OnBannerGotFocus(object? sender, FocusChangedEventArgs e) =>
        configuredViewModel?.RemoteContent.SetBannerFocusWithin(true);

    private void OnBannerLostFocus(object? sender, FocusChangedEventArgs e) =>
        configuredViewModel?.RemoteContent.SetBannerFocusWithin(false);

    private async void OnActivated(object? sender, EventArgs e)
    {
        if (configuredViewModel is { } vm)
        {
            vm.RefreshSystemMotionPreference();
            vm.RefreshDecemberEighthEasterEggDate();
            await vm.Operations.Uninstall.RefreshAfterFolderAsync();
        }
    }

    private void MinimizeWindow() => WindowState = WindowState.Minimized;

    /// <summary>
    /// 启动游戏后的最小化路径：存在托盘图标时隐藏到托盘；若无托盘图标则回退到任务栏最小化，
    /// 避免隐藏后无法恢复（与 <see cref="PerformClose"/> 遵循相同规则）。
    /// 标题栏的最小化按钮仍走 <see cref="MinimizeWindow"/>，执行任务栏最小化而非隐藏到托盘。
    /// </summary>
    private void MinimizeToTray() =>
        PerformWindowAction(WindowClosePolicy.DecideMinimize(systemTray is not null));

    /// <summary>
    /// 启动游戏后的退出路径（当用户将启动后行为设为「退出启动器」时调用）。
    /// 刻意不经过 <see cref="PerformClose"/>：后者会按已保存的关闭行为分派，若用户同时将关闭行为
    /// 设为「最小化到托盘」，会导致此设置静默失效。
    /// </summary>
    private void ExitAfterLaunch() => RequestShutdown();

    private void RequestShutdown()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.TryShutdown();
            return;
        }

        Close();
    }

    public void SetSystemTray(SystemTrayService trayService)
    {
        systemTray = trayService;
    }

    public void ApplySavedWindowState(LauncherSettings settings) =>
        FitWindow(WindowGeometryPolicy.Restore(settings, preferredMinimum.Width, preferredMinimum.Height));

    private void OnWorkAreaChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Normal && IsVisible)
        {
            FitWindow(default);
        }
    }

    private void FitWindow(WindowGeometryRestore restore)
    {
        // 已拔出的显示器不能决定恢复位置，沿用系统为当前窗口选定的屏幕。
        var savedScreen = restore.Position is { } point
            ? Screens.All.FirstOrDefault(screen => screen.Bounds.Contains(point))
            : null;
        var screen = savedScreen ?? Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var geometry = restore.Resolve(new WindowGeometry(Position, Width, Height), savedScreen is not null || screen is null);
        var area = screen is { Scaling: > 0, WorkingArea: { Width: > 0, Height: > 0 } }
            ? new WindowWorkArea(screen.WorkingArea, screen.Scaling)
            : (WindowWorkArea?)null;
        ApplyGeometry(geometry, area);
    }

    internal void ApplyGeometry(WindowGeometry geometry, WindowWorkArea? workArea)
    {
        if (workArea is { } area)
        {
            var minimum = area.Constrain(preferredMinimum);
            MinWidth = minimum.Width;
            MinHeight = minimum.Height;
            geometry = area.Fit(geometry with
            {
                Width = Math.Max(minimum.Width, geometry.Width),
                Height = Math.Max(minimum.Height, geometry.Height)
            });
        }

        if (Position != geometry.Position)
        {
            Position = geometry.Position;
        }
        Width = geometry.Width;
        Height = geometry.Height;
    }

    /// <summary>
    /// 在 UI 线程采集普通状态下的窗口几何值快照。落盘路径只接受这份快照：
    /// 设置写入方的改动委托在事务锁竞争时可能在线程池执行，不能让它回头读窗口属性。
    /// </summary>
    internal WindowGeometry? TryCaptureGeometry() =>
        WindowGeometry.TryCapture(WindowState == WindowState.Normal, Position, Width, Height);

    /// <summary>
    /// 自绘标题栏拖动处理。触控点同样会上报 <c>IsLeftButtonPressed</c>，而多指并发时窗口仅将一个指针
    /// 标记为主指针；在 Win32 上对非主指针调用 <c>BeginMoveDrag</c> 会同步抛出异常并触发致命崩溃。
    /// 因此必须按 <see cref="IPointer.IsPrimary"/> 过滤，仅允许主指针发起拖动。
    /// </summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsWithinTitleBar(e.Source as Control)
            || IsInteractive(e.Source as Control))
        {
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Pointer.IsPrimary)
        {
            BeginMoveDrag(e);
        }
    }

    /// <summary>判断指针事件源是否位于自定义标题栏内部。</summary>
    internal bool IsWithinTitleBar(Control? control)
    {
        while (control is not null)
        {
            if (ReferenceEquals(control, TitleBar))
            {
                return true;
            }

            control = control.Parent as Control;
        }

        return false;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (vm.TryHandleEscape())
        {
            e.Handled = true;
        }
    }

    /// <summary>判断指针事件源是否属于可聚焦控件或滚动视图。</summary>
    internal static bool IsInteractive(Control? control)
    {
        while (control is not null)
        {
            // 可接收键盘焦点的控件均视为可交互控件（即使具体类型是 ColorPicker、ToggleSwitch
            // 等复合控件）。ScrollViewer 通常不可聚焦但需要响应指针滚动，因此单独保留为例外。
            if (control.Focusable || control is ScrollViewer)
            {
                return true;
            }

            control = control.Parent as Control;
        }

        return false;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm
            && WindowClosePolicy.IsCloseRefused(vm.Operations.IsUninstallExecuting))
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    private void PerformClose()
    {
        var action = DataContext is MainWindowViewModel viewModel
            ? WindowClosePolicy.Decide(
                viewModel.Settings.Editor.GetSavedSnapshot().CloseBehavior,
                viewModel.Operations.IsUninstallExecuting,
                systemTray is not null)
            : WindowCloseAction.Shutdown;

        PerformWindowAction(action);
    }

    /// <summary>
    /// 把判定结果落到窗口。没有托盘时不能 <c>Hide()</c>：隐藏后的窗口无法恢复，
    /// 因此退到任务栏最小化（与关闭、启动后最小化两条路径共用同一规则）。
    /// </summary>
    private void PerformWindowAction(WindowCloseAction action)
    {
        switch (action)
        {
            case WindowCloseAction.HideToTray when systemTray is not null:
                systemTray.HideWindow();
                break;
            case WindowCloseAction.HideToTray:
            case WindowCloseAction.MinimizeToTaskbar:
                WindowState = WindowState.Minimized;
                break;
            case WindowCloseAction.Shutdown:
                RequestShutdown();
                break;
        }
    }

    public void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OnCarouselWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty)
        {
            SyncCarouselWindowVisibility();
        }
    }

    private void SyncCarouselWindowVisibility()
    {
        var isWindowVisible = IsVisible && WindowState != WindowState.Minimized;
        configuredViewModel?.RemoteContent.SetWindowVisible(isWindowVisible);
        configuredViewModel?.WindowChrome.SetWindowVisible(isWindowVisible);
    }
}
