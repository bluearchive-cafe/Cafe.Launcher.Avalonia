using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 服务层游戏操作执行接口，统一承载启动、安装/更新、修复、卸载、进程查询/终止以及下载状态控制。
/// 业务准入与流程编排由操作旅程负责，底层管线通过本接口隔离以便测试替换。
/// </summary>
internal interface IGameOperationExecutor
{
    /// <summary>获取当前是否有下载或修复工作流正在运行。</summary>
    bool IsDownloadRunning { get; }

    /// <summary>获取当前活动下载工作流是否处于暂停状态。</summary>
    bool IsPaused { get; }

    /// <summary>底层下载工作流开始或停止运行时触发。</summary>
    event Action? IsRunningChanged;

    /// <summary>启动游戏，并返回校验与运行时结果供旅程呈现。</summary>
    Task<GameLaunchResult> LaunchAsync(
        GameOperationAttempt attempt,
        CancellationToken cancellationToken = default);

    /// <summary>读取完整安装清单的总下载大小；返回 <see langword="null"/> 表示暂无法预估。</summary>
    Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>根据已准入的操作尝试执行游戏安装或更新。</summary>
    Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>根据已准入的操作尝试执行已确认的修复流程。</summary>
    Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress);

    /// <summary>
    /// 在响应取消令牌的前提下尝试恢复已持久化的任务。匹配到可续传会话时，会在预检 I/O 前先上报操作类型，
    /// 即使准备阶段失败也能保留任务身份。
    /// </summary>
    Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken);

    /// <summary>校验指定游戏路径是否满足卸载条件。</summary>
    Task<GameUninstallResult> ValidateUninstallAsync(string gamePath);

    /// <summary>
    /// 测量游戏目录与可选受管兼容环境的实际占用大小，供确认框展示；与卸载删除共用目标计算逻辑。
    /// </summary>
    Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot);

    /// <summary>根据已准入的操作尝试执行已确认的卸载流程。</summary>
    Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<GameOperationProgress> progress);

    /// <summary>按指定原因停止当前工作流：用户主动停止会清理持久化检查点，应用退出则保留检查点以便续传。</summary>
    void Stop(DownloadStopReason reason);

    /// <summary>暂停当前活动安装或下载任务。</summary>
    void Pause();

    /// <summary>恢复已暂停的安装或下载任务。</summary>
    void Resume();

    /// <summary>
    /// 扫描属于 <paramref name="snapshot"/> 所配置游戏的运行中进程；有界扫描超时时返回 <see langword="null"/>。
    /// </summary>
    Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 终止被跟踪的宿主进程（若仍存活）以及属于 <paramref name="snapshot"/> 所配置游戏的全部运行中进程；
    /// 有界操作超时时返回 <see langword="null"/>。
    /// </summary>
    Task<GameProcessTerminationResult?> TerminateGameAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default);
}
