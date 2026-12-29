using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

/// <summary>
/// 设置向导覆盖层：步骤切换按实验台 <c>ChangeWizardAsync</c>/<c>FadeSwapAsync</c> 的顺序换页实现——
/// 空间档 333ms 对半分，旧内容先以退出加速曲线淡出（无位移），中点瞬时换内容并把滚动复位到
/// 顶部，起势帧消化目标面板的首次布局后，新内容再以进入减速曲线同步淡入并按方向滑入 ±14px，
/// 收尾多留一拍缓冲再结算；壳层（步骤进度与动作钮）在换面中点随显示步翻转，不先于内容跳变。
/// 最新状态优先、可中断、不排队；降动效、未附着或无可见面板时直接换内容定格。
/// </summary>
internal partial class SetupWizardOverlay : UserControl
{
    private const string StepForwardOffsetKey = "Launcher.Motion.Offset.StepForward";
    private const string StepBackwardOffsetKey = "Launcher.Motion.Offset.StepBackward";
    private const string EnterEasingKey = "Launcher.Motion.Easing.Enter";
    private const string ExitEasingKey = "Launcher.Motion.Easing.Exit";

    /// <summary>起势帧额外让出的时间：Render 优先级排空后再等约一帧，保证 pose 已呈现（实验台 NextFrameAsync）。</summary>
    private static readonly TimeSpan PoseFrameDelay = TimeSpan.FromMilliseconds(16);

    /// <summary>收尾缓冲：超出名义时长的额外等待，保证动画最后一拍落完再结算（实验台 WaitAsync）。</summary>
    private static readonly TimeSpan SettleGrace = TimeSpan.FromMilliseconds(20);

    /// <summary>滚动判定容差：亚像素布局取整会让底缘差一像素，留 8px 视为已读到末尾。</summary>
    private const double AgreementReadBottomTolerance = 8;

    private readonly Control[] stepPanels;
    private readonly Border[] progressSegments;
    private CancellationTokenSource? stepMotionCts;
    private SetupWizardViewModel? wizard;
    private MainWindowViewModel? mainWindow;
    private bool attachedToVisualTree;
    private bool isAgreementLayoutSubscribed;
    private int displayedStep;

    internal bool IsAgreementLayoutSubscribed => isAgreementLayoutSubscribed;

    public SetupWizardOverlay()
    {
        InitializeComponent();
        stepPanels = [WizardStep0, WizardStep1, WizardStep2, WizardStep3, WizardStep4, WizardStep5, WizardStep6];
        progressSegments = [ProgressSegment0, ProgressSegment1, ProgressSegment2, ProgressSegment3, ProgressSegment4, ProgressSegment5, ProgressSegment6];
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedToVisualTree = true;
        BindViewModels(DataContext as MainWindowViewModel);
        if (wizard is not null)
        {
            ShowStepInstantly(wizard.Step);
        }

        UpdateAgreementLayoutSubscription();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedToVisualTree = false;
        CancelStepMotion();
        UnbindViewModels();
        UpdateAgreementLayoutSubscription();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (attachedToVisualTree)
        {
            BindViewModels(DataContext as MainWindowViewModel);
        }
        else
        {
            UnbindViewModels();
        }

        ShowStepInstantly(wizard?.Step ?? 0);
        UpdateAgreementLayoutSubscription();
    }

    private void BindViewModels(MainWindowViewModel? nextMainWindow)
    {
        var nextWizard = nextMainWindow?.Dialogs.SetupWizard;
        if (!ReferenceEquals(mainWindow, nextMainWindow))
        {
            if (mainWindow is not null)
            {
                mainWindow.PropertyChanged -= OnRootPropertyChanged;
            }

            mainWindow = nextMainWindow;
            if (mainWindow is not null)
            {
                mainWindow.PropertyChanged += OnRootPropertyChanged;
            }
        }

        if (!ReferenceEquals(wizard, nextWizard))
        {
            if (wizard is not null)
            {
                wizard.PropertyChanged -= OnWizardPropertyChanged;
            }

            wizard = nextWizard;
            if (wizard is not null)
            {
                wizard.PropertyChanged += OnWizardPropertyChanged;
            }
        }
    }

    private void UnbindViewModels()
    {
        if (wizard is not null)
        {
            wizard.PropertyChanged -= OnWizardPropertyChanged;
            wizard = null;
        }

        if (mainWindow is not null)
        {
            mainWindow.PropertyChanged -= OnRootPropertyChanged;
            mainWindow = null;
        }
    }

    private void OnRootPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsMotionEnabled))
        {
            return;
        }

        // 动效偏好切换时立即落定，避免半程动画停留在中间视觉。
        CancelStepMotion();
        if (wizard is not null)
        {
            ShowStepInstantly(wizard.Step);
        }
    }

    private void OnWizardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (wizard is null)
        {
            return;
        }

        if (e.PropertyName == nameof(SetupWizardViewModel.StepProgress))
        {
            // 语言切换会重建计数文本；步进本身仍由换面中点翻转，显示步落后时跳过。
            if (wizard.Step == displayedStep)
            {
                StepProgressText.Text = wizard.StepProgress;
            }

            return;
        }

        if (e.PropertyName == nameof(SetupWizardViewModel.HasReadAgreement))
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                UpdateAgreementLayoutSubscription();
            }
            else
            {
                Dispatcher.UIThread.Post(UpdateAgreementLayoutSubscription);
            }

            return;
        }

        if (e.PropertyName != nameof(SetupWizardViewModel.Step))
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            var target = wizard.Step;
            Dispatcher.UIThread.Post(() =>
            {
                UpdateAgreementLayoutSubscription();
                RunStepTransition(target);
            });
            return;
        }

        UpdateAgreementLayoutSubscription();
        RunStepTransition(wizard.Step);
    }

    private void RunStepTransition(int targetStep)
    {
        if (targetStep < 0 || targetStep >= stepPanels.Length)
        {
            return;
        }

        var toIndex = targetStep;
        var fromIndex = Array.FindIndex(stepPanels, static panel => panel.IsVisible);
        if (fromIndex == toIndex)
        {
            // 过渡中途步进被改回当前显示步：在跑的换面必须作废，否则它会在中点把内容翻到
            // 已被撤销的步，而壳层仍按模型步渲染（AUD-UI-003）。取消后按模型状态结算两者。
            CancelStepMotion();
            SettleStep(stepPanels[toIndex]);
            ApplyChromeState();
            return;
        }

        CancelStepMotion();
        var isMotionEnabled = mainWindow?.IsMotionEnabled ?? false;
        if (!isMotionEnabled || !attachedToVisualTree)
        {
            // 降动效/未附着：幂等换面（含滚动复位）后直接定格。
            ShowStepInstantly(toIndex);
            return;
        }

        var cancellation = new CancellationTokenSource();
        stepMotionCts = cancellation;
        _ = RunStepTransitionAsync(fromIndex, toIndex, cancellation);
    }

    /// <summary>等待一个渲染帧：Render 优先级任务排空后再让出约一帧时间（实验台 NextFrameAsync 同机制）。</summary>
    private static async Task WaitPoseFrameAsync(CancellationToken token)
    {
        // Render 排空是纯队列操作，无长时等待，不参与取消（None 为有意传递）。
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render, CancellationToken.None);
        await Task.Delay(PoseFrameDelay, token);
    }

    private async Task RunStepTransitionAsync(int fromIndex, int toIndex, CancellationTokenSource cancellation)
    {
        try
        {
            var token = cancellation.Token;
            // 空间档 333ms 对半分（实验台 Fluent Profile.Normal=333，向导属空间连续家族）；
            // 250ms 档的半程在前载 Enter 曲线下可见运动只摊约 3 帧，观感顿挫。
            var half = TimeSpan.FromTicks(MotionTokens.SpatialDuration.Ticks / 2);
            var forward = toIndex > fromIndex;
            var enterOffset = MotionResourceLookup.GetDouble(
                forward ? StepForwardOffsetKey : StepBackwardOffsetKey,
                forward ? 14d : -14d);
            var enterEasing = MotionResourceLookup.GetEasing(
                EnterEasingKey,
                static () => new SplineEasing { X1 = 0, Y1 = 0, X2 = 0, Y2 = 1 });
            var exitEasing = MotionResourceLookup.GetEasing(
                ExitEasingKey,
                static () => new SplineEasing { X1 = 1, Y1 = 0, X2 = 1, Y2 = 1 });

            // 阶段一：旧内容淡出（无位移），期间禁用命中测试。
            if (fromIndex >= 0)
            {
                var from = stepPanels[fromIndex];
                from.IsHitTestVisible = false;
                await CreateOpacityAnimation(from.Opacity, 0d, half, exitEasing).RunAsync(from, token);
            }

            // 取消 token 只让退场动画停止，等待本身可能正常完成（旧过渡因此还会往下走）；
            // 换面前再确认所有权，过期过渡不得再换内容（AUD-UI-003）。
            if (!ReferenceEquals(stepMotionCts, cancellation))
            {
                return;
            }

            // 中点瞬时换内容：不可见时翻转可见性，滚动复位到顶部；壳层（进度与动作钮）
            // 同帧随显示步翻转，保证文本与内容同步切换。
            SwapToPanel(toIndex);

            // 起势帧（实验台 NextFrameAsync 同机制）：先把入场 pose（透明 0 / 位移 ±14）
            // 渲染出来，令目标面板首次可见引发的全量布局与文本 shaping 消化在这一不可见帧
            // 内，动画再从安静的 UI 线程起播。Enter 曲线极端前载，缺这一帧时首拍时序误差
            // 会被放大成肉眼可见的跳变。
            var to = stepPanels[toIndex];
            var toTransform = (TranslateTransform)to.RenderTransform!;
            to.Opacity = 0d;
            toTransform.X = enterOffset;
            await WaitPoseFrameAsync(token);

            // 阶段二：透明度与位移都经 DoubleTransition 驱动（实验台 AnimateEntranceAsync
            // 同机制；Animation.RunAsync 在非 Visual 的 Transform 上不产生动画），同一批
            // 注册保证淡入与滑入逐帧同步。
            to.Transitions =
            [
                new DoubleTransition
                {
                    Property = Visual.OpacityProperty,
                    Duration = half,
                    Easing = enterEasing,
                },
            ];
            toTransform.Transitions =
            [
                new DoubleTransition
                {
                    Property = TranslateTransform.XProperty,
                    Duration = half,
                    Easing = enterEasing,
                },
            ];
            to.Opacity = 1d;
            toTransform.X = 0d;

            // 收尾缓冲（实验台 WaitAsync 同机制）：多等一拍再交由所有权守卫结算，避免
            // 最后一拍未落完就被清 transitions 截断。
            await Task.Delay(half + SettleGrace, token);
        }
        catch (OperationCanceledException)
        {
            // 更新状态已接管或动效被关闭；视觉统一由所有权守卫结算。
        }
        finally
        {
            if (ReferenceEquals(stepMotionCts, cancellation))
            {
                stepMotionCts = null;
                SettleStep(stepPanels[toIndex]);
            }

            // 取消源由本过渡统一释放：CancelStepMotion 只交还所有权，避免在续跑前释放令牌源。
            cancellation.Dispose();
        }
    }

    private void OnAgreementScrollChanged(object? sender, ScrollChangedEventArgs e) =>
        EvaluateAgreementRead();

    private void OnAgreementLayoutUpdated(object? sender, EventArgs e) =>
        EvaluateAgreementRead();

    private void UpdateAgreementLayoutSubscription()
    {
        var shouldSubscribe = attachedToVisualTree
            && wizard is { IsAgreementStep: true, IsAgreementAvailable: true, HasReadAgreement: false };
        if (shouldSubscribe == isAgreementLayoutSubscribed)
        {
            return;
        }

        if (shouldSubscribe)
        {
            AgreementScrollViewer.LayoutUpdated += OnAgreementLayoutUpdated;
        }
        else
        {
            AgreementScrollViewer.LayoutUpdated -= OnAgreementLayoutUpdated;
        }

        isAgreementLayoutSubscribed = shouldSubscribe;
    }

    /// <summary>
    /// 协议复选框只在文档读完（滚到底或内容不足一屏）后启用；Markdown 异步渲染时
    /// Extent 会随后续布局变化，由 LayoutUpdated 再补一次判定。正文加载失败时
    /// 直接不解锁：短回退文本会立刻满足几何判定（AUD-UI-005）。
    /// </summary>
    private void EvaluateAgreementRead()
    {
        if (wizard is null || !wizard.IsAgreementStep || !wizard.IsAgreementAvailable || wizard.HasReadAgreement)
        {
            UpdateAgreementLayoutSubscription();
            return;
        }

        var extent = AgreementScrollViewer.Extent.Height;
        var viewport = AgreementScrollViewer.Viewport.Height;
        if (extent <= 0 || viewport <= 0)
        {
            return;
        }

        if (AgreementScrollViewer.Offset.Y + viewport >= extent - AgreementReadBottomTolerance)
        {
            wizard.MarkAgreementRead();
            UpdateAgreementLayoutSubscription();
        }
    }

    private void ShowStepInstantly(int stepIndex)
    {
        var target = Math.Clamp(stepIndex, 0, stepPanels.Length - 1);
        SwapToPanel(target);
        SettleStep(stepPanels[target]);
    }

    /// <summary>幂等换面：全部非目标面板隐藏并复位视觉，目标面板可见；滚动回到顶部；壳层随显示步翻转。</summary>
    private void SwapToPanel(int toIndex)
    {
        for (var i = 0; i < stepPanels.Length; i++)
        {
            var panel = stepPanels[i];
            if (i == toIndex)
            {
                panel.IsVisible = true;
            }
            else
            {
                panel.IsVisible = false;
                ResetStepVisual(panel);
            }
        }

        StepScroll.Offset = Vector.Zero;
        ApplyChromeState();
    }

    /// <summary>
    /// 壳层按显示步翻转：步骤进度文本与动作钮可见集（上一步出现、下一步↔完成切换）在换面
    /// 中点与内容面板同帧切换——实验台 <c>ChangeWizardAsync</c> 的 swap 回调同语义。若绑定
    /// 逻辑 <c>Step</c>，文本会在退场前就跳到新步骤，形成"先变标题、后过渡"的两段感。
    /// 下一步的启用态不在此列：<c>CanGoNext</c> 是当前步校验的实时反馈，保持绑定即时生效。
    /// </summary>
    private void ApplyChromeState()
    {
        if (wizard is null)
        {
            return;
        }

        displayedStep = wizard.Step;
        StepProgressText.Text = wizard.StepProgress;
        for (var i = 0; i < progressSegments.Length; i++)
        {
            progressSegments[i].Classes.Set("reached", i <= wizard.Step);
        }

        PreviousButton.IsVisible = wizard.CanGoPrevious;
        NextButton.IsVisible = !wizard.IsLastStep;
        FinishButton.IsVisible = wizard.IsLastStep;
    }

    private void SettleStep(Control panel)
    {
        panel.IsVisible = true;
        ResetStepVisual(panel);
    }

    private static void ResetStepVisual(Control panel)
    {
        // 先清过渡再写终值（实验台 SetFinalVisual 同序），避免残留的插值拍覆盖终值。
        panel.Transitions = null;
        panel.Opacity = 1d;
        panel.IsHitTestVisible = true;
        if (panel.RenderTransform is TranslateTransform transform)
        {
            transform.Transitions = null;
            transform.X = 0d;
        }
    }

    private void CancelStepMotion()
    {
        var cancellation = stepMotionCts;
        if (cancellation is null)
        {
            return;
        }

        // 先交还所有权再取消：动画的取消回调可能在 Cancel() 里同步续跑旧过渡，
        // 若此时 stepMotionCts 仍指向旧值，所有权守卫会误判它仍有效（AUD-UI-003）。
        // 取消源留给过渡自身的 finally 释放，避免在续跑前就释放令牌源。
        stepMotionCts = null;
        cancellation.Cancel();
    }

    private static Animation CreateOpacityAnimation(double from, double to, TimeSpan duration, Easing easing) => new()
    {
        Duration = duration,
        Easing = easing,
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0),
                Setters = { new Setter { Property = Visual.OpacityProperty, Value = from } },
            },
            new KeyFrame
            {
                Cue = new Cue(1),
                Setters = { new Setter { Property = Visual.OpacityProperty, Value = to } },
            },
        },
    };
}
