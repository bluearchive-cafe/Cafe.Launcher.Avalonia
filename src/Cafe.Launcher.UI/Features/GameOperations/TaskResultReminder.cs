using System;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>只追踪尚未看过的结果。窗口、模态栈和语言发生变化时，重新判断快捷入口是否仍有效。</summary>
internal sealed class TaskResultReminder(SnackbarService snackbars, LocalizationService localizer,
    Func<string> getTitle, Action reveal)
{
    private const string Key = "game-task";
    private enum Surface { Visible, Covered, Deferred }

    private Surface surface;
    private MessageSeverity? unseen;
    private SnackbarAction? active;
    private string? title;

    public void SetVisibility(bool windowPresenting, bool unobscured, bool awaitingDecision)
    {
        surface = !windowPresenting || awaitingDecision ? Surface.Deferred
            : unobscured ? Surface.Visible : Surface.Covered;
        Refresh();
    }

    public void Report(GameOperationResult result)
    {
        unseen = result.Success ? MessageSeverity.Success
            : result.ErrorCode == Core.Models.GameOperationErrorCode.Stopped ? MessageSeverity.Warning : MessageSeverity.Error;
        Refresh();
    }

    public void Clear()
    {
        unseen = null;
        Withdraw();
    }

    private void Withdraw()
    {
        if (active is null) return;
        active = null;
        snackbars.Withdraw(Key);
    }

    public void Refresh()
    {
        if (unseen is not { } severity) return;
        if (surface == Surface.Visible) { Clear(); return; }
        if (surface == Surface.Deferred) { Withdraw(); return; }

        var message = getTitle();
        var label = localizer.T(LocalizationKeys.TaskViewResult);
        if (active?.Label == label && title == message) return;

        // 每次重新投递都绑定独立的操作。旧按钮的迟到事件不能关闭面板或清除新提醒。
        SnackbarAction? action = null;
        action = new SnackbarAction(label, ViewResult, Dismiss);
        active = action;
        title = message;
        snackbars.Show(message, severity, action, Key);

        void ViewResult()
        {
            if (!ReferenceEquals(active, action)) return;
            active = null;
            // 面板可能先要求确认放弃草稿。只有露出结果卡片才算已查看。
            reveal();
        }

        void Dismiss()
        {
            if (!ReferenceEquals(active, action)) return;
            active = null;
            unseen = null;
        }
    }
}
