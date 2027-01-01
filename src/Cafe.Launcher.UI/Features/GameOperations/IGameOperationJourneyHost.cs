using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>只读的表现层上下文与强类型输出通道；UI 层不自行裁决操作准入条件。</summary>
internal interface IGameOperationJourneyHost
{
    /// <summary>获取表现层当前是否忙碌并阻止启动新操作。</summary>
    bool IsBusy { get; }
    /// <summary>在呈现最终任务结果后，消费用户一次性勾选的「完成后启动」意图。</summary>
    Task FollowUpTaskAsync() => Task.CompletedTask;
    /// <summary>获取当前已应用的最新启动器状态快照。</summary>
    LauncherStatusSnapshot? CurrentSnapshot { get; }
    /// <summary>呈现一条强类型的操作表现更新；准入判定与流程顺序由旅程控制。</summary>
    void Present(GameOperationPresentation update);
    /// <summary>请求主壳层刷新状态，并返回刷新请求是否已被处理。</summary>
    Task<bool> RefreshAsync(GameOperationsRefreshMode mode);
}

/// <summary>操作旅程发出的强类型表现更新；每个子类携带各自必需的负载。</summary>
internal abstract record GameOperationPresentation
{
    public sealed record Busy(bool Value) : GameOperationPresentation;
    public sealed record Preparing(GameOperationKind Kind = GameOperationKind.Download, bool Automatic = false) : GameOperationPresentation;
    public sealed record Completed(GameOperationResult Value) : GameOperationPresentation;
    public sealed record Progress(GameOperationProgress Value) : GameOperationPresentation;
    public sealed record Snapshot(LauncherStatusSnapshot Value) : GameOperationPresentation;
    public sealed record LaunchCheck(string Message) : GameOperationPresentation;
    public sealed record Issue(Features.Diagnostics.ErrorDetails? Value, GameIssueKind Kind = GameIssueKind.General) : GameOperationPresentation;
    public sealed record RepairConfirmation(string Message) : GameOperationPresentation;
    public sealed record TerminateGameConfirmation(string Message) : GameOperationPresentation;
    public sealed record UninstallConfirmation(long RequestId, LauncherStatusSnapshot Value) : GameOperationPresentation;
    public sealed record UninstallSize(long RequestId, UninstallFootprint? Value) : GameOperationPresentation;
    public sealed record UninstallExecuting : GameOperationPresentation;
    public sealed record UninstallCompleted(GameOperationResult Value) : GameOperationPresentation;
    public sealed record Window(GameOperationWindowAction Action) : GameOperationPresentation;
}

internal enum GameOperationWindowAction { Minimize, Exit, Show }

internal enum GameIssueKind { General, Launch, Runtime, Termination, Shortcut, Folder, UpdateCheck, Uninstall }
