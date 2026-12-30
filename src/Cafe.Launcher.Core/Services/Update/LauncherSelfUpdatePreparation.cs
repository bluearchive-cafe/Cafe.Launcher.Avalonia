namespace Cafe.Launcher.Core.Services.Update;

/// <summary>启动器自更新准备阶段的结果状态。</summary>
public enum LauncherSelfUpdatePreparationStatus
{
    /// <summary>已校验的更新包已暂存就绪，可以开始应用。</summary>
    Ready,

    /// <summary>无应用内安装路径，调用方应打开外部下载页面。</summary>
    ExternalDownload,

    /// <summary>存在应用内安装路径，但更新包下载或校验失败。</summary>
    Failed
}

/// <summary>
/// 启动器自更新准备结果：可能是已校验就绪的暂存更新包、需转交浏览器的外部下载，
/// 或附带诊断信息的失败结果。
/// </summary>
public sealed record LauncherSelfUpdatePreparation(
    LauncherSelfUpdatePreparationStatus Status,
    LauncherUpdateTarget Target,
    string? PackagePath,
    string ExpectedSha256,
    string FailureMessage,
    LauncherSelfUpdateFailureKind FailureKind = LauncherSelfUpdateFailureKind.None)
{
    public static LauncherSelfUpdatePreparation External() =>
        new(LauncherSelfUpdatePreparationStatus.ExternalDownload, LauncherUpdateTarget.ExternalDownload, null, "", "");

    public static LauncherSelfUpdatePreparation Ready(
        LauncherUpdateTarget target,
        string packagePath,
        string expectedSha256) =>
        new(LauncherSelfUpdatePreparationStatus.Ready, target, packagePath, expectedSha256, "");

    public static LauncherSelfUpdatePreparation Failed(
        string failureMessage,
        LauncherSelfUpdateFailureKind failureKind) =>
        new(
            LauncherSelfUpdatePreparationStatus.Failed,
            LauncherUpdateTarget.ExternalDownload,
            null,
            "",
            failureMessage,
            failureKind);
}
