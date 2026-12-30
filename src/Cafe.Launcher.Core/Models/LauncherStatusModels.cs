using System;

namespace Cafe.Launcher.Core.Models;

/// <summary>官方远程配置的一次读取结果。</summary>
public sealed class LauncherRemoteState
{
    public GameConfigResponse? GameConfig { get; set; }

    public BaseConfigResponse? BaseConfig { get; set; }

    public CdnConfigResponse? CdnConfig { get; set; }

    public OperationsResourceResponse? OperationsResource { get; set; }

    public SocialMediaResourceResponse? SocialMediaResource { get; set; }

    public InstallationConfigResponse? InstallationConfig { get; set; }
}

public enum LauncherRuntimeState
{
    NotInstalled,
    Corrupted,
    IoFailure,
    RemoteUnavailable,
    BelowLowestVersion,
    UpdateAvailable,
    Ready
}

/// <summary>
/// 一次状态刷新的快照：设置、本机安装状态、远程配置与推导出的运行状态。
/// 由 Core 组装、由表现层渲染，因此不含任何表现层类型。
/// </summary>
public sealed class LauncherStatusSnapshot
{
    public LauncherSettings Settings { get; set; } = new();

    public LocalInstallationState LocalGame { get; set; } = new();

    public LauncherRemoteState Remote { get; set; } = new();

    public LauncherRuntimeState RuntimeState { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>
    /// 启动前采集的启动器窗口客户区宽度（物理像素）。
    /// 由表现层提供、不持久化，用于游戏窗口跟随启动器尺寸模式。
    /// </summary>
    public int? LauncherClientWidth { get; set; }

    /// <summary>
    /// 启动前采集的启动器窗口客户区高度（物理像素）。
    /// 由表现层提供、不持久化，用于游戏窗口跟随启动器尺寸模式。
    /// </summary>
    public int? LauncherClientHeight { get; set; }
}
