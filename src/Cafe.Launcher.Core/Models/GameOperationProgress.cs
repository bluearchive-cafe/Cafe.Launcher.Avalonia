namespace Cafe.Launcher.Core.Models;

/// <summary>Identifies the active high-level game operation.</summary>
public enum GameOperationKind
{
    Idle,
    Download,
    Repair,
    Uninstall,
}

/// <summary>Identifies a stable stage in a game operation workflow.</summary>
public enum GameOperationStage
{
    Idle,
    RepairConfirmation,
    Paused,
    RepairCheck,
    UpdateCheck,
    FileCheck,
    DiskCheck,
    VerificationRetry,
    VerificationFailed,
    RepairCompleted,
    DownloadCompleted,
    Stopped,
    Downloading,
    /// <summary>扫描整棵卸载目标，条目总数尚未确定。</summary>
    UninstallScanning,
    Uninstalling,
    /// <summary>目录树处理结束，正在清理续传记录与快捷方式。</summary>
    UninstallCleanup,
    /// <summary>Verified temporary files are being applied and installation state is being committed.</summary>
    ApplyingFiles,
}

/// <summary>Identifies a presentation-independent game operation failure.</summary>
public enum GameOperationErrorCode
{
    None,
    InvalidState,
    RemoteConfiguration,
    PathMissing,
    CdnConfiguration,
    GameRunning,
    InsufficientDiskSpace,
    Network,
    System,
    Stopped,
    Uninstall,
}

/// <summary>
/// 下载停止的语义原因：决定持久化检查点的去留。它是游戏操作域内的策略词表——
/// 域外的调用方表达意图（<c>GameOperationStopIntent</c>），翻译发生在
/// <c>GameOperationsViewModel</c>，见 ADR-026。
/// </summary>
public enum DownloadStopReason
{
    /// <summary>
    /// 用户显式停止，含「关闭窗口并停止」手势：丢弃持久化检查点与临时进度，不自动续传。
    /// </summary>
    UserRequested,

    /// <summary>
    /// 进程生命周期退出、且会话未被用户显式停止（关机、会话结束、托盘退出）：
    /// 保留检查点，下次启动可续传。
    /// </summary>
    ApplicationExit
}

/// <summary>游戏下载、修复与卸载流程对外上报的聚合进度快照。</summary>
public sealed class GameOperationProgress
{
    public int ProcessedFileCount { get; set; }
    public int TotalFileCount { get; set; }
    public long ActivitySequence { get; set; }
    public bool IsCheckingDownload { get; set; }
    public bool HasVerifyingFiles { get; set; }
    /// <summary>卸载已处理的文件、链接与目录项数；失败条目也计为已处理。</summary>
    public int ProcessedEntryCount { get; set; }

    /// <summary>卸载扫描得到的条目总数；扫描阶段尚未确定时为零。</summary>
    public int TotalEntryCount { get; set; }

    public GameOperationKind OperationKind { get; set; } = GameOperationKind.Idle;

    public GameOperationStage Stage { get; set; } = GameOperationStage.Idle;

    public int Progress { get; set; }

    public long BytesPerSecond { get; set; }

    public long DownloadedSize { get; set; }

    public long TotalSize { get; set; }

    public GameOperationErrorCode ErrorCode { get; set; } = GameOperationErrorCode.None;

    public int AffectedFileCount { get; set; }

    public long RequiredDiskBytes { get; set; }

    public long? AvailableDiskBytes { get; set; }

    public int FailedFileCount { get; set; }

    public int RetryAttempt { get; set; }

    public int RetryLimit { get; set; }

    public bool IsRunning { get; set; }

    public bool CanStop { get; set; }

    public bool CanPause { get; set; }

    public bool IsPaused { get; set; }
}
